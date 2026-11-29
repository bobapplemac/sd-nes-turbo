param(
    [int]$Repeats = 3,
    [int]$Edges = 2400000,
    [string[]]$Scenarios = @('board','catalog','machine','video','av','runner','game','wav'),
    [string]$Output = 'artifacts/performance/raw/jit.csv',
    [string]$BuildPath = 'artifacts/performance/jit-build',
    [string]$ReferenceBuildPath,
    [switch]$NativeAot
)

$ErrorActionPreference = 'Stop'
if ($NativeAot -and $ReferenceBuildPath) {
    throw 'Paired measurements require two Release JIT builds.'
}

$header = 'scenario,pid,thread,edges,wall_s,edges_per_s,thread_cpu_s,process_cpu_s,allocated_bytes,gen0,gen1,gen2,start_utc,end_utc,output'
$folder = Split-Path $Output -Parent
if ($folder) { New-Item -ItemType Directory -Path $folder -Force | Out-Null }
$header | Set-Content -LiteralPath $Output
if ($ReferenceBuildPath) {
    $referenceOutput = Join-Path (Split-Path -Parent (Convert-Path $Output)) ("reference-" + (Split-Path -Leaf $Output))
    $header | Set-Content -LiteralPath $referenceOutput
}

function Invoke-Benchmark([string]$Scenario, [string]$Build, [string]$Destination) {
    if ($NativeAot) {
        & 'artifacts/performance/aot/SDNES.Core.Tests.exe' $Scenario $Edges | Tee-Object -FilePath $Destination -Append
    } else {
        $binary = if ($Scenario -in 'game','wav') { 'Desktop/release/Desktop.dll' }
            else { 'Headless/release/SDNES.Core.Tests.dll' }
        dotnet "$Build/bin/$binary" $Scenario $Edges | Tee-Object -FilePath $Destination -Append
    }
    if ($LASTEXITCODE -ne 0) { throw "Benchmark $Scenario failed with exit code $LASTEXITCODE." }
}

for ($repeat = 0; $repeat -lt $Repeats; $repeat++) {
    foreach ($scenario in $Scenarios) {
        if ($ReferenceBuildPath -and $repeat % 2 -eq 0) {
            Invoke-Benchmark $scenario $ReferenceBuildPath $referenceOutput
        }
        Invoke-Benchmark $scenario $BuildPath $Output
        if ($ReferenceBuildPath -and $repeat % 2 -ne 0) {
            Invoke-Benchmark $scenario $ReferenceBuildPath $referenceOutput
        }
    }
}
