param(
    [int]$Minutes = 10,
    [int]$SampleSeconds = 30,
    [string]$Executable = "src\NOVA.Studio\bin\x64\Release\net10.0-windows7.0\NOVA.Studio.dll",
    [string]$OutputCsv = "endurance-report.csv"
)

$ErrorActionPreference = "Stop"
$exeFull = Resolve-Path $Executable
Write-Host "=== NOVA Studio Endurance Soak Runner ===" -ForegroundColor Cyan
Write-Host "Target: $exeFull"
Write-Host "Duration: $Minutes min (sample every $SampleSeconds s)"
Write-Host "CSV Log: $OutputCsv"

$proc = Start-Process -FilePath "dotnet" -ArgumentList "`"$exeFull`" --startup" -PassThru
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
        $cpuPct = [Math]::Round((($cpuNow - $prevCpu) / ($elapsed * $cores)) * 100.0, 3)
        $privMiB = [Math]::Round($proc.PrivateMemorySize64 / 1MB, 2)
        $wsMiB = [Math]::Round($proc.WorkingSet64 / 1MB, 2)
        $threads = $proc.Threads.Count
        $handles = $proc.HandleCount

        $row = [PSCustomObject]@{
            TimestampUtc = $now.ToUniversalTime().ToString("O")
            CpuPct       = $cpuPct
            PrivateMiB   = $privMiB
            WorkingSetMiB = $wsMiB
            Threads      = $threads
            Handles      = $handles
        }
        $rows += $row
        Write-Host ("[{0}] CPU={1,6:F3}% | Priv={2,6:F2} MiB | WS={3,6:F2} MiB | Threads={4} | Handles={5}" -f $now.ToString("HH:mm:ss"), $cpuPct, $privMiB, $wsMiB, $threads, $handles)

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
        $rows | Export-Csv -Path $OutputCsv -NoTypeInformation -Encoding UTF8
        Write-Host "Saved $($rows.Count) samples to $OutputCsv" -ForegroundColor Green
    }
}
