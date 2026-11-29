using System.Diagnostics;
using SDNES;
using SDNES.Performance;
using SDNES.Presentation;

internal readonly record struct DeliverySample(
    long Timestamp, MachinePerformanceSnapshot Machine, ulong Submitted, ulong Recorded,
    ulong VideoDrops, ulong Omitted, long Pcm, ulong DacDrops, ulong PcmSkipped,
    ulong AudioOverruns, ulong Shortfalls, ulong EstimatedMissing, int? Queued);

internal sealed class DeliveryWindow
{
    private readonly Trial trial = new();
    private readonly DeliverySample start;
    private DeliverySample previous;
    private double worstPacingDeficitMs;
    private double longestPollMs;
    private int? minimumQueue;
    private int? maximumQueue;
    private int queueSamples;

    public DeliveryWindow(DeliverySample start)
    {
        this.start = start;
        previous = start;
    }

    public bool Reported { get; private set; }

    public double ElapsedSeconds(DeliverySample sample) =>
        Stopwatch.GetElapsedTime(start.Timestamp, sample.Timestamp).TotalSeconds;

    public void Observe(DeliverySample sample)
    {
        double intervalMs = Stopwatch.GetElapsedTime(previous.Timestamp, sample.Timestamp).TotalMilliseconds;
        double simulatedMs = (sample.Machine.MasterTransitions - previous.Machine.MasterTransitions)
            / NtscTiming.NativeMasterTransitionsPerSecond * 1_000;
        longestPollMs = Math.Max(longestPollMs, intervalMs);
        worstPacingDeficitMs = Math.Max(worstPacingDeficitMs, intervalMs - simulatedMs);
        if (sample.Queued is int queued)
        {
            minimumQueue = Math.Min(minimumQueue ?? queued, queued);
            maximumQueue = Math.Max(maximumQueue ?? queued, queued);
            queueSamples++;
        }
        previous = sample;
    }

    public void Report(string name, DeliverySample end, string details)
    {
        Observe(end);
        ulong executed = end.Machine.MasterTransitions - start.Machine.MasterTransitions;
        string counters =
            $"frames={end.Machine.GeneratedFrames - start.Machine.GeneratedFrames};submitted={end.Submitted - start.Submitted};drawLists={end.Recorded - start.Recorded};videoDrops={end.VideoDrops - start.VideoDrops};omitted={end.Omitted - start.Omitted};" +
            $"cpuCycles={end.Machine.CpuCycles - start.Machine.CpuCycles};ppuDots={end.Machine.PpuDots - start.Machine.PpuDots};" +
            $"pcm={end.Pcm - start.Pcm};dacDrops={end.DacDrops - start.DacDrops};pcmSkipped={end.PcmSkipped - start.PcmSkipped};audioOverruns={end.AudioOverruns - start.AudioOverruns};" +
            $"audioStreamShortfalls={end.Shortfalls - start.Shortfalls};estimatedMissingAudioSamples={end.EstimatedMissing - start.EstimatedMissing};" +
            $"queueSamples={queueSamples};minimumQueuedPcm={minimumQueue};maximumQueuedPcm={maximumQueue}";
        string pacing = FormattableString.Invariant(
            $"windowStartEdge={start.Machine.MasterTransitions};windowWallSeconds={ElapsedSeconds(end):F5};longestPollMs={longestPollMs:F2};worstPollPacingDeficitMs={worstPacingDeficitMs:F2}");
        trial.Report(name, executed, $"{counters};{pacing};{details}", wallSeconds: ElapsedSeconds(end));
        Reported = true;
    }
}
