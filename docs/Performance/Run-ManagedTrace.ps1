param(
    [ValidateSet('board','catalog','machine','runner','game','wav')][string]$Scenario = 'wav',
    [int]$Edges = 8400000,
    [string]$BuildPath = 'artifacts/performance/jit-build',
    [string]$OutputDirectory = 'artifacts/performance/raw',
    [switch]$ContentionOnly,
    [switch]$AllocationEvents
)

$ErrorActionPreference = 'Stop'
$folder = $OutputDirectory
New-Item -ItemType Directory -Path $folder -Force | Out-Null
$app = if ($Scenario -in 'game','wav') {
    "$BuildPath/bin/Desktop/release/Desktop.dll"
} else { "$BuildPath/bin/Headless/release/SDNES.Core.Tests.dll" }
$trace = 'artifacts/performance/tools/dotnet-trace.exe'
$kind = if ($ContentionOnly) { 'contention' } elseif ($AllocationEvents) { 'allocations' } else { 'managed' }
$providers = if ($ContentionOnly) { @('--providers','Microsoft-Windows-DotNETRuntime:0x4000:4') }
    elseif ($AllocationEvents) { @('--providers','Microsoft-Windows-DotNETRuntime:0x1:5') } else { @() }
& $trace collect --profile 'dotnet-common,dotnet-sampled-thread-time,gc-verbose' @providers --format Speedscope `
    --show-child-io -o "$folder/$Scenario-$kind.nettrace" -- dotnet $app $Scenario $Edges |
    Tee-Object -FilePath "$folder/$Scenario-$kind-trial.txt"
if ($LASTEXITCODE -ne 0) { throw "dotnet-trace exited with code $LASTEXITCODE." }
