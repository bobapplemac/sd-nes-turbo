param(
    [ValidateSet('game','wav')][string]$Scenario = 'wav',
    [int]$Edges = 8400000,
    [double]$TargetEdgesPerSecond = 0
)

$ErrorActionPreference = 'Stop'
$app = 'artifacts/performance/jit-build/bin/Desktop/release/Desktop.dll'
$folder = 'artifacts/performance/raw'
New-Item -ItemType Directory -Path $folder -Force | Out-Null
$name = $Scenario
$benchmarkArguments = @($app,$Scenario,$Edges)
if ($TargetEdgesPerSecond -gt 0) {
    $name = "$Scenario-paced"
    $benchmarkArguments += $TargetEdgesPerSecond.ToString([Globalization.CultureInfo]::InvariantCulture)
}
$stdout = "$folder/$name-waits-trial.txt"
$stderr = "$folder/$name-waits-diagnostics.txt"
$process = Start-Process -FilePath (Get-Command dotnet).Source -ArgumentList $benchmarkArguments `
    -WindowStyle Hidden -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr

# Windows reports the OS scheduler state and wait reason at the instant of each poll.
$samples = [System.Collections.Generic.List[object]]::new()
while (!$process.HasExited) {
    $process.Refresh()
    $timestamp = [datetime]::UtcNow
    try {
        foreach ($thread in $process.Threads) {
            $state = $thread.ThreadState
            $reason = if ($state -eq 'Wait') {
                try { $thread.WaitReason } catch [System.InvalidOperationException] { 'Unavailable' }
            } else { '' }
            $samples.Add([pscustomobject]@{Utc=$timestamp; Thread=$thread.Id; State=$state; Reason=$reason})
            $thread.Dispose()
        }
    } catch [System.InvalidOperationException] { }
    Start-Sleep -Milliseconds 10
}
$header = 'scenario','pid','thread','edges','wall_s','edges_per_s','thread_cpu_s','process_cpu_s','allocated_bytes','gen0','gen1','gen2','start_utc','end_utc','output'
$trial = Get-Content -LiteralPath $stdout | ConvertFrom-Csv -Header $header
if (!$trial) { throw "The desktop child produced no trial. See $stderr." }
$start = [datetime]::Parse($trial.start_utc).ToUniversalTime()
$stop = [datetime]::Parse($trial.end_utc).ToUniversalTime()
$worker = $samples | Where-Object { $_.Thread -eq $trial.thread -and $_.Utc -ge $start -and $_.Utc -le $stop }
$worker | Export-Csv -NoTypeInformation "$folder/$name-waits.csv"
Get-Content -LiteralPath $stdout
$worker | Group-Object State,Reason | Sort-Object Count -Descending | Select-Object Count,Name
