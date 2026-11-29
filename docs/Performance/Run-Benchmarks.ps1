param(
    [int]$Repeats = 3,
    [int]$Edges = 2400000,
    [string[]]$Scenarios = @('board','catalog','machine','video','av','runner','game','wav'),
    [string]$Output = 'artifacts/performance/raw/jit.csv',
    [string]$BuildPath = 'artifacts/performance/jit-build',
    [switch]$NativeAot
)

$ErrorActionPreference = 'Stop'
$headless = "$BuildPath/bin/Headless/release/SDNES.Core.Tests.dll"
$desktop = "$BuildPath/bin/Desktop/release/Desktop.dll"
$aot = 'artifacts/performance/aot/SDNES.Core.Tests.exe'
$header = 'scenario,pid,thread,edges,wall_s,edges_per_s,thread_cpu_s,process_cpu_s,allocated_bytes,gen0,gen1,gen2,start_utc,end_utc,output'
$folder = Split-Path $Output -Parent
if ($folder) { New-Item -ItemType Directory -Path $folder -Force | Out-Null }
$header | Set-Content -LiteralPath $Output
for ($repeat = 0; $repeat -lt $Repeats; $repeat++) {
    foreach ($scenario in $Scenarios) {
        if ($NativeAot) {
            & $aot $scenario $Edges | Tee-Object -FilePath $Output -Append
        } else {
            $app = if ($scenario -in 'game','wav') { $desktop } else { $headless }
            dotnet $app $scenario $Edges | Tee-Object -FilePath $Output -Append
        }
        if ($LASTEXITCODE -ne 0) { throw "Benchmark $scenario failed with exit code $LASTEXITCODE." }
    }
}
