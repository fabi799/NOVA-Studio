using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nova;

namespace NOVA.Studio.Tests;

[TestClass]
public sealed class StressAndEnduranceTests
{
    [TestMethod]
    public void Stress_50xNovaImportExportCycle_NoUnboundedMemoryGrowth()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            string imgPath = Path.Combine(root, "bg.png");
            CreateTestPng(imgPath, 320, 480, Color.DarkSlateBlue);
            string asset = Store.AddAsset(imgPath);

            Project src = Templates.Hardware("StressExport", advanced: true);
            src.BackgroundAsset = asset;
            string novaFile = Path.Combine(root, "stress.nova");
            Store.Export(src, novaFile);

            // Warmup
            for (int i = 0; i < 5; i++)
            {
                Project p = Store.Import(novaFile);
                Assert.AreEqual(src.Layers.Count, p.Layers.Count);
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long memBefore = GC.GetTotalMemory(forceFullCollection: true);

            for (int i = 0; i < 50; i++)
            {
                string iterNova = Path.Combine(root, $"iter_{i % 4}.nova");
                Project imported = Store.Import(novaFile);
                Assert.AreEqual("StressExport", imported.Name);
                Assert.AreEqual(src.Layers.Count, imported.Layers.Count);
                Store.Export(imported, iterNova);
                Project reimported = Store.Import(iterNova);
                Assert.AreEqual(src.Layers.Count, reimported.Layers.Count);
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long memAfter = GC.GetTotalMemory(forceFullCollection: true);
            double deltaMiB = (memAfter - memBefore) / (1024.0 * 1024.0);
            Assert.IsTrue(deltaMiB < 25.0, $"Unexpected managed memory growth after 50x .nova cycles: {deltaMiB:F2} MiB");
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public async Task Stress_40xThumbnailRefreshAndRapidCancellation_CompletesCleanly()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            string[] files = new string[8];
            for (int i = 0; i < files.Length; i++)
            {
                files[i] = Path.Combine(root, $"thumb_{i}.png");
                CreateTestPng(files[i], 320, 480, Color.FromArgb(255, 20 + i * 25, 40, 120));
            }

            ThumbnailService svc = new();
            for (int cycle = 0; cycle < 40; cycle++)
            {
                using CancellationTokenSource cts = new();
                List<Task<BitmapSource?>> tasks = new(files.Length);
                foreach (string f in files)
                {
                    tasks.Add(svc.GetAssetThumbnailAsync(f, cts.Token));
                }

                if (cycle % 2 == 0)
                {
                    cts.Cancel();
                    try
                    {
                        await Task.WhenAll(tasks);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                }
                else
                {
                    BitmapSource?[] results = await Task.WhenAll(tasks);
                    foreach (BitmapSource? bmp in results)
                    {
                        Assert.IsNotNull(bmp);
                        Assert.IsTrue(bmp.IsFrozen);
                        Assert.AreEqual(120, bmp.PixelWidth);
                    }
                }
                if (cycle % 10 == 0)
                {
                    svc.Clear();
                }
            }
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public void Stress_ContinuousProfileAndGamingSwitching_PreservesInvariants()
    {
        string[] allProfiles =
        {
            "Ultraeficiente", "Equilibrado", "Rendimiento visual", "Personalizado",
            "Eficiencia", "Fluidez", "Ahorro de recursos", "Máxima fluidez"
        };

        PerformanceOptions opts = new();
        for (int round = 0; round < 30; round++)
        {
            foreach (string profile in allProfiles)
            {
                opts.Profile = profile;
                Configuration.Normalize(opts);
                Assert.AreEqual(profile, opts.Profile);

                string canonical = PerformanceOptions.CanonicalProfile(profile);
                Assert.IsTrue(Array.IndexOf(PerformanceOptions.OfficialProfiles, canonical) >= 0);

                foreach (bool gaming in new[] { false, true })
                {
                    int tempInterval = opts.Interval("cpu.temp", "Temperature", gaming);
                    int fanInterval = opts.Interval("fan.1", "Fan", gaming);
                    int fps = opts.Fps(gaming);
                    ProcessPriorityClass prio = LaunchPolicy.ResolvePriority(opts.Priority, gaming, profile);

                    Assert.IsTrue(tempInterval >= 250 && tempInterval <= 300000);
                    Assert.IsTrue(fanInterval >= 250 && fanInterval <= 300000);
                    Assert.IsTrue(fps >= 1 && fps <= 60);
                    Assert.IsTrue(Enum.IsDefined(typeof(ProcessPriorityClass), prio));
                }
            }
        }

        // Verify ApplyPreset sets distinct RenderHz/SendHz across official presets
        opts.ApplyPreset("Ultraeficiente");
        Assert.AreEqual("Ultraeficiente", opts.Profile);
        Assert.IsTrue(opts.Eco);
        int ultraSend = opts.SendHz;

        opts.ApplyPreset("Rendimiento visual");
        Assert.AreEqual("Rendimiento visual", opts.Profile);
        Assert.IsFalse(opts.Eco);
        Assert.IsTrue(opts.SendHz > ultraSend);
    }

    [TestMethod]
    public void Stress_150LayerComplexProjectRender_RemainsStableAndBounded()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            Project complex = new() { Name = "Stress150", Width = 320, Height = 480, Background = "#0B0E14" };
            string[] kinds = { "Text", "Sensor", "Bar", "Gauge", "Chart", "Rectangle", "Ellipse", "Line" };
            string[] sensorIds = { "cpu.load", "cpu.temp", "gpu.load", "gpu.temp", "system.ram.load", "present.fps" };

            for (int i = 0; i < 150; i++)
            {
                string kind = kinds[i % kinds.Length];
                complex.Layers.Add(new Layer
                {
                    Id = $"layer_{i}",
                    Kind = kind,
                    Text = kind == "Text" ? $"LBL {i}" : "",
                    Sensor = (kind is "Sensor" or "Bar" or "Gauge" or "Chart") ? sensorIds[i % sensorIds.Length] : "",
                    X = (i % 10) * 30,
                    Y = (i / 10) * 30,
                    Width = 56,
                    Height = 26,
                    FontSize = 11,
                    Color = "#E6EDF3",
                    Fill = "#1C2333",
                    Stroke = 2,
                    Maximum = 100
                });
            }

            TestHelpers.RunSta(() =>
            {
                using Sensors sensors = new();
                using SimulationController sim = new();
                sim.UseSimulatedSensors = true;
                sim.SensorSource.Scenario = SimulationScenario.Stress;
                sensors.SetCharts(new[] { "cpu.load", "gpu.load" });
                Renderer renderer = new();

                for (int frame = 0; frame < 60; frame++)
                {
                    sim.TickSensors(sensors, 0.2);
                    RenderTargetBitmap bmp = renderer.Render(complex, sensors, reuse: true);
                    Assert.AreEqual(320, bmp.PixelWidth);
                    Assert.AreEqual(480, bmp.PixelHeight);
                    if (frame == 59)
                    {
                        byte[] px = Renderer.Pixels(bmp);
                        bool hasNonZero = false;
                        for (int b = 0; b < px.Length; b += 16)
                        {
                            if (px[b] != 0)
                            {
                                hasNonZero = true;
                                break;
                            }
                        }
                        Assert.IsTrue(hasNonZero);
                    }
                }
            });
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public void Stress_ProlongedGifDecodeAndRenderCycling_RespectsLruBudget()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            string gifPath = Path.Combine(root, "anim_20f.gif");
            CreateMultiFrameGif(gifPath, 160, 240, 20);
            string asset = Store.AddAsset(gifPath);

            Project p = new() { Name = "GifStress", Width = 320, Height = 480, BackgroundAsset = asset };
            p.Layers.Add(new Layer
            {
                Id = "fps",
                Kind = "Sensor",
                Sensor = "present.fps",
                X = 16,
                Y = 16,
                Width = 120,
                Height = 32
            });

            TestHelpers.RunSta(() =>
            {
                using Sensors sensors = new();
                Renderer renderer = new();
                for (int i = 0; i < 100; i++)
                {
                    _ = renderer.AnimationStamp(p);
                    RenderTargetBitmap bmp = renderer.Render(p, sensors, reuse: true);
                    Assert.AreEqual(320, bmp.PixelWidth);
                }
                Assert.IsTrue(renderer.ImageCacheBytes <= 48L * 1024L * 1024L, $"LRU cache exceeded 48 MiB budget: {renderer.ImageCacheBytes} B");
                Assert.IsTrue(renderer.ImageCacheHits > 0, "Expected GIF cache hits during animation cycling.");
            });
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public async Task Stress_VirtualUsbDisconnectFaultAndSuspendResume_ZeroPixelDiffAfterRecovery()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            RuntimeState.Options.SendHz = 30;
            RuntimeState.Options.Paused = false;
            RuntimeState.Options.ScreenOff = false;
            RuntimeState.OutputOff = false;
            RuntimeState.Suspended = false;

            using SimulationController sim = new();
            Preferences prefs = new() { Brightness = 85, Orientation = 0, Reconnect = true };
            using Device dev = sim.CreateSimulatedDevice(prefs);

            byte[] finalFrame = null!;
            TestHelpers.RunSta(() =>
            {
                using Sensors sensors = new();
                sim.UseSimulatedSensors = true;
                sim.SensorSource.Scenario = SimulationScenario.Gaming;
                Renderer renderer = new();
                Project proj = Templates.Hardware("UsbStress", advanced: true);

                for (int cycle = 0; cycle < 10; cycle++)
                {
                    sim.TickSensors(sensors, 0.25);
                    RenderTargetBitmap bmp = renderer.Render(proj, sensors, reuse: true);
                    byte[] px = Renderer.Pixels(bmp);

                    if (cycle % 3 == 0)
                    {
                        sim.InjectCommsError();
                    }
                    else if (cycle % 3 == 1)
                    {
                        sim.SimulatedUsbConnected = false;
                        dev.Submit((byte[])px.Clone(), 320, 480);
                        Thread.Sleep(25);
                        sim.SimulatedUsbConnected = true;
                        dev.Reconnect();
                    }
                    else
                    {
                        sim.SimulatedSuspended = true;
                        dev.Notify();
                        Thread.Sleep(20);
                        sim.SimulatedSuspended = false;
                        dev.Notify();
                    }
                    finalFrame = px;
                }
            });

            // Clean recovery frame must match pixel-for-pixel in RGB565 space
            sim.SimulatedUsbConnected = true;
            sim.SimulatedSuspended = false;
            dev.Reconnect();
            long before = dev.FramesSent;
            dev.Submit((byte[])finalFrame.Clone(), 320, 480);
            await TestHelpers.WaitUntilAsync(() => dev.FramesSent > before, timeoutMs: 4000);

            DiffComparisonResult diff = sim.VerifyFrameParity(finalFrame, 320, 480);
            Assert.IsTrue(diff.ExactMatch, $"Expected 0 px diff after stress recovery, got {diff.MismatchedPixels}/{diff.TotalPixels}");
        }
        finally
        {
            RuntimeState.Suspended = false;
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public void Stress_CorruptedConfigAndMigrationRollback_RecoversSafely()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            string settingsPath = Path.Combine(root, "settings.json");
            string perfPath = Path.Combine(root, "performance.json");

            // Seed valid v4 config and migrate
            Store.Atomic(perfPath, Store.Serialize(new PerformanceOptions { Profile = "Ahorro de recursos", SendHz = 9 }));
            Store.Atomic(settingsPath, Store.Serialize(new Preferences { Brightness = 75, Port = "COM4" }));

            MigrationResult mig = MigrationService.MigrateIfNeeded(root);
            Assert.IsTrue(mig.Migrated);
            Assert.IsNotNull(mig.BackupDirectory);

            // Corrupt main JSON files: SafeFiles.Read must recover cleanly from .bak if present
            File.WriteAllText(settingsPath, "{ CORRUPT_JSON ");
            File.WriteAllText(perfPath, "[[[BROKEN");
            Preferences pBak = Configuration.Preferences();
            PerformanceOptions oBak = Configuration.Performance();
            Assert.IsNotNull(pBak);
            Assert.IsNotNull(oBak);
            Assert.AreEqual(9, oBak.SendHz);

            // Corrupt BOTH main JSON and .bak files repeatedly: must fall back cleanly to defaults
            for (int i = 0; i < 10; i++)
            {
                File.WriteAllText(settingsPath, "{ CORRUPT_JSON " + i);
                File.WriteAllText(settingsPath + ".bak", "{ CORRUPT_BAK " + i);
                File.WriteAllText(perfPath, "[[[BROKEN");
                File.WriteAllText(perfPath + ".bak", "[[[BROKEN_BAK");

                Preferences p = Configuration.Preferences();
                PerformanceOptions o = Configuration.Performance();
                Assert.IsNotNull(p);
                Assert.IsNotNull(o);
                Assert.AreEqual("AUTO", p.Port);
                Assert.AreEqual("Equilibrado", o.Profile);
            }

            // Restore from pre-migration backup and verify original values return intact
            MigrationService.RestoreBackup(root, mig.BackupDirectory!);
            Preferences restoredPrefs = Configuration.Preferences();
            PerformanceOptions restoredOpts = Configuration.Performance();
            Assert.AreEqual("COM4", restoredPrefs.Port);
            Assert.AreEqual(75, restoredPrefs.Brightness);
            Assert.AreEqual(9, restoredOpts.SendHz);
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    private static void CreateTestPng(string path, int width, int height, Color fill)
    {
        using Bitmap bmp = new(width, height, PixelFormat.Format32bppArgb);
        using Graphics g = Graphics.FromImage(bmp);
        g.Clear(fill);
        using SolidBrush accent = new(Color.FromArgb(255, 220, 80, 120));
        g.FillRectangle(accent, 16, 16, width - 32, 48);
        bmp.Save(path, ImageFormat.Png);
    }

    private static void CreateMultiFrameGif(string path, int width, int height, int frameCount)
    {
        GifBitmapEncoder encoder = new();
        for (int i = 0; i < frameCount; i++)
        {
            byte[] pixels = new byte[width * height * 4];
            byte r = (byte)((i * 13) % 256);
            byte g = (byte)((i * 29) % 256);
            byte b = (byte)((i * 47) % 256);
            for (int p = 0; p < pixels.Length; p += 4)
            {
                pixels[p] = b;
                pixels[p + 1] = g;
                pixels[p + 2] = r;
                pixels[p + 3] = 255;
            }
            BitmapSource frame = BitmapSource.Create(width, height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, width * 4);
            encoder.Frames.Add(BitmapFrame.Create(frame));
        }
        using FileStream fs = File.Create(path);
        encoder.Save(fs);
    }
}
