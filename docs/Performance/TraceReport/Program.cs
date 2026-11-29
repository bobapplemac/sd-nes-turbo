using Microsoft.Diagnostics.Tracing;

if (args is ["--jit-timeline", var tracePath, var readyUtc])
{
    JitTimeline.Report(tracePath, DateTime.Parse(readyUtc).ToUniversalTime());
    return;
}

if (args.Length is < 1 or > 4)
    throw new ArgumentException("Supply a .nettrace file, optionally the start UTC, end UTC and simulation OS thread ID.");

DateTime start = args.Length > 1 ? DateTime.Parse(args[1]).ToUniversalTime() : DateTime.MinValue;
DateTime end = args.Length > 2 ? DateTime.Parse(args[2]).ToUniversalTime() : DateTime.MaxValue;
int? worker = args.Length > 3 ? int.Parse(args[3]) : null;
bool InsideTrial(TraceEvent e) => e.TimeStamp.ToUniversalTime() >= start && e.TimeStamp.ToUniversalTime() <= end;

using var source = new EventPipeEventSource(args[0]);
var allocations = new Dictionary<string, (long Bytes, int Ticks)>();
var collections = new int[3];
var collectionReasons = new Dictionary<(int Depth, string Reason), int>();
double? suspension = null;
double gcPauseMs = 0;
int processContentions = 0;
double processContentionMs = 0;
int workerContentions = 0;
double workerContentionMs = 0;
source.Clr.GCAllocationTick += e =>
{
    if (!InsideTrial(e))
        return;
    string type = e.TypeName ?? "(unknown)";
    var prior = allocations.GetValueOrDefault(type);
    allocations[type] = (prior.Bytes + e.AllocationAmount64, prior.Ticks + 1);
};
source.Clr.GCStart += e =>
{
    if (InsideTrial(e) && e.Depth is >= 0 and <= 2)
    {
        collections[e.Depth]++;
        var key = (e.Depth, e.Reason.ToString());
        collectionReasons[key] = collectionReasons.GetValueOrDefault(key) + 1;
    }
};
source.Clr.GCSuspendEEStart += e =>
{
    // Runtime reasons 1 and 6 are GC and preparation for GC.
    suspension = InsideTrial(e) && (int)e.Reason is 1 or 6 ? e.TimeStampRelativeMSec : null;
};
source.Clr.GCRestartEEStop += e =>
{
    if (InsideTrial(e) && suspension is double started)
        gcPauseMs += e.TimeStampRelativeMSec - started;
    suspension = null;
};
source.Clr.ContentionStop += e =>
{
    if (!InsideTrial(e))
        return;
    processContentions++;
    processContentionMs += e.DurationNs / 1e6;
    if (e.ThreadID == worker)
    {
        workerContentions++;
        workerContentionMs += e.DurationNs / 1e6;
    }
};
source.Process();
Console.WriteLine($"GC collections by depth: {string.Join(", ", collections)}. Complete GC suspension intervals: {gcPauseMs:F3} ms.");
foreach (var (key, count) in collectionReasons.OrderBy(entry => entry.Key.Depth).ThenByDescending(entry => entry.Value))
    Console.WriteLine($"GC reason, generation {key.Depth}: {key.Reason} ({count})");
Console.WriteLine($"Managed monitor contention: process {processContentions} / {processContentionMs:F3} ms, worker {workerContentions} / {workerContentionMs:F3} ms.");
Console.WriteLine("Sampled allocation tick weight (bytes) and tick count by type:");
foreach (var allocation in allocations.OrderByDescending(entry => entry.Value.Bytes).Take(12))
    Console.WriteLine($"{allocation.Value.Bytes,12} {allocation.Value.Ticks,6} {allocation.Key}");
