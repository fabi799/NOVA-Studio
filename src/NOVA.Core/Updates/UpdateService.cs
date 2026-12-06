using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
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

/// <summary>
/// SemVer 2.0 version supporting Major.Minor.Patch, prerelease identifiers (e.g. rc.2 &lt; rc.10 &lt; stable),
/// and build metadata (ignored in precedence).
/// </summary>
public readonly record struct SemVersion(int Major, int Minor, int Patch, string Prerelease = "") : IComparable<SemVersion>
{
    public bool IsPrerelease => !string.IsNullOrEmpty(Prerelease);

    public Version ToSystemVersion() => new(Major, Minor, Patch);

    public static SemVersion FromVersion(Version version)
    {
        ArgumentNullException.ThrowIfNull(version);
        int major = Math.Max(0, version.Major);
        int minor = Math.Max(0, version.Minor);
        int patch = Math.Max(0, version.Build >= 0 ? version.Build : 0);
        return new SemVersion(major, minor, patch);
    }

    public static bool TryParse(string? input, out SemVersion result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        string clean = input.Trim();
        if (clean.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            clean = clean[1..];
        }
        if (clean.Length == 0)
        {
            return false;
        }

        // Strip +build metadata (ignored for precedence per SemVer 2.0 §10)
        int plusIdx = clean.IndexOf('+');
        if (plusIdx >= 0)
        {
            if (plusIdx == clean.Length - 1)
            {
                return false;
            }
            clean = clean[..plusIdx];
        }

        string prerelease = "";
        int dashIdx = clean.IndexOf('-');
        if (dashIdx >= 0)
        {
            prerelease = clean[(dashIdx + 1)..];
            clean = clean[..dashIdx];
            if (string.IsNullOrEmpty(prerelease))
            {
                return false;
            }
            string[] preIds = prerelease.Split('.');
            foreach (string id in preIds)
            {
                if (id.Length == 0)
                {
                    return false;
                }
                foreach (char c in id)
                {
                    if (!char.IsAsciiLetterOrDigit(c) && c != '-')
                    {
                        return false;
                    }
                }
            }
        }

        string[] core = clean.Split('.');
        if (core.Length is < 2 or > 4)
        {
            return false;
        }

        int[] nums = new int[4];
        for (int i = 0; i < core.Length; i++)
        {
            if (core[i].Length == 0 || !int.TryParse(core[i], NumberStyles.None, CultureInfo.InvariantCulture, out int part) || part < 0)
            {
                return false;
            }
            nums[i] = part;
        }

        // Reject 4-part versions with non-zero 4th component combined with prerelease ambiguity
        if (core.Length == 4 && nums[3] != 0 && !string.IsNullOrEmpty(prerelease))
        {
            return false;
        }

        result = new SemVersion(nums[0], nums[1], nums[2], prerelease);
        return true;
    }

    public int CompareTo(SemVersion other)
    {
        int c = Major.CompareTo(other.Major);
        if (c != 0) return c;
        c = Minor.CompareTo(other.Minor);
        if (c != 0) return c;
        c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;

        bool aPre = IsPrerelease;
        bool bPre = other.IsPrerelease;
        if (!aPre && !bPre) return 0;
        if (!aPre && bPre) return 1;  // Stable > Prerelease
        if (aPre && !bPre) return -1; // Prerelease < Stable

        string[] aIds = Prerelease.Split('.');
        string[] bIds = other.Prerelease.Split('.');
        int minLen = Math.Min(aIds.Length, bIds.Length);
        for (int i = 0; i < minLen; i++)
        {
            bool aIsNum = int.TryParse(aIds[i], NumberStyles.None, CultureInfo.InvariantCulture, out int aNum);
            bool bIsNum = int.TryParse(bIds[i], NumberStyles.None, CultureInfo.InvariantCulture, out int bNum);

            if (aIsNum && bIsNum)
            {
                c = aNum.CompareTo(bNum);
            }
            else if (aIsNum != bIsNum)
            {
                // SemVer 2.0 §11.4.3: numeric identifiers always have lower precedence than non-numeric
                c = aIsNum ? -1 : 1;
            }
            else
            {
                c = string.CompareOrdinal(aIds[i], bIds[i]);
            }

            if (c != 0) return c;
        }

        return aIds.Length.CompareTo(bIds.Length);
    }

    public static bool operator <(SemVersion left, SemVersion right) => left.CompareTo(right) < 0;
    public static bool operator >(SemVersion left, SemVersion right) => left.CompareTo(right) > 0;
    public static bool operator <=(SemVersion left, SemVersion right) => left.CompareTo(right) <= 0;
    public static bool operator >=(SemVersion left, SemVersion right) => left.CompareTo(right) >= 0;

    public override string ToString()
        => string.IsNullOrEmpty(Prerelease) ? $"{Major}.{Minor}.{Patch}" : $"{Major}.{Minor}.{Patch}-{Prerelease}";
}

public sealed record UpdateReleaseInfo(
    string TagName,
    Version Version,
    bool IsPrerelease,
    string ReleaseNotes,
    string? AssetName,
    string? DownloadUrl,
    string? ChecksumAssetUrl)
{
    public string SemanticVersion => UpdateService.TryParseSemVersion(TagName, out SemVersion sem) ? sem.ToString() : Version.ToString();
}

/// <summary>
/// Secure GitHub Releases update checker &amp; verifier.
/// Never embeds tokens or credentials; never auto-installs unverified or prerelease builds on Stable channel.
/// </summary>
public static class UpdateService
{
    public const string DefaultReleasesApiUrl = "https://api.github.com/repos/fabi799/NOVA-Studio-Releases/releases";

    public static SemVersion GetCurrentAppVersion(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        string? infoVer = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (SemVersion.TryParse(infoVer, out SemVersion sem))
        {
            return sem;
        }
        Version? asmVer = assembly.GetName().Version;
        return asmVer != null ? SemVersion.FromVersion(asmVer) : new SemVersion(5, 0, 0);
    }

    public static Task<UpdateReleaseInfo?> CheckForUpdatesAsync(
        Version currentVersion,
        ReleaseChannel channel = ReleaseChannel.Stable,
        string? runtimeToken = null,
        string? customApiUrl = null,
        CancellationToken ct = default)
        => CheckForUpdatesAsync(SemVersion.FromVersion(currentVersion), channel, runtimeToken, customApiUrl, ct);

    public static async Task<UpdateReleaseInfo?> CheckForUpdatesAsync(
        SemVersion currentVersion,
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
        => ParseReleasesJson(json, SemVersion.FromVersion(currentVersion), channel);

    public static UpdateReleaseInfo? ParseReleasesJson(string json, SemVersion currentVersion, ReleaseChannel channel)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        UpdateReleaseInfo? best = null;
        SemVersion bestSem = default;

        foreach (JsonElement rel in doc.RootElement.EnumerateArray())
        {
            bool draft = rel.TryGetProperty("draft", out JsonElement d) && d.GetBoolean();
            if (draft) continue;

            string tag = rel.TryGetProperty("tag_name", out JsonElement t) ? (t.GetString() ?? "") : "";
            if (!SemVersion.TryParse(tag, out SemVersion parsed)) continue;

            bool githubPrerelease = rel.TryGetProperty("prerelease", out JsonElement pr) && pr.GetBoolean();
            bool isPrerelease = githubPrerelease || parsed.IsPrerelease;
            if (isPrerelease && channel == ReleaseChannel.Stable) continue;

            // Strict SemVer precedence: prevents downgrades (e.g. 5.0.0 -> 5.0.0-rc.5) and detects RC -> RC / RC -> Stable
            if (parsed <= currentVersion) continue;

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

            if (best == null || parsed > bestSem)
            {
                bestSem = parsed;
                best = new UpdateReleaseInfo(tag, parsed.ToSystemVersion(), isPrerelease, notes, assetName, downloadUrl, checksumUrl);
            }
        }
        return best;
    }

    public static bool TryParseSemVersion(string? tag, out SemVersion version) => SemVersion.TryParse(tag, out version);

    public static bool TryParseTagVersion(string tag, out Version? version)
    {
        if (SemVersion.TryParse(tag, out SemVersion sem))
        {
            version = sem.ToSystemVersion();
            return true;
        }
        version = null;
        return false;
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

    public static async Task<string> FetchSha256Async(
        string checksumAssetUrl,
        string assetName,
        string? runtimeToken = null,
        CancellationToken ct = default)
    {
        using HttpClient client = CreateClient(runtimeToken);
        using HttpResponseMessage response = await client.GetAsync(checksumAssetUrl, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        string content = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        string? hash = ParseSha256ForAsset(content, assetName);
        if (string.IsNullOrEmpty(hash))
        {
            throw new InvalidDataException($"No se encontró la suma SHA-256 para '{assetName}' en SHA256SUMS.txt.");
        }
        return hash;
    }

    public static async Task<(string DownloadedPath, string BackupDirectory)> PrepareAndDownloadUpdateAsync(
        UpdateReleaseInfo release,
        string dataRoot,
        string? runtimeToken = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(release.DownloadUrl) || string.IsNullOrWhiteSpace(release.AssetName))
        {
            throw new InvalidDataException("La release no incluye un archivo descargable válido.");
        }
        if (string.IsNullOrWhiteSpace(release.ChecksumAssetUrl))
        {
            throw new InvalidDataException("La release no incluye SHA256SUMS.txt; actualización cancelada por seguridad.");
        }

        string expectedSha = await FetchSha256Async(release.ChecksumAssetUrl, release.AssetName, runtimeToken, ct).ConfigureAwait(false);
        string backupDir = MigrationService.CreateBackup(dataRoot, "pre-update");
        string safeName = Path.GetFileName(release.AssetName);
        string dest = Path.Combine(dataRoot, "updates", safeName);
        string verifiedPath = await DownloadAndVerifyAsync(release.DownloadUrl, expectedSha, dest, runtimeToken, ct).ConfigureAwait(false);
        return (verifiedPath, backupDir);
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
