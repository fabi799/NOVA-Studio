param(
    [string]$OutDir = "",
    [int]$Repetitions = 3,
    [int]$WindowSeconds = 12,
    [int]$SoakMinutes = 10,
    [string]$GlWorkloadExe = ""
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$releaseDir = (Resolve-Path (Join-Path $repoRoot "src\NOVA.Studio\bin\x64\Release\net10.0-windows7.0")).Path
$novaExe = Join-Path $releaseDir "NOVA.Studio.exe"
$novaDll = Join-Path $releaseDir "NOVA.Studio.dll"

if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path ([System.IO.Path]::GetTempPath()) ("nova_final_bench_" + (Get-Date -Format "yyyyMMdd_HHmmss"))
}
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

if (-not ("NovaFinalWin32" -as [type])) {
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;

public static class NovaFinalWin32
{
    [StructLayout(LayoutKind.Sequential)]
    public struct IO_COUNTERS
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint GetGuiResources(IntPtr hProcess, uint uiFlags);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetProcessIoCounters(IntPtr hProcess, out IO_COUNTERS lpIoCounters);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetSystemTimes(out long idleTime, out long kernelTime, out long userTime);
}
"@
}

$nvidiaSmi = Join-Path $env:SystemRoot "System32\nvidia-smi.exe"
$hasNvidia = Test-Path $nvidiaSmi

function Get-GpuSample {
    if (-not $hasNvidia) { return @{ Util = 0.0; Vram = 0.0; Power = 0.0 } }
    try {
        $line = & $nvidiaSmi --query-gpu=utilization.gpu,memory.used,power.draw --format=csv,noheader,nounits 2>$null | Select-Object -First 1
        $p = $line.Split(",") | ForEach-Object { $_.Trim() }
        return @{ Util = [double]::Parse($p[0], [System.Globalization.CultureInfo]::InvariantCulture); Vram = [double]::Parse($p[1], [System.Globalization.CultureInfo]::InvariantCulture); Power = [double]::Parse($p[2], [System.Globalization.CultureInfo]::InvariantCulture) }
    } catch { return @{ Util = 0.0; Vram = 0.0; Power = 0.0 } }
}

function Get-Percentile([double[]]$values, [double]$p) {
    if ($values.Count -eq 0) { return 0.0 }
    $sorted = $values | Sort-Object
    $idx = [Math]::Min($sorted.Count - 1, [Math]::Max(0, [int][Math]::Ceiling(($p / 100.0) * $sorted.Count) - 1))
    return [double]$sorted[$idx]
}

function Measure-Closed([int]$sec) {
    $cpu = New-Object System.Collections.Generic.List[double]
    $gu = New-Object System.Collections.Generic.List[double]
    $gv = New-Object System.Collections.Generic.List[double]
    $gp = New-Object System.Collections.Generic.List[double]
    [long]$pI = 0; [long]$pK = 0; [long]$pU = 0
    [NovaFinalWin32]::GetSystemTimes([ref]$pI, [ref]$pK, [ref]$pU) | Out-Null
    for ($i = 0; $i -lt $sec; $i++) {
        Start-Sleep -Milliseconds 1000
        [long]$i2 = 0; [long]$k2 = 0; [long]$u2 = 0
        [NovaFinalWin32]::GetSystemTimes([ref]$i2, [ref]$k2, [ref]$u2) | Out-Null
        $dI = $i2 - $pI; $dS = ($k2 - $pK) + ($u2 - $pU)
        $pI = $i2; $pK = $k2; $pU = $u2
        $pct = if ($dS -gt 0) { (1.0 - ($dI / [double]$dS)) * 100.0 } else { 0.0 }
        $cpu.Add([Math]::Max(0.0, [Math]::Min(100.0, $pct)))
        $g = Get-GpuSample
        $gu.Add($g.Util); $gv.Add($g.Vram); $gp.Add($g.Power)
    }
    return [PSCustomObject]@{
        SystemCpuAvgPct = [Math]::Round(($cpu | Measure-Object -Average).Average, 2)
        GpuUtilAvgPct   = [Math]::Round(($gu | Measure-Object -Average).Average, 2)
        GpuVramAvgMiB   = [Math]::Round(($gv | Measure-Object -Average).Average, 1)
        GpuPowerAvgW    = [Math]::Round(($gp | Measure-Object -Average).Average, 2)
    }
}

function Measure-ExternalProcess([string]$exe, [string]$argsStr, [int]$sec, [int]$warmupSec = 4) {
    $cores = [Environment]::ProcessorCount
    $proc = Start-Process -FilePath $exe -ArgumentList $argsStr -PassThru
    Start-Sleep -Seconds $warmupSec
    if ($proc.HasExited) { throw "Process exited early (code=$($proc.ExitCode)): $exe $argsStr" }
    $proc.Refresh()
    $prevCpu = $proc.TotalProcessorTime.TotalSeconds
    $prevTime = Get-Date
    $io0 = New-Object NovaFinalWin32+IO_COUNTERS
    [NovaFinalWin32]::GetProcessIoCounters($proc.Handle, [ref]$io0) | Out-Null

    $cpu = New-Object System.Collections.Generic.List[double]
    $priv = New-Object System.Collections.Generic.List[double]
    $ws = New-Object System.Collections.Generic.List[double]
    $comm = New-Object System.Collections.Generic.List[double]
    $thr = New-Object System.Collections.Generic.List[int]
    $hdl = New-Object System.Collections.Generic.List[int]
    $gdi = New-Object System.Collections.Generic.List[int]
    $usr = New-Object System.Collections.Generic.List[int]
    $gu = New-Object System.Collections.Generic.List[double]
    $gv = New-Object System.Collections.Generic.List[double]
    $gp = New-Object System.Collections.Generic.List[double]

    try {
        for ($s = 0; $s -lt $sec; $s++) {
            Start-Sleep -Milliseconds 1000
            if ($proc.HasExited) { throw "Process exited during window (code=$($proc.ExitCode))" }
            $proc.Refresh()
            $now = Get-Date
            $dt = [Math]::Max(0.1, ($now - $prevTime).TotalSeconds)
            $cNow = $proc.TotalProcessorTime.TotalSeconds
            $cpu.Add([Math]::Max(0.0, (($cNow - $prevCpu) / ($dt * $cores)) * 100.0))
            $prevCpu = $cNow; $prevTime = $now
            $priv.Add($proc.PrivateMemorySize64 / 1MB)
            $ws.Add($proc.WorkingSet64 / 1MB)
            $comm.Add($proc.PagedMemorySize64 / 1MB)
            $thr.Add($proc.Threads.Count)
            $hdl.Add($proc.HandleCount)
            $gdi.Add([int][NovaFinalWin32]::GetGuiResources($proc.Handle, 0))
            $usr.Add([int][NovaFinalWin32]::GetGuiResources($proc.Handle, 1))
            $g = Get-GpuSample
            $gu.Add($g.Util); $gv.Add($g.Vram); $gp.Add($g.Power)
        }
        $io1 = New-Object NovaFinalWin32+IO_COUNTERS
        [NovaFinalWin32]::GetProcessIoCounters($proc.Handle, [ref]$io1) | Out-Null
        return [PSCustomObject]@{
            CpuAvgPct       = [Math]::Round(($cpu | Measure-Object -Average).Average, 4)
            CpuMaxPct       = [Math]::Round(($cpu | Measure-Object -Maximum).Maximum, 4)
            CpuP95Pct       = [Math]::Round((Get-Percentile $cpu.ToArray() 95), 4)
            PrivateAvgMiB   = [Math]::Round(($priv | Measure-Object -Average).Average, 2)
            PrivateMaxMiB   = [Math]::Round(($priv | Measure-Object -Maximum).Maximum, 2)
            WorkingSetAvgMiB= [Math]::Round(($ws | Measure-Object -Average).Average, 2)
            WorkingSetMaxMiB= [Math]::Round(($ws | Measure-Object -Maximum).Maximum, 2)
            CommittedAvgMiB = [Math]::Round(($comm | Measure-Object -Average).Average, 2)
            ThreadsAvg      = [Math]::Round(($thr | Measure-Object -Average).Average, 1)
            HandlesAvg      = [Math]::Round(($hdl | Measure-Object -Average).Average, 1)
            GdiObjectsAvg   = [Math]::Round(($gdi | Measure-Object -Average).Average, 1)
            UserObjectsAvg  = [Math]::Round(($usr | Measure-Object -Average).Average, 1)
            DiskReadDeltaB  = [long]($io1.ReadTransferCount - $io0.ReadTransferCount)
            DiskWriteDeltaB = [long]($io1.WriteTransferCount - $io0.WriteTransferCount)
            GpuUtilAvgPct   = [Math]::Round(($gu | Measure-Object -Average).Average, 2)
            GpuVramAvgMiB   = [Math]::Round(($gv | Measure-Object -Average).Average, 1)
            GpuPowerAvgW    = [Math]::Round(($gp | Measure-Object -Average).Average, 2)
        }
    }
    finally {
        if (-not $proc.HasExited) {
            $proc.CloseMainWindow() | Out-Null
            Start-Sleep -Milliseconds 1200
            if (-not $proc.HasExited) { $proc.Kill() }
        }
    }
}

Write-Host "=== NOVA Studio Final 11-Scenario Real Resource Benchmark ===" -ForegroundColor Cyan

# 1. Cold vs Warm Startup
Write-Host "1/4 Measuring Cold vs Warm Startup (NOVA.Studio.exe Release x64)..."
$coldDir = Join-Path ([System.IO.Path]::GetTempPath()) ("nova_cold_" + [Guid]::NewGuid().ToString("N").Substring(0,8))
Copy-Item -Path $releaseDir -Destination $coldDir -Recurse -Force
$coldExe = Join-Path $coldDir "NOVA.Studio.exe"
$coldHidJson = Join-Path $OutDir "startup_cold_hidden.json"
$coldVisJson = Join-Path $OutDir "startup_cold_visible.json"
& $coldExe --verify-hidden-startup $coldHidJson | Out-Null
& $coldExe --profile-probe $coldVisJson | Out-Null
if (Test-Path -LiteralPath $coldDir) { [System.IO.Directory]::Delete($coldDir, $true) }

for ($r = 1; $r -le $Repetitions; $r++) {
    & $novaExe --verify-hidden-startup (Join-Path $OutDir "startup_warm_hidden_r$r.json") | Out-Null
    & $novaExe --profile-probe (Join-Path $OutDir "probe_warm_r$r.json") | Out-Null
}

# 2. External Process + GPU/Power metrics across real operating modes
Write-Host "2/4 Measuring external process + GPU/Power across real modes ($Repetitions reps)..."
$closedList = @()
for ($r = 1; $r -le $Repetitions; $r++) { $closedList += Measure-Closed -sec $WindowSeconds }
$closedList | ConvertTo-Json -Depth 4 | Set-Content -Path (Join-Path $OutDir "closed_baseline.json") -Encoding UTF8

$hidData = Join-Path (Join-Path ([System.IO.Path]::GetTempPath()) "nova_iso_fbench_hid") "data"
New-Item -ItemType Directory -Path $hidData -Force | Out-Null
'{"StartHidden":true,"SoftwareRender":true}' | Set-Content -Path (Join-Path $hidData "performance.json") -Encoding UTF8

$modes = @(
    @{ Name = "1_HiddenTray_Idle";     Args = "--isolated-instance fbench_hid --startup" },
    @{ Name = "2_OpenHome_Idle";       Args = "--isolated-instance fbench_vis" },
    @{ Name = "3_Mode_Ultraeficiente"; Args = "--isolated-instance fbench_hid --startup --force-simulation --profile-override Ultraeficiente" },
    @{ Name = "4_Mode_Equilibrado";    Args = "--isolated-instance fbench_hid --startup --force-simulation --profile-override Equilibrado" },
    @{ Name = "5_Mode_Gaming";         Args = "--isolated-instance fbench_hid --startup --force-simulation --profile-override Gaming" },
    @{ Name = "6_Mode_Visual";         Args = "--isolated-instance fbench_hid --startup --force-simulation --profile-override `"Rendimiento visual`"" }
)

$extRows = New-Object System.Collections.Generic.List[object]
foreach ($m in $modes) {
    for ($r = 1; $r -le $Repetitions; $r++) {
        Write-Host "  -> $($m.Name) [rep $r/$Repetitions]"
        $res = Measure-ExternalProcess -exe $novaExe -argsStr $m.Args -sec $WindowSeconds
        $res | Add-Member -NotePropertyName "Scenario" -NotePropertyValue $m.Name
        $res | Add-Member -NotePropertyName "Repetition" -NotePropertyValue $r
        $extRows.Add($res)
    }
}
$extRows | ConvertTo-Json -Depth 4 | Set-Content -Path (Join-Path $OutDir "external_modes_raw.json") -Encoding UTF8

# 3. Under intensive GPU 3D load (optional external NovaGlWorkload.exe built by run-gpu-gaming-ab.ps1)
Write-Host "3/4 Measuring NOVA under intensive 3D OpenGL load ($Repetitions reps)..."
$glExe = $GlWorkloadExe
if (-not [string]::IsNullOrWhiteSpace($glExe) -and (Test-Path -LiteralPath $glExe)) {
    $glRows = New-Object System.Collections.Generic.List[object]
    $cores = [Environment]::ProcessorCount
    foreach ($modeName in @("Closed_Under3D", "RC5_Opt_Gaming_Under3D")) {
        for ($r = 1; $r -le $Repetitions; $r++) {
            $np = $null
            if ($modeName -ne "Closed_Under3D") {
                $np = Start-Process -FilePath $novaExe -ArgumentList "--isolated-instance fbench_hid --startup --force-simulation --profile-override Gaming" -PassThru
                Start-Sleep -Seconds 3
            }
            try {
                $glOut = Join-Path $OutDir ("gl_{0}_r{1}.json" -f $modeName, $r)
                $c0 = if ($np -and -not $np.HasExited) { $np.TotalProcessorTime.TotalSeconds } else { 0.0 }
                $t0 = Get-Date
                $gp = Start-Process -FilePath $glExe -ArgumentList "3 15 `"$glOut`"" -PassThru
                $gu = New-Object System.Collections.Generic.List[double]
                $gv = New-Object System.Collections.Generic.List[double]
                $gw = New-Object System.Collections.Generic.List[double]
                while (-not $gp.HasExited) {
                    $g = Get-GpuSample
                    $gu.Add($g.Util); $gv.Add($g.Vram); $gw.Add($g.Power)
                    Start-Sleep -Milliseconds 500
                }
                $el = [Math]::Max(1.0, ((Get-Date) - $t0).TotalSeconds)
                $nc = 0.0; $nPriv = 0.0; $nWs = 0.0
                if ($np -and -not $np.HasExited) {
                    $np.Refresh()
                    $nc = [Math]::Round((($np.TotalProcessorTime.TotalSeconds - $c0) / ($el * $cores)) * 100.0, 4)
                    $nPriv = [Math]::Round($np.PrivateMemorySize64 / 1MB, 2)
                    $nWs = [Math]::Round($np.WorkingSet64 / 1MB, 2)
                }
                $gl = Get-Content $glOut -Raw | ConvertFrom-Json
                $glRows.Add([PSCustomObject]@{
                    Scenario = $modeName; Repetition = $r; MeanFps = $gl.meanFps; Low1Fps = $gl.low1Fps; Low01Fps = $gl.low01Fps;
                    MeanMs = $gl.meanMs; P95Ms = $gl.p95Ms; P99Ms = $gl.p99Ms; Microstutters = $gl.microstutters;
                    NovaCpuPct = $nc; NovaPrivMiB = $nPriv; NovaWsMiB = $nWs;
                    GpuUtilAvgPct = [Math]::Round(($gu | Measure-Object -Average).Average, 2);
                    GpuVramAvgMiB = [Math]::Round(($gv | Measure-Object -Average).Average, 1);
                    GpuPowerAvgW  = [Math]::Round(($gw | Measure-Object -Average).Average, 2)
                })
            }
            finally {
                if ($np -and -not $np.HasExited) {
                    $np.CloseMainWindow() | Out-Null
                    Start-Sleep -Milliseconds 1000
                    if (-not $np.HasExited) { $np.Kill() }
                }
            }
        }
    }
    $glRows | ConvertTo-Json -Depth 4 | Set-Content -Path (Join-Path $OutDir "under_3d_load.json") -Encoding UTF8
}
else {
    Write-Host "  -> Skipping 3D load step (pass -GlWorkloadExe <path-to-NovaGlWorkload.exe> to enable)." -ForegroundColor Yellow
}

# 4. Post-optimization 10-minute soak verification (proves elimination of 100->191 MiB GC sawtooth)
Write-Host "4/4 Running post-optimization $SoakMinutes-minute soak verification..."
& (Join-Path $PSScriptRoot "run-endurance.ps1") -Minutes $SoakMinutes -SampleSeconds 15 -Executable $novaExe -IsolatedId soakOpt -ForceSimulation -StartHidden -OutputCsv (Join-Path $OutDir "soak_post_opt.csv")

Write-Host "=== Final 11-Scenario Resource Benchmark Complete ===" -ForegroundColor Green
