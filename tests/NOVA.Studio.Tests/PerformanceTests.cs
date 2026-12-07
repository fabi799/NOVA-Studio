using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nova;

namespace NOVA.Studio.Tests;

[TestClass]
public sealed class PerformanceTests
{
    [TestMethod]
    public void ImageLruCacheEnforcesMemoryBudgetAndEvictsOldest()
    {
        ImageLruCache<string> cache = new(maxBytes: 3 * 1024 * 1024);
        cache.Put("a", "A", 1024 * 1024);
        cache.Put("b", "B", 1024 * 1024);
        cache.Put("c", "C", 1024 * 1024);

        // Touch 'a' so 'b' becomes LRU
        Assert.IsTrue(cache.TryGet("a", out string? valA));
        Assert.AreEqual("A", valA);

        cache.Put("d", "D", 1024 * 1024);
        Assert.IsFalse(cache.TryGet("b", out _), "Least recently used entry 'b' should be evicted");
        Assert.IsTrue(cache.TryGet("a", out _));
        Assert.IsTrue(cache.TryGet("c", out _));
        Assert.IsTrue(cache.TryGet("d", out _));
        Assert.IsTrue(cache.TotalBytes <= cache.MaxBytes);
    }

    [TestMethod]
    public async Task BandDiffReducesDualZoneUsbBytesAndMaintainsPixelExactParity()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            RuntimeState.Options.SendHz = 30;
            RuntimeState.Options.BandDiff = true;
            RuntimeState.Options.Paused = false;
            RuntimeState.Options.ScreenOff = false;
            RuntimeState.OutputOff = false;
            RuntimeState.Suspended = false;

            using SimulationController sim = new();
            Preferences prefs = new() { Brightness = 80, Orientation = 0 };
            using Device dev = sim.CreateSimulatedDevice(prefs);

            byte[] frame = new byte[320 * 480 * 4];
            for (int i = 0; i < frame.Length; i += 4)
            {
                frame[i] = 16;
                frame[i + 1] = 24;
                frame[i + 2] = 32;
                frame[i + 3] = 255;
            }

            dev.Submit((byte[])frame.Clone(), 320, 480);
            await TestHelpers.WaitUntilAsync(() => dev.FramesSent >= 1);
            long bytesAfterBase = sim.VirtualPort.TotalBytesReceived;

            // Paint two separated horizontal zones (Shinobi layout: top y=40..90 + bottom y=400..450)
            PaintBox(frame, 320, 20, 40, 280, 50, 220, 40, 80);
            PaintBox(frame, 320, 20, 400, 280, 50, 120, 40, 220);

            dev.Submit((byte[])frame.Clone(), 320, 480);
            await TestHelpers.WaitUntilAsync(() => dev.FramesSent >= 2);
            long deltaBytes = sim.VirtualPort.TotalBytesReceived - bytesAfterBase;

            DiffComparisonResult parity = sim.VerifyFrameParity(frame, 320, 480);
            Assert.IsTrue(parity.ExactMatch, $"BandDiff pixel mismatch: {parity.MismatchedPixels}");
            Assert.IsTrue(deltaBytes < 70000, $"Expected BandDiff < 70,000 B (vs 229,606 B single rect), got {deltaBytes}");
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public void PresentCaptureRingBufferHandlesHighVolumeWraparoundAccurately()
    {
        using PresentCapture cap = new();
        cap.Target(4242);
        // Push 5000 frames at 120 FPS (exceeding 4096 ring capacity)
        for (int i = 0; i < 5000; i++)
        {
            cap.Accept(4242, 99UL, i * (1000.0 / 120.0));
        }
        var (fps, ms) = cap.Read();
        Assert.IsTrue(fps.HasValue && Math.Abs(fps.Value - 120.0) < 0.05, $"Expected ~120 FPS, got {fps}");
        Assert.IsTrue(ms.HasValue && Math.Abs(ms.Value - (1000.0 / 120.0)) < 0.05);
    }

    [TestMethod]
    public void ThumbnailServiceDecodesScaledAndCachesByMtime()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            string png = Path.Combine(root, "big.png");
            using (System.Drawing.Bitmap bmp = new(320, 480))
            {
                bmp.Save(png, System.Drawing.Imaging.ImageFormat.Png);
            }

            TestHelpers.RunSta(() =>
            {
                ThumbnailService svc = new() { DecodeWidth = 120 };
                var t1 = svc.GetAssetThumbnail(png);
                var t2 = svc.GetAssetThumbnail(png);
                Assert.IsNotNull(t1);
                Assert.AreEqual(120, t1.PixelWidth);
                Assert.AreSame(t1, t2, "Cached thumbnail should return same frozen BitmapSource");
            });
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public void FrameSchedulerRespectsConfiguredRenderHzAndGamingFpsWithout250msCap()
    {
        PerformanceOptions opts = new();
        opts.ApplyPreset("Equilibrado"); // RenderHz=30, SendHz=5, AnimationFps=30, GamingFps=10

        // Visible animated at 30 FPS -> ~33 ms (NOT 250 ms / 4 FPS!)
        int animVisibleMs = FrameScheduler.ComputeMinFrameIntervalMs(opts, visible: true, usbActive: false, animated: true, smoothing: false, gaming: false);
        Assert.AreEqual(33, animVisibleMs);

        // Visual performance profile at 60 FPS -> 16 ms
        opts.ApplyPreset("Rendimiento visual");
        int visual60Ms = FrameScheduler.ComputeMinFrameIntervalMs(opts, visible: true, usbActive: false, animated: true, smoothing: false, gaming: false);
        Assert.AreEqual(16, visual60Ms);

        // Gaming mode caps animated FPS to GamingFps (20 FPS -> 50 ms)
        int gamingMs = FrameScheduler.ComputeMinFrameIntervalMs(opts, visible: true, usbActive: false, animated: true, smoothing: false, gaming: true);
        Assert.AreEqual(50, gamingMs);

        // Hidden with active USB caps render cadence to SendHz (15 Hz -> 66 ms)
        int hiddenUsbMs = FrameScheduler.ComputeMinFrameIntervalMs(opts, visible: false, usbActive: true, animated: true, smoothing: false, gaming: false);
        Assert.AreEqual(66, hiddenUsbMs);

        // Hidden idle tick stays at 2000 ms to preserve ~0% idle CPU
        int idleTickMs = FrameScheduler.ComputeTickIntervalMs(opts, visible: false, usbActive: false, simSensors: false, animated: false, smoothing: false, gaming: false, isEditor: false);
        Assert.AreEqual(FrameScheduler.IdleHiddenTickMs, idleTickMs);
    }

    [TestMethod]
    public async Task ThumbnailServiceEnforcesMemoryBudgetInvalidatesOnMtimeAndCancels()
    {
        string root = TestHelpers.CreateIsolatedRoot("nova_thumb_");
        try
        {
            string[] files = new string[4];
            for (int i = 0; i < files.Length; i++)
            {
                files[i] = Path.Combine(root, $"img_{i}.png");
                using System.Drawing.Bitmap bmp = new(320, 480);
                bmp.Save(files[i], System.Drawing.Imaging.ImageFormat.Png);
            }

            // Budget of 200 KiB fits ~2 scaled 120x180 (~86 KiB each) thumbnails, forcing LRU eviction on 4 images
            ThumbnailService svc = new(maxBytes: 200L * 1024L, maxConcurrentDecodes: 2) { DecodeWidth = 120 };
            foreach (string f in files)
            {
                var img = await svc.GetAssetThumbnailAsync(f);
                Assert.IsNotNull(img);
                Assert.AreEqual(120, img.PixelWidth);
            }
            Assert.IsTrue(svc.TotalBytes <= svc.MaxBytes, $"LRU budget exceeded: {svc.TotalBytes} > {svc.MaxBytes}");
            Assert.IsTrue(svc.Count <= 2, $"Expected LRU eviction to <= 2 items, got {svc.Count}");

            // Mtime invalidation reloads cleanly
            var before = svc.GetAssetThumbnail(files[3]);
            File.SetLastWriteTimeUtc(files[3], DateTime.UtcNow.AddSeconds(5));
            var after = svc.GetAssetThumbnail(files[3]);
            Assert.IsNotNull(after);
            Assert.AreNotSame(before, after, "ThumbnailService must invalidate when file mtime changes.");

            // Cancellation token stops async decode immediately
            using System.Threading.CancellationTokenSource cts = new();
            cts.Cancel();
            await Assert.ThrowsExceptionAsync<TaskCanceledException>(() => svc.GetAssetThumbnailAsync(files[0], cts.Token));
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public void AsyncGifLoadingDecodesOffThreadInvokesImageReadyAndHandlesMissingFiles()
    {
        string root = TestHelpers.CreateIsolatedRoot("nova_agif_");
        try
        {
            AnimatedBackground.Create();
            TestHelpers.RunSta(() =>
            {
                using Sensors sensors = new();
                Renderer renderer = new() { AsyncGifLoading = true };
                using System.Threading.ManualResetEventSlim ready = new(false);
                string? readyAsset = null;
                renderer.ImageReady += asset =>
                {
                    readyAsset = asset;
                    ready.Set();
                };

                Project proj = new()
                {
                    Name = "AsyncGif",
                    Background = "#000000",
                    BackgroundAsset = AnimatedBackground.Name
                };

                // First render queues async decode without blocking
                byte[] initial = Renderer.Pixels(renderer.Render(proj, sensors, reuse: true));
                Assert.IsTrue(ready.Wait(5000), "Async GIF decoding did not fire ImageReady within timeout.");
                Assert.AreEqual(AnimatedBackground.Name, readyAsset);

                // Subsequent render uses cached decoded GIF frames
                byte[] decoded = Renderer.Pixels(renderer.Render(proj, sensors, reuse: true));
                Assert.IsFalse(initial.SequenceEqual(decoded), "Decoded GIF background should render visible pixels after ImageReady.");
                Assert.IsTrue(renderer.ImageCacheEntries >= 1);

                // Missing GIF records failure safely without throwing
                Project missingProj = new() { Name = "MissingGif", BackgroundAsset = "does-not-exist.gif" };
                _ = renderer.Render(missingProj, sensors, reuse: true);
                System.Threading.Thread.Sleep(150);
                _ = renderer.Render(missingProj, sensors, reuse: true);
            });
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    private static void PaintBox(byte[] buf, int strideW, int x, int y, int w, int h, byte b, byte g, byte r)
    {
        for (int row = y; row < y + h; row++)
        {
            for (int col = x; col < x + w; col++)
            {
                int idx = (row * strideW + col) * 4;
                buf[idx] = b;
                buf[idx + 1] = g;
                buf[idx + 2] = r;
                buf[idx + 3] = 255;
            }
        }
    }
}
