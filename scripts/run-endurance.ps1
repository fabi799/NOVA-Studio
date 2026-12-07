param(
    [int]$Minutes = 10,
    [int]$SampleSeconds = 30,
    [string]$Executable = "src\NOVA.Studio\bin\x64\Release\net10.0-windows7.0\NOVA.Studio.dll",
    [string]$OutputCsv = "endurance-report.csv",
    [string]$IsolatedId = "",
    [switch]$ForceSimulation,
    [switch]$StartHidden,
    [string]$ProfileOverride = ""
)

$ErrorActionPreference = "Stop"
$exeFull = (Resolve-Path $Executable).Path

if (-not ("NovaWin32Counters" -as [type])) {
    Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;

public static class NovaWin32Counters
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
}
"@
}

$nvidiaSmi = Join-Path $env:SystemRoot "System32\nvidia-smi.exe"
$hasNvidiaSmi = Test-Path $nvidiaSmi

function Get-GpuSnapshot {
    if (-not $hasNvidiaSmi) { return $null }
    try {
        $line = & $nvidiaSmi --query-gpu=utilization.gpu,memory.used,power.draw --format=csv,noheader,nounits 2>$null | Select-Object -First 1
        if ([string]::IsNullOrWhiteSpace($line)) { return $null }
        $parts = $line.Split(",") | ForEach-Object { $_.Trim() }
        if ($parts.Count -ge 3) {
            return [PSCustomObject]@{
                GpuUtilPct = [double]$parts[0]
                GpuVramMiB = [double]$parts[1]
                GpuPowerW  = [double]$parts[2]
            }
        }
    } catch {}
    return $null
}

$argList = New-Object System.Collections.Generic.List[string]
$isDll = $exeFull.EndsWith(".dll", [System.StringComparison]::OrdinalIgnoreCase)
if ($isDll) {
    $argList.Add("`"$exeFull`"")
}
$argList.Add("--startup")
if (-not [string]::IsNullOrWhiteSpace($IsolatedId)) {
    $argList.Add("--isolated-instance")
    $argList.Add($IsolatedId)
    if ($StartHidden) {
        $safeId = -join ($IsolatedId.ToCharArray() | Where-Object { [char]::IsLetterOrDigit($_) -or $_ -eq '-' -or $_ -eq '_' })
        $isoData = Join-Path (Join-Path $env:TEMP ("nova_iso_" + $safeId)) "data"
        New-Item -ItemType Directory -Path $isoData -Force | Out-Null
        '{"StartHidden":true,"SoftwareRender":true}' | Set-Content -Path (Join-Path $isoData "performance.json") -Encoding UTF8
    }
}
if ($ForceSimulation) {
    $argList.Add("--force-simulation")
}
if (-not [string]::IsNullOrWhiteSpace($ProfileOverride)) {
    $argList.Add("--profile-override")
    $argList.Add($ProfileOverride)
}

Write-Host "=== NOVA Studio Endurance Soak Runner ===" -ForegroundColor Cyan
Write-Host "Target: $exeFull"
Write-Host "Args: $($argList -join ' ')"
Write-Host "Duration: $Minutes min (sample every $SampleSeconds s)"
Write-Host "CSV Log: $OutputCsv"

$fileToRun = if ($isDll) { "dotnet" } else { $exeFull }
$proc = Start-Process -FilePath $fileToRun -ArgumentList ($argList -join " ") -PassThru
$cores = [Environment]::ProcessorCount
$rows = @()
$deadline = (Get-Date).AddMinutes($Minutes)
$prevCpu = $proc.TotalProcessorTime.TotalSeconds
$prevTime = Get-Date

try {
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Seconds $SampleSeconds
        if ($proc.HasExited) {
            throw "NOVA Studio exited unexpectedly with code $($proc.ExitCode)"
        }
        $proc.Refresh()
        $now = Get-Date
        $elapsed = [Math]::Max(0.1, ($now - $prevTime).TotalSeconds)
        $cpuNow = $proc.TotalProcessorTime.TotalSeconds
        $cpuPct = [Math]::Round((($cpuNow - $prevCpu) / ($elapsed * $cores)) * 100.0, 4)
        $privMiB = [Math]::Round($proc.PrivateMemorySize64 / 1MB, 2)
        $wsMiB = [Math]::Round($proc.WorkingSet64 / 1MB, 2)
        $committedMiB = [Math]::Round($proc.PagedMemorySize64 / 1MB, 2)
        $threads = $proc.Threads.Count
        $handles = $proc.HandleCount

        $gdi = [int][NovaWin32Counters]::GetGuiResources($proc.Handle, 0)
        $user = [int][NovaWin32Counters]::GetGuiResources($proc.Handle, 1)
        $io = New-Object NovaWin32Counters+IO_COUNTERS
        $ioOk = [NovaWin32Counters]::GetProcessIoCounters($proc.Handle, [ref]$io)
        $readBytes = if ($ioOk) { [long]$io.ReadTransferCount } else { 0L }
        $writeBytes = if ($ioOk) { [long]$io.WriteTransferCount } else { 0L }
        $gpu = Get-GpuSnapshot

        $row = [PSCustomObject]@{
            TimestampUtc   = $now.ToUniversalTime().ToString("O")
            CpuPct         = $cpuPct
            PrivateMiB     = $privMiB
            WorkingSetMiB  = $wsMiB
            CommittedMiB   = $committedMiB
            Threads        = $threads
            Handles        = $handles
            GdiObjects     = $gdi
            UserObjects    = $user
            DiskReadBytes  = $readBytes
            DiskWriteBytes = $writeBytes
            GpuUtilPct     = if ($gpu) { $gpu.GpuUtilPct } else { $null }
            GpuVramMiB     = if ($gpu) { $gpu.GpuVramMiB } else { $null }
            GpuPowerW      = if ($gpu) { $gpu.GpuPowerW } else { $null }
        }
        $rows += $row
        Write-Host ("[{0}] CPU={1,6:F3}% | Priv={2,6:F2} MiB | WS={3,6:F2} MiB | Thr={4} | Hdl={5} | GDI={6} | DiskW={7} B" -f $now.ToString("HH:mm:ss"), $cpuPct, $privMiB, $wsMiB, $threads, $handles, $gdi, $writeBytes)

        $prevCpu = $cpuNow
        $prevTime = $now
    }
}
finally {
    if (-not $proc.HasExited) {
        $proc.CloseMainWindow() | Out-Null
        Start-Sleep -Seconds 2
        if (-not $proc.HasExited) {
            $proc.Kill()
        }
    }
    if ($rows.Count -gt 0) {
        $dir = Split-Path -Parent $OutputCsv
        if (-not [string]::IsNullOrWhiteSpace($dir) -and -not (Test-Path $dir)) {
            New-Item -ItemType Directory -Path $dir -Force | Out-Null
        }
        $rows | Export-Csv -Path $OutputCsv -NoTypeInformation -Encoding UTF8
        Write-Host "Saved $($rows.Count) samples to $OutputCsv" -ForegroundColor Green
    }
}
