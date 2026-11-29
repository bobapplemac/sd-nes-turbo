using SDNES.Observation;

namespace SDNES.Presentation;

public sealed record AudioPlaybackBatch(
    IReadOnlyList<float> Samples, ulong DroppedCount, bool Discontinuity, bool Closed)
{
    public ulong SkippedBacklogSamples { get; init; }
}

public sealed class NtscAudioPlayback : IDisposable
{
    private const int DefaultMaximumSamplesPerDrain = 12_000;
    private readonly NesMachine machine;
    private readonly ObservationReader<AudioEvent> reader;
    private readonly int maximumSamplesPerDrain;
    private NtscAudioResampler? resampler;
    private ulong droppedRecords;

    public NtscAudioPlayback(NesMachine machine, int capacity)
        : this(machine, capacity, DefaultMaximumSamplesPerDrain)
    {
    }

    public NtscAudioPlayback(NesMachine machine, int capacity, int maximumSamplesPerDrain)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumSamplesPerDrain);
        this.machine = machine;
        this.maximumSamplesPerDrain = maximumSamplesPerDrain;
        reader = machine.OpenAudioReader(capacity);
    }

    public AudioPlaybackBatch ReadAvailable()
    {
        // Sample the settled edge before draining, so every change through that
        // edge is already in the audio queue or counted as dropped.
        MachineState? watermark;
        try
        {
            watermark = machine.GetState();
        }
        catch (ObjectDisposedException)
        {
            // Machine disposal closes its observation readers.
            watermark = null;
        }
        return Drain(watermark);
    }

    /// <summary>Drains using a settled state just obtained from this playback's machine.</summary>
    public AudioPlaybackBatch ReadAvailable(MachineState watermark)
    {
        ArgumentNullException.ThrowIfNull(watermark);
        return Drain(watermark);
    }

    private AudioPlaybackBatch Drain(MachineState? watermark)
    {
        ObservationBatch<AudioEvent> batch = reader.ReadAvailable();
        bool discontinuity = batch.DroppedCount != droppedRecords;
        droppedRecords = batch.DroppedCount;
        if (batch.Closed || watermark is null)
            return new AudioPlaybackBatch(Array.Empty<float>(), droppedRecords, discontinuity, true);

        if (discontinuity)
            resampler = null;

        ReadOnlySpan<AudioEvent> changes = batch.AsSpan();
        int firstChange = 0;
        if (resampler is null)
        {
            if (changes.Length == 0)
                return new AudioPlaybackBatch(Array.Empty<float>(), droppedRecords, discontinuity, false);

            // The first retained event contains all five DAC levels. Its edge
            // starts a new sample grid after lost changes.
            resampler = new NtscAudioResampler(changes[0]);
            firstChange = 1;
        }

        ulong endEdge = changes.Length == 0 ? watermark.Edge : Math.Max(watermark.Edge, changes[^1].Edge);
        ulong pendingSamples = resampler.CountPendingSamples(endEdge);
        if (pendingSamples > (ulong)maximumSamplesPerDrain)
        {
            // A held level can accumulate stale playback even without any dropped DAC events.
            AudioEvent currentLevels = changes.Length == 0 ? resampler.RetainedLevels : changes[^1];
            resampler = new NtscAudioResampler(currentLevels with { Edge = endEdge });
            return new AudioPlaybackBatch(resampler.ResampleThrough(endEdge, []), droppedRecords,
                Discontinuity: true, Closed: false) { SkippedBacklogSamples = pendingSamples };
        }

        IReadOnlyList<float> samples = resampler.ResampleThrough(endEdge, changes[firstChange..]);
        return new AudioPlaybackBatch(samples, droppedRecords, discontinuity, false);
    }

    public void Dispose() => reader.Dispose();
}
