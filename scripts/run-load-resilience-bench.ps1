param(
    [ValidateSet("before", "after")]
    [string]$Phase = "before",
    [string]$OutDir = "",
    [int]$Repetitions = 3,
    [int]$DurationSeconds = 18,
    [string]$GitExe = "C:\Program Files\Git\cmd\git.exe"
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path ([System.IO.Path]::GetTempPath()) ("nova_load_bench_" + (Get-Date -Format "yyyyMMdd_HHmmss"))
}
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

# 1. Build self-contained WPF STA harness referencing current NOVA.Core & NOVA.Rendering
$harnessDir = Join-Path $OutDir ("harness_" + $Phase)
if (Test-Path -LiteralPath $harnessDir) { [System.IO.Directory]::Delete($harnessDir, $true) }
New-Item -ItemType Directory -Path $harnessDir -Force | Out-Null

$csproj = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0-windows7.0</TargetFramework>
    <UseWPF>true</UseWPF>
    <PlatformTarget>x64</PlatformTarget>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="$repoRoot\src\NOVA.Core\NOVA.Core.csproj" />
    <ProjectReference Include="$repoRoot\src\NOVA.Rendering\NOVA.Rendering.csproj" />
  </ItemGroup>
</Project>
"@
Set-Content -Path (Join-Path $harnessDir "NovaLoadBench.csproj") -Value $csproj -Encoding UTF8

$programCs = @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Nova;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string phase = args.Length > 0 ? args[0] : "before";
        int durationSec = args.Length > 1 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 18;
        string outJson = args.Length > 2 ? args[2] : "result.json";

        string isoRoot = Path.Combine(Path.GetTempPath(), "nova_load_iso_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(isoRoot);
        Store.Root = isoRoot;
        Store.Init();

        // Configure Equilibrado preset (exact production behavior)
        RuntimeState.Options = new PerformanceOptions();
        RuntimeState.Options.ApplyPreset("Equilibrado");
        RuntimeState.Options.SendHz = 10; // Realistic active display cadence (100 ms USB target)
        RuntimeState.Options.RenderHz = 30;
        RuntimeState.PublishOptions();
        EnvironmentPolicy.Priority();

        Preferences prefs = new()
        {
            Simulation = false,
            Reconnect = true,
            Port = "VIRTUAL",
            Brightness = 70
        };

        using VirtualScreenPort vport = new() { SimulatedConnected = true, LatencyMs = 25 };
        using Device device = new(prefs, _ => vport, () => "VIRTUAL");
        using Sensors sensors = new();
        Renderer renderer = new();
        Project proj = Templates.Hardware("NOVA Load Bench", advanced: true);

        // Seed initial valid sensor readings + start real LHM hardware polling
        string[] trackedIds = proj.Layers
            .Where(l => !string.IsNullOrEmpty(l.Sensor))
            .Select(l => l.Sensor)
            .Distinct()
            .ToArray();
        sensors.SetDemand(trackedIds, includeAll: false);
        sensors.Start(board: false);

        // Wait up to 3s for initial discovery & USB open
        Thread.Sleep(2500);

        // Inject realistic baseline values for sensors that may lack elevated MSR access so we can measure stale/ND retention under load
        sensors.ApplySimulatedReadings(new Reading[]
        {
            new("cpu.temp",  "CPU Package",       "CPU", "Temperature", "°C", 62.5) { State = "Disponible" },
            new("cpu.power", "CPU Package Power", "CPU", "Power",       "W",  85.0) { State = "Disponible" },
            new("cpu.load",  "CPU Total",         "CPU", "Load",        "%",  45.0) { State = "Disponible" },
            new("gpu.temp",  "GPU Core",          "GPU", "Temperature", "°C", 54.0) { State = "Disponible" },
            new("gpu.load",  "GPU Core",          "GPU", "Load",        "%",  22.0) { State = "Disponible" }
        });

        // Saturate ThreadPool briefly/intermittently (simulating concurrent async tasks like GIF/thumbnail/OS load)
        using CancellationTokenSource tpCts = new();
        int tpWorkers = Math.Max(4, Environment.ProcessorCount / 2);
        for (int i = 0; i < tpWorkers; i++)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                while (!tpCts.IsCancellationRequested)
                {
                    Thread.Sleep(40);
                }
            });
        }

        // Reflection helpers for after-only properties so same harness compiles cleanly against both before and after
        PropertyInfo? isStaleValueProp = typeof(Reading).GetProperty("IsStaleValue");
        PropertyInfo? hasPendingProp = typeof(Device).GetProperty("HasPendingFrame");
        FieldInfo? sensorErrorsField = typeof(Metrics).GetField("SensorErrors");
        FieldInfo? sensorStaleField = typeof(Metrics).GetField("SensorStaleFallbacks");

        List<double> tickIntervalsMs = new();
        List<double> renderLatMs = new();
        List<double> usbSendLatMs = new();
        double maxSensorPollMs = 0.0;
        long ndReadings = 0;
        long cachedReadings = 0;
        long validReadings = 0;
        long renderedCount = 0;
        long skippedBackpressure = 0;

        long framesSentStart = device.FramesSent;
        long droppedStart = RuntimeState.Metrics.Dropped;
        long usbErrStart = RuntimeState.Metrics.UsbErrors;

        using Process proc = Process.GetCurrentProcess();
        proc.Refresh();
        TimeSpan cpu0 = proc.TotalProcessorTime;
        int g0_0 = GC.CollectionCount(0);
        int g1_0 = GC.CollectionCount(1);
        int g2_0 = GC.CollectionCount(2);

        DispatcherPriority timerPrio = string.Equals(phase, "after", StringComparison.OrdinalIgnoreCase)
            ? DispatcherPriority.Render
            : DispatcherPriority.Background;

        Stopwatch totalSw = Stopwatch.StartNew();
        long lastTickTs = Stopwatch.GetTimestamp();
        double tickToMs = 1000.0 / Stopwatch.Frequency;
        int tickIndex = 0;

        DispatcherFrame frame = new();
        DispatcherTimer timer = new(timerPrio)
        {
            Interval = TimeSpan.FromMilliseconds(100) // 10 Hz target
        };

        timer.Tick += (_, _) =>
        {
            long nowTs = Stopwatch.GetTimestamp();
            double dtMs = (nowTs - lastTickTs) * tickToMs;
            lastTickTs = nowTs;
            if (tickIndex > 0) tickIntervalsMs.Add(dtMs);
            tickIndex++;

            if (RuntimeState.Metrics.SensorMs > maxSensorPollMs)
                maxSensorPollMs = RuntimeState.Metrics.SensorMs;

            // Check sensor health (including injected sensors that go stale after >6s under stall)
            foreach (string id in trackedIds)
            {
                Reading? r = sensors.Get(id);
                if (r == null || !r.Value.HasValue)
                {
                    ndReadings++;
                }
                else
                {
                    bool isCached = isStaleValueProp != null && (bool)(isStaleValueProp.GetValue(r) ?? false);
                    if (isCached) cachedReadings++;
                    else validReadings++;
                }
            }

            bool pending = hasPendingProp != null && (bool)(hasPendingProp.GetValue(device) ?? false);
            if (string.Equals(phase, "after", StringComparison.OrdinalIgnoreCase) && pending)
            {
                skippedBackpressure++;
            }
            else
            {
                long r0 = Stopwatch.GetTimestamp();
                var bmp = renderer.Render(proj, sensors, reuse: true);
                byte[] rented = Renderer.RentPixels(bmp);
                double rMs = (Stopwatch.GetTimestamp() - r0) * tickToMs;
                renderLatMs.Add(rMs);
                renderedCount++;
                device.Submit(rented, bmp.PixelWidth, bmp.PixelHeight, pooled: true);
                if (RuntimeState.Metrics.SendMs > 0) usbSendLatMs.Add(RuntimeState.Metrics.SendMs);
            }

            if (totalSw.Elapsed.TotalSeconds >= durationSec)
            {
                timer.Stop();
                frame.Continue = false;
            }
        };

        timer.Start();
        Dispatcher.PushFrame(frame);
        totalSw.Stop();
        tpCts.Cancel();

        proc.Refresh();
        TimeSpan cpu1 = proc.TotalProcessorTime;
        double elapsed = Math.Max(0.1, totalSw.Elapsed.TotalSeconds);
        double cpuPct = (cpu1 - cpu0).TotalSeconds / (elapsed * Environment.ProcessorCount) * 100.0;
        long framesSent = device.FramesSent - framesSentStart;
        long dropped = RuntimeState.Metrics.Dropped - droppedStart;
        long usbErr = RuntimeState.Metrics.UsbErrors - usbErrStart;
        long sensorErr = sensorErrorsField != null ? (long)(sensorErrorsField.GetValue(RuntimeState.Metrics) ?? 0L) : 0L;
        long sensorFallbacks = sensorStaleField != null ? (long)(sensorStaleField.GetValue(RuntimeState.Metrics) ?? 0L) : 0L;

        static (double avg, double p95, double max) Stats(List<double> list)
        {
            if (list.Count == 0) return (0, 0, 0);
            list.Sort();
            double avg = list.Average();
            double p95 = list[Math.Min(list.Count - 1, (int)Math.Ceiling(list.Count * 0.95) - 1)];
            double max = list[^1];
            return (Math.Round(avg, 2), Math.Round(p95, 2), Math.Round(max, 2));
        }

        var tStat = Stats(tickIntervalsMs);
        var rStat = Stats(renderLatMs);
        var uStat = Stats(usbSendLatMs);

        var result = new Dictionary<string, object>
        {
            ["phase"] = phase,
            ["durationSec"] = Math.Round(elapsed, 2),
            ["processPriority"] = proc.PriorityClass.ToString(),
            ["effectiveUsbFps"] = Math.Round(framesSent / elapsed, 2),
            ["renderedFps"] = Math.Round(renderedCount / elapsed, 2),
            ["framesSent"] = framesSent,
            ["renderedCount"] = renderedCount,
            ["droppedFrames"] = dropped,
            ["skippedBackpressure"] = skippedBackpressure,
            ["usbErrors"] = usbErr,
            ["tickAvgMs"] = tStat.avg,
            ["tickP95Ms"] = tStat.p95,
            ["tickMaxMs"] = tStat.max,
            ["renderAvgMs"] = rStat.avg,
            ["renderP95Ms"] = rStat.p95,
            ["renderMaxMs"] = rStat.max,
            ["usbSendAvgMs"] = uStat.avg,
            ["usbSendP95Ms"] = uStat.p95,
            ["usbSendMaxMs"] = uStat.max,
            ["sensorNdReadings"] = ndReadings,
            ["sensorCachedReadings"] = cachedReadings,
            ["sensorValidReadings"] = validReadings,
            ["sensorErrors"] = sensorErr,
            ["sensorStaleFallbacks"] = sensorFallbacks,
            ["maxSensorPollMs"] = Math.Round(maxSensorPollMs, 2),
            ["novaCpuPct"] = Math.Round(cpuPct, 3),
            ["privateMiB"] = Math.Round(proc.PrivateMemorySize64 / 1048576.0, 2),
            ["workingSetMiB"] = Math.Round(proc.WorkingSet64 / 1048576.0, 2),
            ["threads"] = proc.Threads.Count,
            ["handles"] = proc.HandleCount,
            ["gc0"] = GC.CollectionCount(0) - g0_0,
            ["gc1"] = GC.CollectionCount(1) - g1_0,
            ["gc2"] = GC.CollectionCount(2) - g2_0
        };

        File.WriteAllText(outJson, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        try { Directory.Delete(isoRoot, true); } catch { }
        return 0;
    }
}
'@
Set-Content -Path (Join-Path $harnessDir "Program.cs") -Value $programCs -Encoding UTF8

Write-Host "Building load-resilience harness ($Phase)..." -ForegroundColor Cyan
dotnet build (Join-Path $harnessDir "NovaLoadBench.csproj") -c Release -p:Platform=x64 -m:1 | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Failed to build NovaLoadBench" }
$benchExe = Join-Path $harnessDir "bin\x64\Release\net10.0-windows7.0\NovaLoadBench.exe"

# 2. Prepare 2 temporary worktrees for real parallel .NET builds (CPU + RAM + Disk stress)
$wt1 = Join-Path $OutDir "stress_wt1"
$wt2 = Join-Path $OutDir "stress_wt2"
foreach ($wt in @($wt1, $wt2)) {
    if (Test-Path -LiteralPath $wt) {
        & $GitExe -C $repoRoot worktree remove --force $wt 2>$null | Out-Null
        if (Test-Path -LiteralPath $wt) { [System.IO.Directory]::Delete($wt, $true) }
    }
    & $GitExe -C $repoRoot worktree add --detach $wt HEAD | Out-Null
    dotnet restore (Join-Path $wt "NOVA.Studio.sln") | Out-Null
}

try {
    Write-Host "=== Running $Phase load-resilience benchmark ($Repetitions reps x ${DurationSeconds}s under parallel .NET builds) ===" -ForegroundColor Cyan
    for ($r = 1; $r -le $Repetitions; $r++) {
        Write-Host "  [$Phase rep $r/$Repetitions] Starting parallel dotnet builds + CPU/disk stress..."
        $stopFile = Join-Path $OutDir "stop_stress.flag"
        if (Test-Path -LiteralPath $stopFile) { Remove-Item -LiteralPath $stopFile -Force }

        # Spawn 2 parallel continuous dotnet build loops (Normal priority, real MSBuild/csc/disk/RAM load)
        $buildScript = {
            param($slnPath, $flagPath)
            while (-not (Test-Path -LiteralPath $flagPath)) {
                dotnet build $slnPath -c Release -p:Platform=x64 --no-restore --no-incremental 2>&1 | Out-Null
            }
        }
        $j1 = Start-Job -ScriptBlock $buildScript -ArgumentList (Join-Path $wt1 "NOVA.Studio.sln"), $stopFile
        $j2 = Start-Job -ScriptBlock $buildScript -ArgumentList (Join-Path $wt2 "NOVA.Studio.sln"), $stopFile

        # Give parallel builds 2s to ramp up CPU & disk saturation
        Start-Sleep -Seconds 2

        $resJson = Join-Path $OutDir ("load_{0}_r{1}.json" -f $Phase, $r)
        & $benchExe $Phase $DurationSeconds $resJson
        if ($LASTEXITCODE -ne 0) { throw "NovaLoadBench failed with code $LASTEXITCODE" }

        New-Item -ItemType File -Path $stopFile -Force | Out-Null
        Wait-Job -Job $j1, $j2 -Timeout 30 | Out-Null
        Stop-Job -Job $j1, $j2 -ErrorAction SilentlyContinue | Out-Null
        Remove-Job -Job $j1, $j2 -Force -ErrorAction SilentlyContinue | Out-Null
        Remove-Item -LiteralPath $stopFile -Force -ErrorAction SilentlyContinue

        $parsed = Get-Content $resJson -Raw | ConvertFrom-Json
        Write-Host ("    -> Prio={0} | UsbFPS={1} | Tick(avg/p95/max)={2}/{3}/{4}ms | Drop={5} | N/D={6} | Cached={7} | CPU={8}% | Priv={9}MiB" -f $parsed.processPriority, $parsed.effectiveUsbFps, $parsed.tickAvgMs, $parsed.tickP95Ms, $parsed.tickMaxMs, $parsed.droppedFrames, $parsed.sensorNdReadings, $parsed.sensorCachedReadings, $parsed.novaCpuPct, $parsed.privateMiB)
    }
}
finally {
    foreach ($wt in @($wt1, $wt2)) {
        if (Test-Path -LiteralPath $wt) {
            & $GitExe -C $repoRoot worktree remove --force $wt 2>$null | Out-Null
            if (Test-Path -LiteralPath $wt) { [System.IO.Directory]::Delete($wt, $true) }
        }
    }
    & $GitExe -C $repoRoot worktree prune 2>$null | Out-Null
}
Write-Host "=== Load-resilience benchmark ($Phase) complete ===" -ForegroundColor Green
