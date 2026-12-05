using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Nova;

public enum ReleaseChannel
{
    Stable,
    Experimental
}

public sealed record UpdateReleaseInfo(
    string TagName,
    Version Version,
    bool IsPrerelease,
    string ReleaseNotes,
    string? AssetName,
    string? DownloadUrl,
    string? ChecksumAssetUrl);

/// <summary>
/// Secure GitHub Releases update checker & verifier.
/// Never embeds tokens or credentials; never auto-installs unverified or prerelease builds on Stable channel.
/// </summary>
public static class UpdateService
{
    public const string DefaultReleasesApiUrl = "https://api.github.com/repos/fabi799/NOVA-Studio/releases";

    public static async Task<UpdateReleaseInfo?> CheckForUpdatesAsync(
        Version currentVersion,
        ReleaseChannel channel = ReleaseChannel.Stable,
        string? runtimeToken = null,
        string? customApiUrl = null,
        CancellationToken ct = default)
    {
        string url = string.IsNullOrWhiteSpace(customApiUrl) ? DefaultReleasesApiUrl : customApiUrl;
        using HttpClient client = CreateClient(runtimeToken);
        using HttpResponseMessage response = await client.GetAsync(url, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        string json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ParseReleasesJson(json, currentVersion, channel);
    }

    public static UpdateReleaseInfo? ParseReleasesJson(string json, Version currentVersion, ReleaseChannel channel)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        UpdateReleaseInfo? best = null;
        foreach (JsonElement rel in doc.RootElement.EnumerateArray())
        {
            bool draft = rel.TryGetProperty("draft", out JsonElement d) && d.GetBoolean();
            if (draft) continue;

            bool prerelease = rel.TryGetProperty("prerelease", out JsonElement pr) && pr.GetBoolean();
            if (prerelease && channel == ReleaseChannel.Stable) continue;

            string tag = rel.TryGetProperty("tag_name", out JsonElement t) ? (t.GetString() ?? "") : "";
            if (!TryParseTagVersion(tag, out Version? parsed) || parsed <= currentVersion) continue;

            string notes = rel.TryGetProperty("body", out JsonElement b) ? (b.GetString() ?? "") : "";
            string? assetName = null;
            string? downloadUrl = null;
            string? checksumUrl = null;

            if (rel.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement a in assets.EnumerateArray())
                {
                    string name = a.TryGetProperty("name", out JsonElement n) ? (n.GetString() ?? "") : "";
                    string dl = a.TryGetProperty("browser_download_url", out JsonElement u) ? (u.GetString() ?? "") : "";
                    if (string.Equals(name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        checksumUrl = dl;
                    }
                    else if (assetName == null && (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)))
                    {
                        assetName = name;
                        downloadUrl = dl;
                    }
                }
            }

            if (best == null || parsed > best.Version)
            {
                best = new UpdateReleaseInfo(tag, parsed, prerelease, notes, assetName, downloadUrl, checksumUrl);
            }
        }
        return best;
    }

    public static bool TryParseTagVersion(string tag, out Version? version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(tag)) return false;
        string clean = tag.Trim();
        if (clean.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            clean = clean[1..];
        }
        int dash = clean.IndexOf('-');
        if (dash >= 0)
        {
            clean = clean[..dash];
        }
        return Version.TryParse(clean, out version);
    }

    public static string? ParseSha256ForAsset(string sumsContent, string assetName)
    {
        if (string.IsNullOrWhiteSpace(sumsContent) || string.IsNullOrWhiteSpace(assetName))
        {
            return null;
        }
        using StringReader reader = new(sumsContent);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            string trimmed = line.Trim();
            if (trimmed.Length < 65) continue;
            string[] parts = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                string file = parts[1].TrimStart('*');
                if (string.Equals(file, assetName, StringComparison.OrdinalIgnoreCase) && parts[0].Length == 64)
                {
                    return parts[0].ToUpperInvariant();
                }
            }
        }
        return null;
    }

    public static bool VerifyFileSha256(string filePath, string expectedSha256Hex)
    {
        if (string.IsNullOrWhiteSpace(expectedSha256Hex) || expectedSha256Hex.Length != 64 || !File.Exists(filePath))
        {
            return false;
        }
        using FileStream fs = File.OpenRead(filePath);
        string actual = Convert.ToHexString(SHA256.HashData(fs));
        return CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.ASCII.GetBytes(actual.ToUpperInvariant()),
            System.Text.Encoding.ASCII.GetBytes(expectedSha256Hex.Trim().ToUpperInvariant()));
    }

    public static async Task<string> DownloadAndVerifyAsync(
        string downloadUrl,
        string expectedSha256Hex,
        string destinationPath,
        string? runtimeToken = null,
        CancellationToken ct = default)
    {
        string tmp = destinationPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destinationPath))!);
        try
        {
            using HttpClient client = CreateClient(runtimeToken);
            using HttpResponseMessage response = await client.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using (FileStream outStream = new(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await response.Content.CopyToAsync(outStream, ct).ConfigureAwait(false);
            }

            if (!VerifyFileSha256(tmp, expectedSha256Hex))
            {
                throw new InvalidDataException("La verificación SHA-256 del paquete de actualización falló. Descarga descartada.");
            }

            if (File.Exists(destinationPath))
            {
                File.Replace(tmp, destinationPath, destinationPath + ".bak", ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tmp, destinationPath);
            }
            return destinationPath;
        }
        finally
        {
            if (File.Exists(tmp))
            {
                File.Delete(tmp);
            }
        }
    }

    private static HttpClient CreateClient(string? runtimeToken)
    {
        HttpClient client = new() { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("NOVA-Studio", "5.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        if (!string.IsNullOrWhiteSpace(runtimeToken))
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", runtimeToken.Trim());
        }
        return client;
    }
}
