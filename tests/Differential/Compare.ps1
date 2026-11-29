param(
    [Parameter(Mandatory)][string]$Reference,
    [Parameter(Mandatory)][string]$Candidate,
    [ValidateRange(1, 2147483646)][int]$Edges = 3200000,
    [ValidateSet(0, 2, 4, 6)][int[]]$Offsets = @(0, 2, 4, 6),
    [string[]]$Workloads = @('render', 'transfers')
)

$ErrorActionPreference = 'Stop'
$Reference = (Resolve-Path -LiteralPath $Reference).Path
$Candidate = (Resolve-Path -LiteralPath $Candidate).Path
if ($Reference -eq $Candidate) { throw 'Supply independently built probe binaries.' }

function Invoke-Probe([string]$Probe, [int]$End, [int]$DetailStart) {
    dotnet $Probe $offset $End $DetailStart $workload
    if ($LASTEXITCODE -notin 0, 2) {
        throw "Probe failed with exit code $LASTEXITCODE at offset $offset in $workload."
    }
}

foreach ($workload in $Workloads) {
    foreach ($offset in $Offsets) {
        $referenceDigests = @(Invoke-Probe $Reference $Edges -1)
        $candidateDigests = @(Invoke-Probe $Candidate $Edges -1)
        $lastMatchedEdge = -1
        $checkpointCount = [Math]::Max($referenceDigests.Count, $candidateDigests.Count)
        for ($i = 0; $i -lt $checkpointCount; $i++) {
            if ($referenceDigests[$i] -ceq $candidateDigests[$i]) {
                if ($referenceDigests[$i].EndsWith(' FAULT')) {
                    throw "$workload at alignment $offset ended in a fault in both probes."
                }
                $lastMatchedEdge = [int]($referenceDigests[$i].Split(' ')[0])
                continue
            }

            $nextEdges = @($referenceDigests[$i], $candidateDigests[$i]) |
                Where-Object { $_ } | ForEach-Object { [int]($_.Split(' ')[0]) }
            $end = ($nextEdges | Measure-Object -Maximum).Maximum
            $start = $lastMatchedEdge + 1
            $referenceEvents = @(Invoke-Probe $Reference $end $start)
            $candidateEvents = @(Invoke-Probe $Candidate $end $start)
            $eventCount = [Math]::Max($referenceEvents.Count, $candidateEvents.Count)
            for ($eventIndex = 0; $eventIndex -lt $eventCount; $eventIndex++) {
                if ($referenceEvents[$eventIndex] -cne $candidateEvents[$eventIndex]) {
                    $context = if ($lastMatchedEdge -lt 0) { 'in the first checkpoint interval' }
                        else { "after matching through edge $lastMatchedEdge" }
                    throw @"
$workload diverged at alignment $offset $context.
First differing observations:
  reference $($referenceEvents[$eventIndex])
  candidate $($candidateEvents[$eventIndex])
"@
                }
            }
            throw "$workload checkpoint $end differs at alignment $offset. No differing detail records were emitted."
        }
        if ($lastMatchedEdge -ne $Edges) {
            throw "$workload at alignment $offset ended early at edge $lastMatchedEdge in both probes."
        }
        "$workload alignment=$offset edges=$Edges checkpoints=$checkpointCount final=$($referenceDigests[-1].Split(' ')[1])"
    }
}
