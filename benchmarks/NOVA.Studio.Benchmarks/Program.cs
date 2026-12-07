using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nova;
using Color = System.Drawing.Color;
using DrawingPen = System.Drawing.Pen;
using PixelFormat = System.Drawing.Imaging.PixelFormat;

namespace NOVA.Studio.Benchmarks;

internal sealed class BenchPort : IScreenPort
{
    private readonly ManualResetEventSlim frameDone = new(false);
    public long BytesWritten;
    public int Writes;
    public bool IsOpen { get; private set; }

    public void Open() => IsOpen = true;

    public void Write(byte[] buffer, int offset, int count)
    {
        BytesWritten += count;
        Writes++;
        if (count > 6)
        {
            frameDone.Set();
        }
    }

    public void ResetSignal() => frameDone.Reset();

    public bool WaitFrame(int timeoutMs) => frameDone.Wait(timeoutMs);

    public void Dispose()
    {
        IsOpen = false;
        frameDone.Dispose();
    }
}

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string workspace = FindWorkspaceRoot();
        string scratchRoot = Path.Combine(Path.GetTempPath(), "nova_bench_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(scratchRoot);
        Store.Root = scratchRoot;
        Store.Init();

        try
        {
            Console.WriteLine($"=== NOVA Studio Benchmark Suite ===");
            Console.WriteLine($"Version: {typeof(Renderer).Assembly.GetName().Version}");
            Console.WriteLine($"OS: {Environment.OSVersion}");
            Console.WriteLine($"CPU Cores: {Environment.ProcessorCount}");
            Console.WriteLine($"Workspace: {workspace}");
            Console.WriteLine();

            BenchmarkShinobiRender(workspace);
            BenchmarkSyntheticComplexAndStaticEdit(scratchRoot);
            BenchmarkImageCacheThrash();
            BenchmarkGifDecode(scratchRoot);
            BenchmarkLibraryLoad(scratchRoot);
            BenchmarkUsbDiffAndEncode();
            BenchmarkHotPaths();
            BenchmarkPublishFootprint(workspace);
            return 0;
        }
        finally
        {
            try
            {
                if (Directory.Exists(scratchRoot))
                {
                    Directory.Delete(scratchRoot, recursive: true);
                }
            }
            catch
            {
            }
        }
    }

    private static string FindWorkspaceRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "NOVA.Studio.sln")))
            {
                return dir;
            }
            dir = Directory.GetParent(dir)?.FullName;
        }
        return Directory.GetCurrentDirectory();
    }

    private static void Measure(string name, int warmup, int iterations, Action action)
    {
        for (int i = 0; i < warmup; i++)
        {
            action();
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int g0Start = GC.CollectionCount(0);
        int g1Start = GC.CollectionCount(1);
        int g2Start = GC.CollectionCount(2);
        long allocStart = GC.GetTotalAllocatedBytes(precise: true);

        double[] samples = new double[iterations];
        Stopwatch totalSw = Stopwatch.StartNew();
        Stopwatch iterSw = new();
        for (int i = 0; i < iterations; i++)
        {
            iterSw.Restart();
            action();
            iterSw.Stop();
            samples[i] = iterSw.Elapsed.TotalMilliseconds;
        }
        totalSw.Stop();

        long allocEnd = GC.GetTotalAllocatedBytes(precise: true);
        int g0 = GC.CollectionCount(0) - g0Start;
        int g1 = GC.CollectionCount(1) - g1Start;
        int g2 = GC.CollectionCount(2) - g2Start;

        Array.Sort(samples);
        double avg = totalSw.Elapsed.TotalMilliseconds / iterations;
        double p95 = samples[(int)Math.Min(samples.Length - 1, Math.Ceiling(samples.Length * 0.95) - 1)];
        double allocPerIterKiB = (allocEnd - allocStart) / (double)iterations / 1024.0;

        Console.WriteLine($"[BENCH] {name,-45} | avg={avg,7:F3} ms | p95={p95,7:F3} ms | alloc={allocPerIterKiB,8:F2} KiB/op | GC={g0}/{g1}/{g2}");
    }

    private static void BenchmarkShinobiRender(string workspace)
    {
        string novaFile = Path.Combine(workspace, "Shinobi · Rojo y violeta.nova");
        if (!File.Exists(novaFile))
        {
            Console.WriteLine("[WARN] Shinobi .nova not found; skipping.");
            return;
        }

        Project shinobi = Store.Import(novaFile);
        using Sensors sensors = new();
        Renderer renderer = new();

        // Static sensors (unchanged) + Render + RentPixels
        Measure("Render Shinobi (200 frames, Render+RentPx)", warmup: 10, iterations: 200, () =>
        {
            RenderTargetBitmap bmp = renderer.Render(shinobi, sensors);
            byte[] rented = Renderer.RentPixels(bmp);
            ArrayPool<byte>.Shared.Return(rented);
        });

        // Production reuse=true path (same as MainWindow live render)
        Measure("Render Shinobi (reuse=true, 200 frames)", warmup: 10, iterations: 200, () =>
        {
            RenderTargetBitmap bmp = renderer.Render(shinobi, sensors, reuse: true);
            byte[] rented = Renderer.RentPixels(bmp);
            ArrayPool<byte>.Shared.Return(rented);
        });

        // Force full layer invalidate on each frame (simulating sensor revision changes)
        int step = 0;
        Measure("Render Shinobi (sensor change / step)", warmup: 5, iterations: 100, () =>
        {
            step++;
            shinobi.Layers.First(l => l.Kind == "Sensor").Text = $"V{step % 100}";
            RenderTargetBitmap bmp = renderer.Render(shinobi, sensors);
            byte[] rented = Renderer.RentPixels(bmp);
            ArrayPool<byte>.Shared.Return(rented);
        });
    }

    private static void BenchmarkSyntheticComplexAndStaticEdit(string scratchRoot)
    {
        string bgPng = Path.Combine(scratchRoot, "synth_bg.png");
        CreatePng(bgPng, 320, 480, 77);
        string assetId = Store.AddAsset(bgPng);

        Project complex = new() { Name = "Synthetic 31L", Width = 320, Height = 480, Background = "#080B12" };
        complex.Layers.Add(new Layer { Id = "bg", Name = "BG", Kind = "Image", X = 0, Y = 0, Width = 320, Height = 480, Asset = assetId });
        for (int i = 0; i < 5; i++)
            complex.Layers.Add(new Layer { Id = $"c{i}", Name = $"Card{i}", Kind = "Rectangle", X = 10, Y = 10 + i * 90, Width = 300, Height = 80 });
        for (int i = 0; i < 12; i++)
            complex.Layers.Add(new Layer { Id = $"t{i}", Name = $"Lbl{i}", Kind = "Text", Text = $"Label {i}", X = 16, Y = 14 + i * 36, Width = 120, Height = 24 });
        string[] sensorIds = ["cpu.load", "cpu.power", "cpu.temp", "gpu.load", "gpu.temp", "gpu.power", "gpu.clock", "gpu.voltage", "gpu.vram", "system.ram.used", "system.ram.load"];
        for (int i = 0; i < sensorIds.Length; i++)
            complex.Layers.Add(new Layer { Id = $"s{i}", Name = $"S{i}", Kind = "Sensor", Sensor = sensorIds[i], X = 150, Y = 14 + i * 40, Width = 140, Height = 28 });
        complex.Layers.Add(new Layer { Id = "b1", Name = "BarCPU", Kind = "Bar", Sensor = "cpu.load", X = 16, Y = 420, Width = 288, Height = 12 });
        complex.Layers.Add(new Layer { Id = "b2", Name = "BarGPU", Kind = "Bar", Sensor = "gpu.load", X = 16, Y = 444, Width = 288, Height = 12 });

        using Sensors sensors = new();
        SimulatedSensorSource sim = new() { Scenario = SimulationScenario.Gaming };
        sensors.ApplySimulatedReadings(sim.Sample(0.5));
        Renderer renderer = new();

        Measure("Render Synthetic 31L (reuse=true, 200f)", warmup: 10, iterations: 200, () =>
        {
            RenderTargetBitmap bmp = renderer.Render(complex, sensors, reuse: true);
            byte[] rented = Renderer.RentPixels(bmp);
            ArrayPool<byte>.Shared.Return(rented);
        });

        Layer editable = complex.Layers.First(l => l.Id == "t0");
        int step = 0;
        Measure("Render Static Layer Single Edit (100f)", warmup: 5, iterations: 100, () =>
        {
            editable.Text = $"Edit {++step % 100}";
            RenderTargetBitmap bmp = renderer.Render(complex, sensors, reuse: true);
            byte[] rented = Renderer.RentPixels(bmp);
            ArrayPool<byte>.Shared.Return(rented);
        });
    }

    private static void BenchmarkImageCacheThrash()
    {
        Project p = new() { Name = "CacheTest", Width = 320, Height = 480 };
        string[] assets = new string[12];
        for (int i = 0; i < 12; i++)
        {
            string tmp = Path.Combine(Store.Root, $"tile_{i}.png");
            CreatePng(tmp, 320, 480, i * 20);
            assets[i] = Store.AddAsset(tmp);
        }

        Layer imgLayer = new()
        {
            Id = "bgimg",
            Kind = "Image",
            X = 0,
            Y = 0,
            Width = 320,
            Height = 480,
            Asset = assets[0]
        };
        p.Layers.Add(imgLayer);

        using Sensors sensors = new();
        Renderer renderer = new();
        int idx = 0;

        Measure("Image Cache Thrash (12 PNGs x 60 renders)", warmup: 12, iterations: 60, () =>
        {
            imgLayer.Asset = assets[idx++ % 12];
            renderer.Invalidate();
            _ = renderer.Render(p, sensors);
        });
    }

    private static void BenchmarkGifDecode(string scratchRoot)
    {
        string gifPath = Path.Combine(scratchRoot, "bench_50f.gif");
        CreateMultiFrameGif(gifPath, 320, 480, 50);

        Measure("GifFrames.Decode (50 frames 320x480)", warmup: 1, iterations: 5, () =>
        {
            var res = GifFrames.Decode(gifPath);
            if (res.Frames.Length != 50)
            {
                throw new InvalidOperationException($"Unexpected frame count: {res.Frames.Length}");
            }
        });

        string gifAsset = Store.AddAsset(gifPath);
        Project gifProj = new() { Name = "GifStep", Width = 320, Height = 480, BackgroundAsset = gifAsset };
        using Sensors sensors = new();
        Renderer r = new();
        _ = r.Render(gifProj, sensors, reuse: true); // warm LRU cache
        Measure("GIF Playback Cached Stamp+Check (500 ticks)", warmup: 20, iterations: 500, () =>
        {
            _ = r.Animated(gifProj);
            _ = r.AnimationStamp(gifProj);
        });
    }

    private static void BenchmarkLibraryLoad(string scratchRoot)
    {
        string libRoot = Path.Combine(scratchRoot, "lib_bench");
        Store.Root = libRoot;
        Store.Init();

        for (int i = 0; i < 20; i++)
        {
            Project proj = Templates.Hardware($"Proj {i}", advanced: i % 2 == 1, style: i % 3 == 0 ? "normal" : "minimal");
            Store.Save(proj, Path.Combine(Store.Projects, $"proj_{i:D2}.json"));
        }

        for (int i = 0; i < 15; i++)
        {
            string tmp = Path.Combine(scratchRoot, $"lib_asset_{i}.png");
            CreatePng(tmp, 320, 480, i * 15);
            Store.AddAsset(tmp);
        }

        using Sensors sensors = new();
        Measure("Library Sync Full-Size Load (20p + 15a)", warmup: 1, iterations: 3, () =>
        {
            Renderer r = new();
            foreach (string file in Directory.GetFiles(Store.Projects, "*.json"))
            {
                Project p = Store.Load(file);
                _ = r.Render(p, sensors);
            }
            foreach (string file in Directory.GetFiles(Store.Assets))
            {
                using FileStream fs = new(file, FileMode.Open, FileAccess.Read, FileShare.Read);
                BitmapDecoder dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                _ = dec.Frames[0];
            }
        });

        string[] assetFiles = Directory.GetFiles(Store.Assets);
        Measure("ThumbnailService Cold Load (15 PNGs)", warmup: 1, iterations: 5, () =>
        {
            ThumbnailService coldSvc = new() { DecodeWidth = 120 };
            foreach (string f in assetFiles)
            {
                _ = coldSvc.GetAssetThumbnail(f);
            }
        });

        ThumbnailService warmSvc = new() { DecodeWidth = 120 };
        foreach (string f in assetFiles) _ = warmSvc.GetAssetThumbnail(f);
        Measure("ThumbnailService Cached Load (15 PNGs)", warmup: 5, iterations: 100, () =>
        {
            foreach (string f in assetFiles)
            {
                _ = warmSvc.GetAssetThumbnail(f);
            }
        });
    }

    private static void BenchmarkUsbDiffAndEncode()
    {
        // Measure Protocol.Rgb565 full & partial directly + full Device USB diff pipeline
        byte[] bgraA = new byte[320 * 480 * 4];
        byte[] bgraB = new byte[320 * 480 * 4];
        Array.Fill(bgraA, (byte)32);
        Array.Copy(bgraA, bgraB, bgraA.Length);

        Measure("Protocol.Rgb565 Full 320x480 (CPU only)", warmup: 20, iterations: 200, () =>
        {
            _ = Protocol.Rgb565(bgraA, 320, 0, 0, 320, 480);
        });

        // Device scenarios via BenchPort
        Preferences prefs = new() { Simulation = false, Port = "BENCH1", Brightness = 80, Orientation = 0 };
        RuntimeState.Options.SendHz = 30;
        RuntimeState.Options.Paused = false;
        RuntimeState.Options.ScreenOff = false;
        RuntimeState.OutputOff = false;

        BenchPort port = new();
        using Device dev = new(prefs, _ => port, () => "BENCH1");

        byte[] baseFrame = new byte[320 * 480 * 4];
        for (int i = 0; i < baseFrame.Length; i += 4)
        {
            baseFrame[i] = 10;
            baseFrame[i + 1] = 20;
            baseFrame[i + 2] = 30;
            baseFrame[i + 3] = 255;
        }

        // Seed initial previous frame
        port.ResetSignal();
        dev.Submit((byte[])baseFrame.Clone(), 320, 480);
        port.WaitFrame(3000);
        Thread.Sleep(50);

        RunDeviceScenario("USB Scenario A: Idle (0 px changed)", dev, port, baseFrame, _ => { });
        RunDeviceScenario("USB Scenario B: Small box (60x30)", dev, port, baseFrame, buf => PaintBox(buf, 320, 120, 200, 60, 30, 200, 50, 50));
        RunDeviceScenario("USB Scenario C: Shinobi top+bottom zones", dev, port, baseFrame, buf =>
        {
            PaintBox(buf, 320, 20, 40, 280, 50, 220, 40, 80);
            PaintBox(buf, 320, 20, 400, 280, 50, 120, 40, 220);
        });
        RunDeviceScenario("USB Scenario D: Full screen 320x480", dev, port, baseFrame, buf =>
        {
            for (int i = 0; i < buf.Length; i += 4)
            {
                buf[i] = (byte)(buf[i] ^ 0xFF);
            }
        });
    }

    private static void RunDeviceScenario(string label, Device dev, BenchPort port, byte[] baseFrame, Action<byte[]> mutate)
    {
        // Reset previous frame cleanly by submitting baseFrame first
        byte[] seed = (byte[])baseFrame.Clone();
        seed[0] ^= 0x10;
        port.ResetSignal();
        dev.Submit(seed, 320, 480);
        port.WaitFrame(1000);
        Thread.Sleep(45);

        long bytesBefore = port.BytesWritten;
        long framesBefore = dev.FramesSent;
        byte[] frame = (byte[])baseFrame.Clone();
        Array.Copy(seed, frame, seed.Length);
        mutate(frame);

        port.ResetSignal();
        Stopwatch sw = Stopwatch.StartNew();
        dev.Submit(frame, 320, 480);
        bool sent = port.WaitFrame(150);
        sw.Stop();
        Thread.Sleep(45);

        long bytesDelta = port.BytesWritten - bytesBefore;
        long framesDelta = dev.FramesSent - framesBefore;
        Console.WriteLine($"[USB]   {label,-45} | sent={framesDelta} | bytes={bytesDelta,8:N0} B | wait={sw.Elapsed.TotalMilliseconds,6:F2} ms (timeout={!sent})");
    }

    private static void BenchmarkHotPaths()
    {
        RuntimeState.Options.Exclusions = "explorer,NOVA.Studio,dwm";
        RuntimeState.Options.GamingApps = "game1,game2,cs2,valorant";
        Measure("EnvironmentPolicy.Update", warmup: 20, iterations: 300, EnvironmentPolicy.Update);

        using ProcessMeter meterNoGpu = new(gpu: false);
        Measure("ProcessMeter.Read (no GPU PDH)", warmup: 10, iterations: 100, () => _ = meterNoGpu.Read());

        using ProcessMeter meterGpu = new(gpu: true);
        Measure("ProcessMeter.Read (with GPU PDH)", warmup: 2, iterations: 15, () => _ = meterGpu.Read());

        using Sensors sensors = new();
        sensors.SetDemand(["cpu.load", "gpu.load", "system.ram.used", "system.ram.load", "present.fps"], includeAll: false);
        Measure("Sensors.Get + Visual (11 sensor lookups)", warmup: 20, iterations: 500, () =>
        {
            _ = sensors.Get("cpu.load");
            _ = sensors.Visual("cpu.load");
            _ = sensors.Get("gpu.load");
            _ = sensors.Visual("gpu.load");
            _ = sensors.Get("system.ram.used");
            _ = sensors.Visual("system.ram.used");
            _ = sensors.Get("system.ram.load");
            _ = sensors.Visual("system.ram.load");
            _ = sensors.Get("present.fps");
            _ = sensors.Visual("present.fps");
            _ = sensors.Snapshot;
        });
    }

    private static void BenchmarkPublishFootprint(string workspace)
    {
        string origDir = Path.Combine(workspace, "NOVA Studio");
        if (!Directory.Exists(origDir))
        {
            return;
        }

        int count = 0;
        long bytes = 0;
        foreach (string f in Directory.EnumerateFiles(origDir, "*", SearchOption.AllDirectories))
        {
            // Exclude user's data folder
            if (f.StartsWith(Path.Combine(origDir, "data"), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            count++;
            bytes += new FileInfo(f).Length;
        }
        Console.WriteLine($"[SIZE]  v4.0.0 Installed Payload (excl. data\\)   | files={count,4} | total={bytes / 1048576.0,7:F2} MiB ({bytes:N0} B)");
    }

    private static void CreatePng(string path, int w, int h, int seed)
    {
        using Bitmap bmp = new(w, h, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.FromArgb(255, (seed * 17) % 255, (seed * 43) % 255, (seed * 89) % 255));
            using DrawingPen p = new(Color.White, 2);
            g.DrawRectangle(p, 10, 10, w - 20, h - 20);
        }
        bmp.Save(path, ImageFormat.Png);
    }

    private static void CreateMultiFrameGif(string path, int w, int h, int frames)
    {
        using FileStream fs = File.Create(path);
        using BinaryWriter bw = new(fs);
        bw.Write(Encoding.ASCII.GetBytes("GIF89a"));
        bw.Write((ushort)w);
        bw.Write((ushort)h);
        bw.Write((byte)129); // global color table: 4 colors
        bw.Write((byte)0);
        bw.Write((byte)0);
        bw.Write(new byte[] { 17, 24, 32, 48, 80, 160, 200, 50, 90, 240, 240, 245 });
        bw.Write(new byte[] { 33, 255, 11 });
        bw.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"));
        bw.Write(new byte[] { 3, 1, 0, 0, 0 });

        for (int f = 0; f < frames; f++)
        {
            bw.Write(new byte[] { 33, 249, 4, 4, 3, 0, 0, 0, 44 }); // 30ms delay + image descriptor
            bw.Write((ushort)0);
            bw.Write((ushort)0);
            bw.Write((ushort)w);
            bw.Write((ushort)h);
            bw.Write((byte)0);
            bw.Write((byte)2); // LZW min code size = 2

            using MemoryStream data = new();
            int bits = 0;
            int buffer = 0;
            void Emit(int code)
            {
                buffer |= code << bits;
                bits += 3;
                while (bits >= 8)
                {
                    data.WriteByte((byte)buffer);
                    buffer >>= 8;
                    bits -= 8;
                }
            }

            int color = f % 4;
            int totalPixels = w * h;
            for (int p = 0; p < totalPixels; p++)
            {
                Emit(4);
                Emit(((p / Math.Max(1, w)) + f) % 4 == 0 ? color : (color + 1) % 4);
            }
            Emit(5); // EOI
            if (bits > 0) data.WriteByte((byte)buffer);

            byte[] arr = data.ToArray();
            for (int i = 0; i < arr.Length; i += 255)
            {
                int chunk = Math.Min(255, arr.Length - i);
                bw.Write((byte)chunk);
                bw.Write(arr, i, chunk);
            }
            bw.Write((byte)0);
        }
        bw.Write((byte)59);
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
