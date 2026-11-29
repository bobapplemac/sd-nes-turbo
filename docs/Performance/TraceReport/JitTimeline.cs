using Microsoft.Diagnostics.Tracing;

internal static class JitTimeline
{
    public static void Report(string path, DateTime readyUtc)
    {
        using var source = new EventPipeEventSource(path);
        source.Clr.TieredCompilationPause += e => Record(e, "call-counting-delayed");
        source.Clr.TieredCompilationResume += e => Record(e, "call-counting-resumed");
        source.Clr.MethodLoadVerbose += e =>
        {
            if (e.MethodNamespace.StartsWith("SDNES.", StringComparison.Ordinal)
                && e.MethodName is "RunMachine" or "Advance" or "StepClockEdge" or "AdvanceClockBy" or "SettlePpuMemoryPins")
            {
                Record(e, $"{e.MethodNamespace}.{e.MethodName}", e.OptimizationTier.ToString());
            }
        };
        Console.WriteLine("msFromReady,thread,event,tier");
        source.Process();

        void Record(TraceEvent trace, string detail, string? tier = null)
        {
            double milliseconds = (trace.TimeStamp.ToUniversalTime() - readyUtc).TotalMilliseconds;
            Console.WriteLine(FormattableString.Invariant($"{milliseconds:F3},{trace.ThreadID},{detail},{tier}"));
        }
    }
}
