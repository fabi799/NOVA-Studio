param(
    [string]$OutDir = "",
    [int]$Repetitions = 3,
    [int]$SampleWindowSeconds = 15,
    [string]$GitExe = "C:\Program Files\Git\cmd\git.exe"
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path $env:TEMP ("nova_real_perf_" + (Get-Date -Format "yyyyMMdd_HHmmss"))
}
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

if (-not ("NovaPerfWin32" -as [type])) {
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;

public static class NovaPerfWin32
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
        return @{ Util = [double]$p[0]; Vram = [double]$p[1]; Power = [double]$p[2] }
    } catch {
        return @{ Util = 0.0; Vram = 0.0; Power = 0.0 }
    }
}

function Get-Percentile([double[]]$values, [double]$p) {
    if ($values.Count -eq 0) { return 0.0 }
    $sorted = $values | Sort-Object
    $idx = [Math]::Min($sorted.Count - 1, [Math]::Max(0, [int][Math]::Ceiling(($p / 100.0) * $sorted.Count) - 1))
    return [double]$sorted[$idx]
}

function Measure-ClosedBaseline([int]$windowSec) {
    $cpuSamples = New-Object System.Collections.Generic.List[double]
    $gpuUtil = New-Object System.Collections.Generic.List[double]
    $gpuVram = New-Object System.Collections.Generic.List[double]
    $gpuPower = New-Object System.Collections.Generic.List[double]
    [long]$pIdle = 0; [long]$pKernel = 0; [long]$pUser = 0
    [NovaPerfWin32]::GetSystemTimes([ref]$pIdle, [ref]$pKernel, [ref]$pUser) | Out-Null
    for ($i = 0; $i -lt $windowSec; $i++) {
        Start-Sleep -Milliseconds 1000
        [long]$idle = 0; [long]$kernel = 0; [long]$user = 0
        [NovaPerfWin32]::GetSystemTimes([ref]$idle, [ref]$kernel, [ref]$user) | Out-Null
        $dIdle = $idle - $pIdle
        $dSys = ($kernel - $pKernel) + ($user - $pUser)
        $pIdle = $idle; $pKernel = $kernel; $pUser = $user
        $cpuPct = if ($dSys -gt 0) { ((1.0 - ($dIdle / [double]$dSys)) * 100.0) } else { 0.0 }
        $cpuSamples.Add([Math]::Max(0.0, [Math]::Min(100.0, $cpuPct)))
        $g = Get-GpuSample
        $gpuUtil.Add($g.Util); $gpuVram.Add($g.Vram); $gpuPower.Add($g.Power)
    }
    return [PSCustomObject]@{
        SystemCpuAvgPct = [Math]::Round(($cpuSamples | Measure-Object -Average).Average, 2)
        GpuUtilAvgPct   = [Math]::Round(($gpuUtil | Measure-Object -Average).Average, 2)
        GpuVramAvgMiB   = [Math]::Round(($gpuVram | Measure-Object -Average).Average, 1)
        GpuPowerAvgW    = [Math]::Round(($gpuPower | Measure-Object -Average).Average, 2)
    }
}

function Measure-ProcessWindow([string]$exePath, [string]$argsStr, [int]$windowSec, [int]$warmupSec = 4) {
    $cores = [Environment]::ProcessorCount
    $swLaunch = [System.Diagnostics.Stopwatch]::StartNew()
    $procArgs = if ([string]::IsNullOrWhiteSpace($argsStr)) {
        "`"$exePath`""
    } else {
        "`"$exePath`" $argsStr"
    }
    $proc = Start-Process -FilePath "dotnet" -ArgumentList $procArgs -PassThru
    Start-Sleep -Seconds $warmupSec
    if ($proc.HasExited) {
        throw "Process exited prematurely (code=$($proc.ExitCode)): $exePath $argsStr"
    }
    $swLaunch.Stop()
    $proc.Refresh()
    $prevCpu = $proc.TotalProcessorTime.TotalSeconds
    $prevTime = Get-Date
    $ioStart = New-Object NovaPerfWin32+IO_COUNTERS
    [NovaPerfWin32]::GetProcessIoCounters($proc.Handle, [ref]$ioStart) | Out-Null

    $cpuSamples = New-Object System.Collections.Generic.List[double]
    $privSamples = New-Object System.Collections.Generic.List[double]
    $wsSamples = New-Object System.Collections.Generic.List[double]
    $commSamples = New-Object System.Collections.Generic.List[double]
    $thrSamples = New-Object System.Collections.Generic.List[int]
    $hdlSamples = New-Object System.Collections.Generic.List[int]
    $gdiSamples = New-Object System.Collections.Generic.List[int]
    $usrSamples = New-Object System.Collections.Generic.List[int]
    $gpuUtil = New-Object System.Collections.Generic.List[double]
    $gpuVram = New-Object System.Collections.Generic.List[double]
    $gpuPower = New-Object System.Collections.Generic.List[double]

    try {
        for ($s = 0; $s -lt $windowSec; $s++) {
            Start-Sleep -Milliseconds 1000
            if ($proc.HasExited) { throw "Process exited during measurement (code=$($proc.ExitCode))" }
            $proc.Refresh()
            $now = Get-Date
            $dt = [Math]::Max(0.1, ($now - $prevTime).TotalSeconds)
            $cpuNow = $proc.TotalProcessorTime.TotalSeconds
            $cpuPct = (($cpuNow - $prevCpu) / ($dt * $cores)) * 100.0
            $prevCpu = $cpuNow
            $prevTime = $now

            $cpuSamples.Add($cpuPct)
            $privSamples.Add($proc.PrivateMemorySize64 / 1MB)
            $wsSamples.Add($proc.WorkingSet64 / 1MB)
            $commSamples.Add($proc.PagedMemorySize64 / 1MB)
            $thrSamples.Add($proc.Threads.Count)
            $hdlSamples.Add($proc.HandleCount)
            $gdiSamples.Add([int][NovaPerfWin32]::GetGuiResources($proc.Handle, 0))
            $usrSamples.Add([int][NovaPerfWin32]::GetGuiResources($proc.Handle, 1))
            $g = Get-GpuSample
            $gpuUtil.Add($g.Util); $gpuVram.Add($g.Vram); $gpuPower.Add($g.Power)
        }
        $ioEnd = New-Object NovaPerfWin32+IO_COUNTERS
        [NovaPerfWin32]::GetProcessIoCounters($proc.Handle, [ref]$ioEnd) | Out-Null

        return [PSCustomObject]@{
            CpuAvgPct       = [Math]::Round(($cpuSamples | Measure-Object -Average).Average, 4)
            CpuMaxPct       = [Math]::Round(($cpuSamples | Measure-Object -Maximum).Maximum, 4)
            CpuP95Pct       = [Math]::Round((Get-Percentile $cpuSamples.ToArray() 95), 4)
            PrivateAvgMiB   = [Math]::Round(($privSamples | Measure-Object -Average).Average, 2)
            WorkingSetMiB   = [Math]::Round(($wsSamples | Measure-Object -Average).Average, 2)
            CommittedMiB    = [Math]::Round(($commSamples | Measure-Object -Average).Average, 2)
            ThreadsAvg      = [Math]::Round(($thrSamples | Measure-Object -Average).Average, 1)
            HandlesAvg      = [Math]::Round(($hdlSamples | Measure-Object -Average).Average, 1)
            GdiObjectsAvg   = [Math]::Round(($gdiSamples | Measure-Object -Average).Average, 1)
            UserObjectsAvg  = [Math]::Round(($usrSamples | Measure-Object -Average).Average, 1)
            DiskReadDeltaB  = [long]($ioEnd.ReadTransferCount - $ioStart.ReadTransferCount)
            DiskWriteDeltaB = [long]($ioEnd.WriteTransferCount - $ioStart.WriteTransferCount)
            GpuUtilAvgPct   = [Math]::Round(($gpuUtil | Measure-Object -Average).Average, 2)
            GpuVramAvgMiB   = [Math]::Round(($gpuVram | Measure-Object -Average).Average, 1)
            GpuPowerAvgW    = [Math]::Round(($gpuPower | Measure-Object -Average).Average, 2)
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

function Prepare-Worktree([string]$ref, [string]$wtPath, [string]$mutexTag) {
    if (Test-Path $wtPath) {
        & $GitExe -C $repoRoot worktree remove --force $wtPath 2>$null | Out-Null
        if (Test-Path $wtPath) { Remove-Item -Recurse -Force $wtPath }
    }
    & $GitExe -C $repoRoot worktree add --detach $wtPath $ref | Out-Null
    # Patch isolated mutex & temp root ONLY in temporary worktree so live instance is never disturbed
    $appFile = Join-Path $wtPath "src\NOVA.Studio\Nova\App.cs"
    if (Test-Path $appFile) {
        $src = Get-Content $appFile -Raw
        $src = $src.Replace('new Mutex(initiallyOwned: true, "Local\\NOVA-Studio-Desktop" + RuntimeState.InstanceSuffix', "new Mutex(initiallyOwned: true, `"Local\\NOVA-Studio-Bench-$mutexTag`"")
        $src = $src.Replace('new Mutex(initiallyOwned: true, "Local\\NOVA-Studio-Desktop"', "new Mutex(initiallyOwned: true, `"Local\\NOVA-Studio-Bench-$mutexTag`"")
        $src = $src.Replace('Store.Init();', "Store.Root = Path.Combine(Path.GetTempPath(), `"nova_bench_$mutexTag`"); Store.Init();")
        Set-Content -Path $appFile -Value $src -Encoding UTF8
    }
    $sln = Join-Path $wtPath "NOVA.Studio.sln"
    $csproj = Join-Path $wtPath "src\NOVA.Studio\NOVA.Studio.csproj"
    if (Test-Path $sln) {
        dotnet build $sln -c Release -p:Platform=x64 -m:1 | Out-Null
    } else {
        dotnet build $csproj -c Release -p:Platform=x64 -m:1 | Out-Null
    }
    $dll = Get-ChildItem -Path (Join-Path $wtPath "src\NOVA.Studio\bin") -Filter "NOVA.Studio.dll" -Recurse | Where-Object { $_.FullName -notmatch "\\obj\\" } | Select-Object -First 1
    if (-not $dll) { throw "Built NOVA.Studio.dll not found in $wtPath" }
    return $dll.FullName
}

Write-Host "=== NOVA Studio Real Performance Suite ===" -ForegroundColor Cyan
Write-Host "Output directory: $OutDir"

$wtV4 = Join-Path $OutDir "wt-v4"
$wtBefore = Join-Path $OutDir "wt-rc5-before"
$rc5AfterDll = (Resolve-Path (Join-Path $repoRoot "src\NOVA.Studio\bin\x64\Release\net10.0-windows7.0\NOVA.Studio.dll")).Path

Write-Host "Building temporary isolated worktrees (v4.0.0-baseline and 5220a5b)..."
$v4Exe = Prepare-Worktree -ref "v4.0.0-baseline" -wtPath $wtV4 -mutexTag "v4"
$beforeExe = Prepare-Worktree -ref "5220a5b" -wtPath $wtBefore -mutexTag "rc5before"

# Pre-seed StartHidden=true for hidden-tray isolated comparison
foreach ($tag in @("v4", "rc5before")) {
    $d = Join-Path (Join-Path $env:TEMP "nova_bench_$tag") "data"
    New-Item -ItemType Directory -Path $d -Force | Out-Null
    '{"StartHidden":true,"SoftwareRender":true}' | Set-Content -Path (Join-Path $d "performance.json") -Encoding UTF8
}
$isoHiddenDir = Join-Path (Join-Path $env:TEMP "nova_iso_perfhid") "data"
New-Item -ItemType Directory -Path $isoHiddenDir -Force | Out-Null
'{"StartHidden":true,"SoftwareRender":true}' | Set-Content -Path (Join-Path $isoHiddenDir "performance.json") -Encoding UTF8

$allResults = New-Object System.Collections.Generic.List[object]

try {
    Write-Host "1/4 Measuring Closed System Baseline ($Repetitions reps)..."
    $closedRuns = @()
    for ($r = 1; $r -le $Repetitions; $r++) {
        $closedRuns += Measure-ClosedBaseline -windowSec $SampleWindowSeconds
    }
    $closedRuns | ConvertTo-Json -Depth 4 | Set-Content -Path (Join-Path $OutDir "closed_baseline.json") -Encoding UTF8

    $targets = @(
        @{ Name = "v4.0.0-visible";       Exe = $v4Exe;       Args = "" },
        @{ Name = "v4.0.0-hidden";        Exe = $v4Exe;       Args = "--startup" },
        @{ Name = "rc5-before-visible";   Exe = $beforeExe;   Args = "" },
        @{ Name = "rc5-before-hidden";    Exe = $beforeExe;   Args = "--startup" },
        @{ Name = "rc5-after-visible";    Exe = $rc5AfterDll; Args = "--isolated-instance perfvis --force-simulation" },
        @{ Name = "rc5-after-hidden";     Exe = $rc5AfterDll; Args = "--isolated-instance perfhid --startup --force-simulation" },
        @{ Name = "rc5-after-ultra";      Exe = $rc5AfterDll; Args = "--isolated-instance perfhid --startup --force-simulation --profile-override Ultraeficiente" },
        @{ Name = "rc5-after-gaming";     Exe = $rc5AfterDll; Args = "--isolated-instance perfhid --startup --force-simulation --profile-override Gaming" },
        @{ Name = "rc5-after-visual";     Exe = $rc5AfterDll; Args = "--isolated-instance perfhid --startup --force-simulation --profile-override `"Rendimiento visual`"" }
    )

    Write-Host "2/4 Measuring live Windows process metrics across $($targets.Count) configs x $Repetitions reps..."
    foreach ($t in $targets) {
        for ($r = 1; $r -le $Repetitions; $r++) {
            Write-Host "  -> $($t.Name) [rep $r/$Repetitions]"
            $m = Measure-ProcessWindow -exePath $t.Exe -argsStr $t.Args -windowSec $SampleWindowSeconds
            $m | Add-Member -NotePropertyName "Config" -NotePropertyValue $t.Name
            $m | Add-Member -NotePropertyName "Repetition" -NotePropertyValue $r
            $allResults.Add($m)
        }
    }
    $allResults | Export-Csv -Path (Join-Path $OutDir "process_metrics_raw.csv") -NoTypeInformation -Encoding UTF8
    $allResults | ConvertTo-Json -Depth 4 | Set-Content -Path (Join-Path $OutDir "process_metrics_raw.json") -Encoding UTF8

    Write-Host "3/4 Running RC5-after --profile-probe ($Repetitions reps)..."
    for ($r = 1; $r -le $Repetitions; $r++) {
        $probeOut = Join-Path $OutDir ("probe_after_rep{0}.json" -f $r)
        dotnet $rc5AfterDll --profile-probe $probeOut | Out-Null
    }

    Write-Host "4/4 Running NOVA.Studio.Benchmarks..."
    $benchOut = Join-Path $OutDir "benchmarks_after.txt"
    dotnet run --project (Join-Path $repoRoot "benchmarks\NOVA.Studio.Benchmarks\NOVA.Studio.Benchmarks.csproj") -c Release -p:Platform=x64 --no-build | Tee-Object -FilePath $benchOut | Out-Null

    Write-Host "=== Real Performance Suite Complete ===" -ForegroundColor Green
}
finally {
    Write-Host "Cleaning temporary worktrees..."
    foreach ($wt in @($wtV4, $wtBefore)) {
        if (Test-Path $wt) {
            & $GitExe -C $repoRoot worktree remove --force $wt 2>$null | Out-Null
            if (Test-Path $wt) { Remove-Item -Recurse -Force $wt -ErrorAction SilentlyContinue }
        }
    }
}
