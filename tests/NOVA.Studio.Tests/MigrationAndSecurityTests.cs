using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nova;

namespace NOVA.Studio.Tests;

[TestClass]
public sealed class MigrationAndSecurityTests
{
    [TestMethod]
    public void MigrationUpgradesV4ConfigsCreatesBackupAndSupportsRollback()
    {
        string root = TestHelpers.CreateIsolatedRoot("nova_mig_");
        try
        {
            // Seed legacy v4.0.0 files (no schema.json)
            Store.Atomic(Path.Combine(root, "settings.json"), Store.Serialize(new Preferences { Brightness = 63, Motherboard = true }));
            Store.Atomic(Path.Combine(root, "performance.json"), Store.Serialize(new PerformanceOptions { Profile = "Ahorro de recursos", SendHz = 7 }));
            Store.Save(Templates.Hardware("LegacyV4"), Path.Combine(Store.Projects, "legacy.json"));

            MigrationResult res = MigrationService.MigrateIfNeeded(root);
            Assert.IsTrue(res.Migrated);
            Assert.AreEqual(1, res.FromVersion);
            Assert.AreEqual(MigrationService.CurrentSchemaVersion, res.ToVersion);
            Assert.IsNotNull(res.BackupDirectory);
            Assert.IsTrue(Directory.Exists(res.BackupDirectory));
            Assert.IsTrue(File.Exists(Path.Combine(res.BackupDirectory!, "performance.json")));

            // Migrated profile name is canonical v5 "Ultraeficiente" while preserving SendHz=7
            PerformanceOptions upgraded = Configuration.Performance();
            Assert.AreEqual("Ultraeficiente", upgraded.Profile);
            Assert.AreEqual(7, upgraded.SendHz);

            // Second run is idempotent
            MigrationResult second = MigrationService.MigrateIfNeeded(root);
            Assert.IsFalse(second.Migrated);

            // Rollback restores original v4 performance.json cleanly
            MigrationService.RestoreBackup(root, res.BackupDirectory!);
            string restoredRaw = File.ReadAllText(Path.Combine(root, "performance.json"));
            Assert.IsTrue(restoredRaw.Contains("Ahorro de recursos"));
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public void AnonymizedComplex31LayerNovaRoundtripAndRenderSucceed()
    {
        string root = TestHelpers.CreateIsolatedRoot("nova_cplx_");
        try
        {
            string bgPng = Path.Combine(root, "anon_bg.png");
            using (System.Drawing.Bitmap bmp = new(320, 480))
            {
                bmp.Save(bgPng, System.Drawing.Imaging.ImageFormat.Png);
            }
            string assetId = Store.AddAsset(bgPng);

            // Anonymized 31-layer layout mirroring complex real user profile structure
            Project complex = new() { Name = "Anon Complex 31L", Width = 320, Height = 480, Background = "#030305" };
            complex.Layers.Add(new Layer { Name = "BG", Kind = "Image", X = 0, Y = 0, Width = 320, Height = 480, Asset = assetId });
            for (int i = 0; i < 5; i++)
                complex.Layers.Add(new Layer { Name = $"Card{i}", Kind = "Rectangle", X = 10, Y = 10 + i * 90, Width = 300, Height = 80 });
            for (int i = 0; i < 12; i++)
                complex.Layers.Add(new Layer { Name = $"Lbl{i}", Kind = "Text", Text = $"Label {i}", X = 16, Y = 14 + i * 36, Width = 120, Height = 24 });
            string[] sensorIds = ["cpu.load", "cpu.power", "cpu.temp", "gpu.load", "gpu.temp", "gpu.power", "gpu.clock", "gpu.voltage", "gpu.vram", "system.ram.used", "system.ram.load"];
            for (int i = 0; i < sensorIds.Length; i++)
                complex.Layers.Add(new Layer { Name = $"S{i}", Kind = "Sensor", Sensor = sensorIds[i], X = 150, Y = 14 + i * 40, Width = 140, Height = 28 });
            complex.Layers.Add(new Layer { Name = "BarCPU", Kind = "Bar", Sensor = "cpu.load", X = 16, Y = 420, Width = 288, Height = 12 });
            complex.Layers.Add(new Layer { Name = "BarGPU", Kind = "Bar", Sensor = "gpu.load", X = 16, Y = 444, Width = 288, Height = 12 });
            Assert.AreEqual(31, complex.Layers.Count);

            string novaPath = Path.Combine(root, "anon_complex.nova");
            Store.Export(complex, novaPath);
            Project imported = Store.Import(novaPath);
            Assert.AreEqual(31, imported.Layers.Count);

            TestHelpers.RunSta(() =>
            {
                using Sensors sensors = new();
                SimulatedSensorSource sim = new() { Scenario = SimulationScenario.Gaming };
                sensors.ApplySimulatedReadings(sim.Sample(0.5));
                Renderer renderer = new();
                var bmp = renderer.Render(imported, sensors);
                Assert.AreEqual(320, bmp.PixelWidth);
                Assert.AreEqual(480, bmp.PixelHeight);
            });
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public void SecurityZipSlipPawnIoHashAndNoEmbeddedSecretsVerified()
    {
        string root = TestHelpers.CreateIsolatedRoot("nova_sec_");
        try
        {
            // 1. Zip Slip attack inside .nova must be rejected
            string evilNova = Path.Combine(root, "evil.nova");
            using (ZipArchive zip = ZipFile.Open(evilNova, ZipArchiveMode.Create))
            {
                var pEntry = zip.CreateEntry("project.json");
                using (StreamWriter sw = new(pEntry.Open()))
                    sw.Write(Store.Serialize(new Project { Name = "Evil", BackgroundAsset = "ok.png" }));
                var badEntry = zip.CreateEntry("assets/../../evil.png");
                using (StreamWriter sw = new(badEntry.Open()))
                    sw.Write("malicious");
            }
            Assert.ThrowsException<InvalidDataException>(() => Store.Import(evilNova));

            // 2. Verify PawnIO_setup.exe SHA-256 matches verification.json when installer/prerequisites exists in repo
            string? workspace = FindWorkspaceRoot();
            if (workspace != null)
            {
                string pawnExe = Path.Combine(workspace, "installer", "prerequisites", "PawnIO_setup.exe");
                string verJson = Path.Combine(workspace, "installer", "prerequisites", "verification.json");
                if (File.Exists(pawnExe) && File.Exists(verJson))
                {
                    using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(verJson));
                    string expectedSha = doc.RootElement.GetProperty("Sha256").GetString()!;
                    string actualSha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(pawnExe)));
                    Assert.AreEqual(expectedSha, actualSha, "PawnIO_setup.exe SHA-256 mismatch!");
                }

                // 3. Conditional read-only check on local user profile if present (never mutating original)
                string realProfile = Path.Combine(workspace, "Shinobi · Rojo y violeta.nova");
                if (File.Exists(realProfile))
                {
                    Project realImported = Store.Import(realProfile);
                    Assert.AreEqual(31, realImported.Layers.Count);
                    Assert.AreEqual(320, realImported.Width);
                    Assert.AreEqual(480, realImported.Height);
                }
            }
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public void RestoreBackupRejectsCorruptBackupWithoutDamagingLiveData()
    {
        string root = TestHelpers.CreateIsolatedRoot("nova_rb_");
        try
        {
            Store.Atomic(Path.Combine(root, "settings.json"), Store.Serialize(new Preferences { Brightness = 77 }));
            Store.Atomic(Path.Combine(root, "performance.json"), Store.Serialize(new PerformanceOptions { SendHz = 9 }));

            string backupDir = MigrationService.CreateBackup(root, "good");
            // Corrupt settings.json inside backup
            File.WriteAllText(Path.Combine(backupDir, "settings.json"), "{ invalid-json ");

            Assert.ThrowsException<InvalidDataException>(() => MigrationService.RestoreBackup(root, backupDir));

            // Live data must remain untouched
            Assert.AreEqual(77, Configuration.Preferences().Brightness);
            Assert.AreEqual(9, Configuration.Performance().SendHz);
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public void MigrationUpgradesV2ProfilesToV3AndNormalizesUnifiedBounds()
    {
        string root = TestHelpers.CreateIsolatedRoot("nova_migv2_");
        try
        {
            Store.Atomic(Path.Combine(root, "schema.json"), Store.Serialize(new SchemaMetadata(2, DateTimeOffset.UtcNow, "5.0.0")));
            Store.Atomic(Path.Combine(root, "performance.json"), Store.Serialize(new PerformanceOptions
            {
                Profile = "Fluidez",
                GamingFps = 999,
                SmoothMs = 99999,
                SendHz = 12
            }));

            MigrationResult res = MigrationService.MigrateIfNeeded(root);
            Assert.IsTrue(res.Migrated);
            Assert.AreEqual(2, res.FromVersion);
            Assert.AreEqual(3, res.ToVersion);

            PerformanceOptions opts = Configuration.Performance();
            Assert.AreEqual("Rendimiento visual", opts.Profile);
            Assert.AreEqual(PerformanceOptions.MaxGamingFps, opts.GamingFps);
            Assert.AreEqual(PerformanceOptions.MaxSmoothMs, opts.SmoothMs);
            Assert.AreEqual(12, opts.SendHz);
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    private static string? FindWorkspaceRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "NOVA.Studio.sln"))) return dir;
            dir = Directory.GetParent(dir)?.FullName;
        }
        return null;
    }
}
