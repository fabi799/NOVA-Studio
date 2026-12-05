using System;
using System.IO;
using System.Security.Cryptography;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nova;

namespace NOVA.Studio.Tests;

[TestClass]
public sealed class UpdateServiceTests
{
    private const string SampleReleasesJson = """
    [
      {
        "tag_name": "v5.1.0-rc.1",
        "draft": false,
        "prerelease": true,
        "body": "Candidata experimental",
        "assets": [
          { "name": "NOVA.Studio-5.1.0-rc.1-Setup.exe", "browser_download_url": "https://example.invalid/rc.exe" },
          { "name": "SHA256SUMS.txt", "browser_download_url": "https://example.invalid/SHA256SUMS.txt" }
        ]
      },
      {
        "tag_name": "v5.0.2",
        "draft": false,
        "prerelease": false,
        "body": "Estable verificada",
        "assets": [
          { "name": "NOVA.Studio-5.0.2-Setup.exe", "browser_download_url": "https://example.invalid/stable.exe" },
          { "name": "SHA256SUMS.txt", "browser_download_url": "https://example.invalid/SHA256SUMS.txt" }
        ]
      },
      {
        "tag_name": "v5.2.0",
        "draft": true,
        "prerelease": false,
        "body": "Borrador interno",
        "assets": []
      }
    ]
    """;

    [TestMethod]
    public void StableChannelIgnoresPrereleasesAndDraftsWhileExperimentalIncludesThem()
    {
        Version current = new(5, 0, 0);

        UpdateReleaseInfo? stable = UpdateService.ParseReleasesJson(SampleReleasesJson, current, ReleaseChannel.Stable);
        Assert.IsNotNull(stable);
        Assert.AreEqual("v5.0.2", stable.TagName);
        Assert.IsFalse(stable.IsPrerelease);
        Assert.AreEqual("NOVA.Studio-5.0.2-Setup.exe", stable.AssetName);

        UpdateReleaseInfo? exp = UpdateService.ParseReleasesJson(SampleReleasesJson, current, ReleaseChannel.Experimental);
        Assert.IsNotNull(exp);
        Assert.AreEqual("v5.1.0-rc.1", exp.TagName);
        Assert.IsTrue(exp.IsPrerelease);

        UpdateReleaseInfo? none = UpdateService.ParseReleasesJson(SampleReleasesJson, new Version(5, 1, 0), ReleaseChannel.Experimental);
        Assert.IsNull(none);
    }

    [TestMethod]
    public void Sha256SumsParsingAndVerificationRejectTamperedFiles()
    {
        string root = TestHelpers.CreateIsolatedRoot("nova_upd_");
        try
        {
            string file = Path.Combine(root, "NOVA.Studio-5.0.2-Setup.exe");
            File.WriteAllText(file, "payload-v5.0.2");
            string validHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));

            string sums = $"{validHash}  NOVA.Studio-5.0.2-Setup.exe\n";
            Assert.AreEqual(validHash, UpdateService.ParseSha256ForAsset(sums, "NOVA.Studio-5.0.2-Setup.exe"));
            Assert.IsTrue(UpdateService.VerifyFileSha256(file, validHash));

            File.WriteAllText(file, "tampered-payload");
            Assert.IsFalse(UpdateService.VerifyFileSha256(file, validHash));
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public async Task DefaultFeedPointsToPublicReleasesRepoAndRejectsUnsignedRelease()
    {
        Assert.IsTrue(UpdateService.DefaultReleasesApiUrl.Contains("fabi799/NOVA-Studio-Releases/releases"));

        string root = TestHelpers.CreateIsolatedRoot("nova_upd2_");
        try
        {
            UpdateReleaseInfo noChecksum = new("v5.0.5", new Version(5, 0, 5), false, "notes", "setup.exe", "https://example.invalid/setup.exe", null);
            await Assert.ThrowsExceptionAsync<InvalidDataException>(() => UpdateService.PrepareAndDownloadUpdateAsync(noChecksum, root));
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }
}
