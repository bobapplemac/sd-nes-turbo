param(
    [Parameter(Mandatory)][string]$Cli,
    [Parameter(Mandatory)][string]$Rom
)

$ErrorActionPreference = 'Stop'
$Cli = (Resolve-Path -LiteralPath $Cli).Path
$Rom = (Resolve-Path -LiteralPath $Rom).Path
if ((Get-FileHash -LiteralPath $Rom).Hash -ne '76081AEAFA8E0DF857EB7CACE90A826CB562282AABED3B42123D5B8BD9A9D622') {
    throw 'The ROM does not match the pinned AccuracyCoin fixture.'
}

$report = @"
load $Rom
power-on
buttons 1 0x08 28589441
buttons 1 0 30059441
step 30059440
step 1500000000
step 1470000000
inspect Wram 0x35 11
inspect Wram 0x400 256
"@ | dotnet $Cli --ppu-startup-offset 0 -

if ($LASTEXITCODE -ne 0) { throw "AccuracyCoin CLI exited with code $LASTEXITCODE." }

$summary = $report -cmatch '^edge=3000059440 region=Wram offset=0x35 bytes=[0-9A-F]{22}$'
$page = $report -cmatch '^edge=3000059440 region=Wram offset=0x400 bytes=[0-9A-F]{512}$'
if ($summary.Count -ne 1 -or $page.Count -ne 1) { throw 'The CLI did not report both result regions.' }
$tally = [Convert]::FromHexString($summary[0].Split('=')[-1])
$pageBytes = [Convert]::FromHexString($page[0].Split('=')[-1])
$hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($pageBytes))
if ($tally[0] -ne 0 -or $tally[2] -ne 147 -or $tally[3] -ne 147 -or $tally[10] -ne 0) {
    throw "Expected a finished 147/147 with zero skips. Tally bytes $([Convert]::ToHexString($tally))."
}
if ($hash -ne '124274EFA1417246FE56520954158B0E833417009E37B6793E43EBE2890F0846') {
    throw "The result page differs from the qualified reference. SHA-256 $hash."
}
"AccuracyCoin 147/147, zero skips, result-page SHA-256 $hash"
