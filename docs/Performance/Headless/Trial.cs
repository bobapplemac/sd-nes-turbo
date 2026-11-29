using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace SDNES.Performance;

public sealed class Trial
{
    private readonly Process process = Process.GetCurrentProcess();
    private readonly long allocatedAtStart = GC.GetTotalAllocatedBytes(precise: true);
    private readonly int gen0AtStart = GC.CollectionCount(0);
    private readonly int gen1AtStart = GC.CollectionCount(1);
    private readonly int gen2AtStart = GC.CollectionCount(2);
    private readonly Dictionary<int, double> threadCpuAtStart;
    private readonly TimeSpan processCpuAtStart;
    private readonly Stopwatch timer;
    private readonly DateTime startUtc;

    public Trial()
    {
        threadCpuAtStart = ThreadCpuSeconds();
        processCpuAtStart = process.TotalProcessorTime;
        startUtc = DateTime.UtcNow;
        timer = Stopwatch.StartNew();
    }

    // Windows accounts user and kernel CPU time per OS thread across processor migrations.
    private Dictionary<int, double> ThreadCpuSeconds()
    {
        process.Refresh();
        var totals = new Dictionary<int, double>();
        foreach (ProcessThread thread in process.Threads)
        {
            using (thread)
            {
                try { totals[thread.Id] = thread.TotalProcessorTime.TotalSeconds; }
                catch (System.ComponentModel.Win32Exception) { /* A thread can terminate during enumeration. */ }
            }
        }
        return totals;
    }

    public void Report(string scenario, ulong edges, string output, int? knownSimulationThread = null, double? wallSeconds = null)
    {
        timer.Stop();
        DateTime endUtc = DateTime.UtcNow;
        long bytes = GC.GetTotalAllocatedBytes(precise: true) - allocatedAtStart;
        double processCpu = (process.TotalProcessorTime - processCpuAtStart).TotalSeconds;
        var threadCpu = ThreadCpuSeconds().Select(entry => (Id: entry.Key,
            CpuSeconds: entry.Value - threadCpuAtStart.GetValueOrDefault(entry.Key)))
            .OrderByDescending(entry => entry.CpuSeconds).ToArray();
        var worker = knownSimulationThread is int id ? threadCpu.Single(entry => entry.Id == id) : threadCpu[0];
        double elapsed = wallSeconds ?? timer.Elapsed.TotalSeconds;
        Console.WriteLine(FormattableString.Invariant(
            $"{scenario},{Environment.ProcessId},{worker.Id},{edges},{elapsed:F5},{edges / elapsed:F0},{worker.CpuSeconds:F5},{processCpu:F5},{bytes},{GC.CollectionCount(0) - gen0AtStart},{GC.CollectionCount(1) - gen1AtStart},{GC.CollectionCount(2) - gen2AtStart},{startUtc:O},{endUtc:O},{output}"));
        Console.Error.WriteLine(string.Join(" ", threadCpu.Take(5).Select(entry =>
            $"{entry.Id}:{entry.CpuSeconds.ToString("F3", CultureInfo.InvariantCulture)}s")));
        process.Dispose();
    }

    [DllImport("kernel32.dll")]
    public static extern int GetCurrentThreadId();
}
