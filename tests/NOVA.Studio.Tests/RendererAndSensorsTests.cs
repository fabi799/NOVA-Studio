using System;
using System.Diagnostics;
using System.Linq;
using System.Windows.Media.Imaging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nova;

namespace NOVA.Studio.Tests;

[TestClass]
public sealed class RendererAndSensorsTests
{
    [TestMethod]
    public void TemplatesRenderAndComposeTransparencyOverBlack()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            TestHelpers.RunSta(() =>
            {
                using Sensors sensors = new();
                Renderer renderer = new();
                foreach (Project tpl in Templates.All())
                {
                    Store.Validate(tpl);
                    RenderTargetBitmap bmp = renderer.Render(tpl, sensors);
                    Assert.AreEqual(320, bmp.PixelWidth);
                    Assert.AreEqual(480, bmp.PixelHeight);
                }

                byte[] transparent = Renderer.Pixels(renderer.Render(new Project { Background = "#00112233" }, sensors));
                Assert.AreEqual(0, transparent[0]);
                Assert.AreEqual(0, transparent[1]);
                Assert.AreEqual(0, transparent[2]);
                Assert.AreEqual(255, transparent[3]);
            });
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public void DrawTextAndIconLayersWithSameGlyphDoNotCollideInCache()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            TestHelpers.RunSta(() =>
            {
                using Sensors sensors = new();
                Renderer renderer = new();

                Layer textLayer = new()
                {
                    Id = "t1",
                    Kind = "Text",
                    Text = "\uE700",
                    Font = "Segoe UI",
                    FontSize = 36,
                    X = 10,
                    Y = 10,
                    Width = 100,
                    Height = 60,
                    Color = "#FFFFFF"
                };
                Layer iconLayer = new()
                {
                    Id = "i1",
                    Kind = "Icon",
                    Text = "\uE700",
                    Font = "Segoe UI",
                    FontSize = 36,
                    X = 10,
                    Y = 100,
                    Width = 100,
                    Height = 60,
                    Color = "#FFFFFF"
                };

                Project p1 = new() { Background = "#000000", Layers = [textLayer] };
                Project p2 = new() { Background = "#000000", Layers = [iconLayer] };

                byte[] pxText = Renderer.Pixels(renderer.Render(p1, sensors));
                byte[] pxIcon = Renderer.Pixels(renderer.Render(p2, sensors));
                // Icon switches typeface to Segoe Fluent Icons vs Segoe UI text glyph; rendered buffers must differ
                Assert.IsFalse(pxText.SequenceEqual(pxIcon), "Text and Icon layers collided on cached FormattedText.");
            });
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public void GifDecodeRespectsFramesDelaysAndBudget()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            TestHelpers.RunSta(() =>
            {
                AnimatedBackground.Create();
                var (frames, delays) = GifFrames.Decode(Store.Resolve("nova-ambient.gif"));
                Assert.AreEqual(4, frames.Length);
                Assert.IsTrue(delays.All(d => d == 1000));
                Assert.IsFalse(Renderer.Pixels(frames[0]).SequenceEqual(Renderer.Pixels(frames[3])));
                Assert.ThrowsException<System.IO.InvalidDataException>(() => GifFrames.CheckBudget(640, 480, 601));
            });
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public void PresentCaptureComputesFpsAndRecoversCleanly()
    {
        using PresentCapture cap = new();
        cap.Target(12345);
        for (int i = 0; i < 121; i++)
        {
            cap.Accept(12345, 1UL, i * 1000.0 / 60.0);
        }
        var (fps, ms) = cap.Read();
        Assert.IsTrue(fps.HasValue && Math.Abs(fps.Value - 60.0) < 0.001);
        Assert.IsTrue(ms.HasValue && Math.Abs(ms.Value - 1000.0 / 60.0) < 0.001);

        // Invalid PID and non-finite timestamp are ignored
        cap.Accept(99999, 1UL, 5000.0);
        cap.Accept(12345, 1UL, double.NaN);
        Assert.IsTrue(cap.Read().fps.HasValue);

        // Regression test: ETW lost events trigger temporary reset & full recovery on subsequent frames
        Assert.IsTrue(cap.HandleLostEventsIfAny(3));
        Assert.IsFalse(cap.HandleLostEventsIfAny(3), "Same cumulative lost count must not lock out future reads");
        for (int i = 0; i < 61; i++)
        {
            cap.Accept(12345, 1UL, 5000.0 + i * (1000.0 / 60.0));
        }
        var recovered = cap.Read();
        Assert.IsTrue(recovered.fps.HasValue && Math.Abs(recovered.fps.Value - 60.0) < 0.01);
    }

    [TestMethod]
    public void EditorHelpersGuidesLayerCommandsAndKeyboardShortcutsWork()
    {
        var snap = AlignmentGuides.Match(
            new System.Windows.Rect(51.5, 40, 60, 30),
            [new System.Windows.Rect(50, 100, 80, 30)],
            320,
            480);
        Assert.AreEqual(-1.5, snap.dx, 0.001);
        Assert.AreEqual(50.0, snap.x!.Value, 0.001);

        var far = AlignmentGuides.Match(
            new System.Windows.Rect(20, 20, 40, 20),
            [new System.Windows.Rect(150, 150, 40, 20)],
            320,
            480);
        Assert.IsNull(far.x);

        Layer l1 = new() { Id = "1", Name = "A", Group = "g1", X = 10, Y = 10 };
        Layer l2 = new() { Id = "2", Name = "B", Locked = true, X = 20, Y = 20 };
        Project p = new() { Layers = [l1, l2] };

        var copies = LayerCommands.Copies([l1], 5);
        Assert.AreNotEqual(l1.Id, copies[0].Id);
        Assert.AreNotEqual("g1", copies[0].Group);

        // Reorder respects locked neighbor vs selected
        LayerCommands.Reorder(p, ["2"], -1);
        Assert.AreEqual("1", p.Layers[0].Id); // l2 is locked so it didn't move

        KeyboardCommands.Validate(KeyboardCommands.Defaults);
        Assert.ThrowsException<System.IO.InvalidDataException>(() =>
            KeyboardCommands.Validate(new()
            {
                ["Guardar"] = "Ctrl+S",
                ["Duplicar"] = "Ctrl+S"
            }));
    }

    [TestMethod]
    public void PerformanceProfilesAndLaunchPolicyBehaveAsSpecified()
    {
        PerformanceOptions opt = new();
        Assert.AreEqual(2000, opt.Interval("a", "Voltage", false));
        Assert.AreEqual(60000, opt.Interval("a", "Disk", false));
        Assert.AreEqual(15000, opt.Interval("a", "StorageTemperature", false));

        opt.Profile = "Ahorro de recursos";
        Assert.AreEqual(2500, opt.Interval("a", "Load", false));
        opt.Profile = "Máxima fluidez";
        Assert.AreEqual(500, opt.Interval("a", "Load", false));
        opt.Profile = "Personalizado";
        opt.Individual["a"] = 3210;
        Assert.AreEqual(3210, opt.Interval("a", "Load", false));

        Assert.IsFalse(LaunchPolicy.RevealExisting(["--startup"]));
        Assert.IsTrue(LaunchPolicy.Hidden(["--startup"], true));
        Assert.IsTrue(LaunchPolicy.RevealExisting(Array.Empty<string>()));
        Assert.AreEqual(ProcessPriorityClass.High, LaunchPolicy.ResolvePriority("High", true, "Ahorro de recursos"));
        Assert.AreNotEqual(ProcessPriorityClass.RealTime, LaunchPolicy.ResolvePriority("RealTime", false, "Equilibrado"));
    }

    [TestMethod]
    public void StaticLayerEditUpdatesRenderedPixelsWithoutClearingUntouchedLayers()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            TestHelpers.RunSta(() =>
            {
                using Sensors sensors = new();
                Renderer renderer = new();

                Layer rect = new()
                {
                    Id = "rect1",
                    Kind = "Rectangle",
                    X = 10,
                    Y = 10,
                    Width = 100,
                    Height = 60,
                    Fill = "#FF0000",
                    Color = "#FF0000"
                };
                Layer title = new()
                {
                    Id = "txt1",
                    Kind = "Text",
                    Text = "ANTES",
                    X = 10,
                    Y = 90,
                    Width = 200,
                    Height = 40,
                    Color = "#FFFFFF",
                    FontSize = 24
                };
                Project proj = new() { Background = "#000000", Layers = [rect, title] };

                byte[] before = Renderer.Pixels(renderer.Render(proj, sensors, reuse: true));
                Assert.AreEqual(2, renderer.StaticLayerCacheCount);

                // Mutate only the rectangle fill and re-render with reuse=true (production path)
                rect.Fill = "#00FF00";
                byte[] afterFill = Renderer.Pixels(renderer.Render(proj, sensors, reuse: true));
                Assert.IsFalse(before.SequenceEqual(afterFill), "Static Rectangle fill change was ignored due to stale staticLayers cache.");
                Assert.AreEqual(2, renderer.StaticLayerCacheCount);

                // Mutate only the text layer and verify immediate visual update
                title.Text = "DESPUES";
                byte[] afterText = Renderer.Pixels(renderer.Render(proj, sensors, reuse: true));
                Assert.IsFalse(afterFill.SequenceEqual(afterText), "Static Text change was ignored due to stale staticLayers cache.");

                // Explicit selective invalidation removes only the target layer
                renderer.InvalidateLayer("rect1");
                Assert.AreEqual(1, renderer.StaticLayerCacheCount);
            });
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public void SensorsRetainLastValidValueWithAgeBeforeExpiringToNd()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            long now = Environment.TickCount64;
            Reading fresh = new("cpu.temp", "CPU Package", "CPU", "Temperature", "°C", 64.0)
            {
                SampledTick = now - 2000,
                LastValidTick = now - 2000,
                State = "Disponible"
            };
            Assert.IsFalse(Sensors.IsSoftStale(fresh, now, 1000));
            Assert.IsFalse(Sensors.IsHardExpired(fresh, now, 1000));

            // 10s old (between 6s fresh threshold and 30s hold limit): retained as cached with age
            Reading softStale = fresh with { SampledTick = now - 10_000, LastValidTick = now - 10_000 };
            Assert.IsTrue(Sensors.IsSoftStale(softStale, now, 1000));
            Assert.IsFalse(Sensors.IsHardExpired(softStale, now, 1000));

            // 45s old (past 30s hold limit): hard expired to N/D
            Reading hardExpired = fresh with { SampledTick = now - 45_000, LastValidTick = now - 45_000 };
            Assert.IsFalse(Sensors.IsSoftStale(hardExpired, now, 1000));
            Assert.IsTrue(Sensors.IsHardExpired(hardExpired, now, 1000));

            using Sensors sensors = new();
            sensors.ApplySimulatedReadings([softStale]);
            Reading? retained = sensors.Get("cpu.temp");
            Assert.IsNotNull(retained);
            Assert.AreEqual(64.0, retained.Value, "Soft-stale sensor must retain last valid value instead of N/D.");
            Assert.IsTrue(retained.IsStaleValue, "Retained soft-stale sensor must be flagged IsStaleValue=true.");
            Assert.IsTrue(retained.State.StartsWith("En caché (", StringComparison.Ordinal), $"Unexpected state: {retained.State}");

            // Renderer must display cached value with age (not N/D) and differ from both fresh and N/D
            TestHelpers.RunSta(() =>
            {
                Renderer renderer = new();
                Layer sensorLayer = new()
                {
                    Id = "s1",
                    Kind = "Sensor",
                    Sensor = "cpu.temp",
                    Unit = "°C",
                    Format = "0",
                    X = 10,
                    Y = 10,
                    Width = 220,
                    Height = 40,
                    Color = "#FFFFFF",
                    FontSize = 22
                };
                Project proj = new() { Background = "#000000", Layers = [sensorLayer] };

                byte[] stalePixels = Renderer.Pixels(renderer.Render(proj, sensors, reuse: false));

                sensors.ApplySimulatedReadings([fresh]);
                byte[] freshPixels = Renderer.Pixels(renderer.Render(proj, sensors, reuse: false));
                Assert.IsFalse(stalePixels.SequenceEqual(freshPixels), "Stale cached reading should include compact age indicator differing from fresh render.");

                sensors.ApplySimulatedReadings([hardExpired]);
                Reading? expired = sensors.Get("cpu.temp");
                Assert.IsNotNull(expired);
                Assert.IsNull(expired.Value, "Hard-expired sensor past hold limit must expire to null (N/D).");
                Assert.AreEqual("Obsoleto", expired.State);

                byte[] ndPixels = Renderer.Pixels(renderer.Render(proj, sensors, reuse: false));
                Assert.IsFalse(stalePixels.SequenceEqual(ndPixels), "Retained cached render must not show N/D.");
            });
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public async Task SensorsRunsOnDedicatedNonThreadPoolThread()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            using Sensors sensors = new();
            sensors.Start(board: false);
            await TestHelpers.WaitUntilAsync(() => !string.IsNullOrEmpty(sensors.WorkerThreadName), 5000);
            Assert.AreEqual("NOVA-Sensors", sensors.WorkerThreadName);
            Assert.IsFalse(sensors.WorkerIsThreadPool, "Sensors polling must run on a dedicated thread, not the ThreadPool.");
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }
}
