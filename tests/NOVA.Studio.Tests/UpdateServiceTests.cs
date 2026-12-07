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

    [TestMethod]
    public void SemVerComparisonHandlesStableRcPrereleaseDowngradeAndMalformedTags()
    {
        // Ordering: alpha < beta < rc.2 < rc.4 < rc.10 < stable
        Assert.IsTrue(SemVersion.TryParse("v5.0.0-alpha.1", out SemVersion alpha1));
        Assert.IsTrue(SemVersion.TryParse("v5.0.0-beta.1", out SemVersion beta1));
        Assert.IsTrue(SemVersion.TryParse("v5.0.0-rc.2", out SemVersion rc2));
        Assert.IsTrue(SemVersion.TryParse("v5.0.0-rc.4", out SemVersion rc4));
        Assert.IsTrue(SemVersion.TryParse("v5.0.0-rc.10", out SemVersion rc10));
        Assert.IsTrue(SemVersion.TryParse("v5.0.0", out SemVersion stable));
        Assert.IsTrue(SemVersion.TryParse("5.0.0+build.123", out SemVersion withBuild));

        Assert.IsTrue(alpha1 < beta1);
        Assert.IsTrue(beta1 < rc2);
        Assert.IsTrue(rc2 < rc4);
        Assert.IsTrue(rc4 < rc10, "Numeric prerelease identifiers must compare numerically (rc.4 < rc.10)");
        Assert.IsTrue(rc10 < stable, "Stable release must outrank any prerelease of same version");
        Assert.AreEqual(0, stable.CompareTo(withBuild), "Build metadata must be ignored for precedence");

        // Malformed tags must be rejected
        string[] malformed = ["", " ", "v", "abc", "5.0.0-", "5.0..1", "5.-1.0", "1.2.3-rc..1", "1.2.3+"];
        foreach (string bad in malformed)
        {
            Assert.IsFalse(SemVersion.TryParse(bad, out _), $"Malformed tag should fail parsing: '{bad}'");
        }

        // Release selection: RC -> newer RC (Experimental), RC -> Stable (both channels), no downgrades
        const string rcFeed = """
        [
          { "tag_name": "v5.0.0-rc.4", "draft": false, "prerelease": true, "body": "rc4", "assets": [] },
          { "tag_name": "v5.0.0-rc.10", "draft": false, "prerelease": true, "body": "rc10", "assets": [] },
          { "tag_name": "not-a-version", "draft": false, "prerelease": false, "body": "bad", "assets": [] }
        ]
        """;

        UpdateReleaseInfo? rcUpgrade = UpdateService.ParseReleasesJson(rcFeed, rc4, ReleaseChannel.Experimental);
        Assert.IsNotNull(rcUpgrade);
        Assert.AreEqual("v5.0.0-rc.10", rcUpgrade.TagName);

        // Stable channel ignores prereleases even when running RC
        Assert.IsNull(UpdateService.ParseReleasesJson(rcFeed, rc4, ReleaseChannel.Stable));

        // Stable 5.0.0 must NOT downgrade to 5.0.0-rc.10 even on Experimental
        Assert.IsNull(UpdateService.ParseReleasesJson(rcFeed, stable, ReleaseChannel.Experimental));

        // RC 5.0.0-rc.10 MUST upgrade to 5.0.0 Stable on both Stable and Experimental
        const string stableFeed = """
        [
          { "tag_name": "v5.0.0", "draft": false, "prerelease": false, "body": "stable", "assets": [] },
          { "tag_name": "v5.0.0-rc.10", "draft": false, "prerelease": true, "body": "rc10", "assets": [] }
        ]
        """;
        UpdateReleaseInfo? rcToStable = UpdateService.ParseReleasesJson(stableFeed, rc10, ReleaseChannel.Stable);
        Assert.IsNotNull(rcToStable);
        Assert.AreEqual("v5.0.0", rcToStable.TagName);

        // Assembly informational version reads 5.0.2 stable cleanly
        SemVersion appVer = UpdateService.GetCurrentAppVersion(typeof(Nova.App).Assembly);
        Assert.AreEqual(5, appVer.Major);
        Assert.AreEqual(0, appVer.Minor);
        Assert.AreEqual(2, appVer.Patch);
        Assert.AreEqual("", appVer.Prerelease);
        Assert.IsFalse(appVer.IsPrerelease);
    }
}
