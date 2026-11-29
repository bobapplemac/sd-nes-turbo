using SDNES.Observation;

namespace SDNES.Presentation;

public sealed class NtscWaveRecording : IDisposable
{
    public const int SampleRate = 48_000;
    private const ulong MaximumTransitionsPerChunk = 1_000_000;
    private readonly NesMachine machine;
    private readonly ObservationReader<AudioEvent> reader;
    private readonly PcmWaveFile wave;
    private NtscAudioResampler? resampler;
    private ulong recordedThroughEdge;

    // On success, the recorder owns and closes the output stream.
    public NtscWaveRecording(NesMachine machine, Stream destination, int observationCapacity = 65_536)
    {
        ArgumentNullException.ThrowIfNull(machine);
        ArgumentNullException.ThrowIfNull(destination);
        this.machine = machine;
        reader = machine.OpenAudioReader(observationCapacity);
        try
        {
            wave = new PcmWaveFile(destination, SampleRate);
        }
        catch
        {
            reader.Dispose();
            throw;
        }
    }

    public bool Finished { get; private set; }
    public string? IncompleteReason { get; private set; }
    public long SamplesWritten => wave.SamplesWritten;
    public long FileBytes => wave.FileBytes;
    public TimeSpan RecordedDuration => TimeSpan.FromSeconds((double)SamplesWritten / SampleRate);

    public void RecordAvailable()
    {
        if (Finished)
            return;

        MachineState? watermark = null;
        try { watermark = machine.GetState(); }
        catch (ObjectDisposedException) { /* Machine disposal seals the old reader at its final edge. */ }

        ObservationBatch<AudioEvent> batch = reader.ReadAvailable();
        if (batch.DroppedCount != 0)
        {
            FinalizeFile($"Audio observation overrun lost {batch.DroppedCount:N0} DAC records.");
            return;
        }
        if (batch.Closed && batch.FinalEdge is null)
        {
            FinalizeFile("The audio reader closed without a settled final edge.");
            return;
        }

        ReadOnlySpan<AudioEvent> changes = batch.AsSpan();
        int nextChange = 0;
        if (resampler is null)
        {
            // The first observation seeds all DAC levels at the admitted recording start edge.
            AudioEvent initial = changes[0];
            resampler = new NtscAudioResampler(initial, SampleRate);
            recordedThroughEdge = initial.Edge;
            nextChange = 1;
        }

        ulong endEdge = batch.FinalEdge ?? Math.Max(watermark!.Edge,
            changes.Length == 0 ? recordedThroughEdge : changes[^1].Edge);
        try
        {
            // Drain even an arbitrarily long held-level interval in bounded chunks.
            // This grid and the output filter persist across drains and pauses.
            while (recordedThroughEdge < endEdge)
            {
                ulong chunkEnd = recordedThroughEdge + Math.Min(endEdge - recordedThroughEdge, MaximumTransitionsPerChunk);
                int firstChange = nextChange;
                while (nextChange < changes.Length && changes[nextChange].Edge <= chunkEnd)
                    nextChange++;
                wave.WriteSamples(resampler.ResampleThrough(chunkEnd, changes[firstChange..nextChange]));
                recordedThroughEdge = chunkEnd;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            FinalizeFile($"Writing audio failed. {exception.Message}");
            return;
        }
        if (batch.Closed)
            FinalizeFile();
    }

    public void Stop()
    {
        if (Finished)
            return;
        try { machine.CloseAudioReader(reader); }
        catch (ObjectDisposedException) { /* Machine disposal has already sealed the reader. */ }
        RecordAvailable();
    }

    private void FinalizeFile(string? incompleteReason = null)
    {
        Finished = true;
        IncompleteReason = incompleteReason;
        reader.Dispose();
        try
        {
            using (wave)
                wave.FinalizeHeader(incomplete: IncompleteReason is not null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            IncompleteReason = $"{IncompleteReason} WAV finalization failed. {exception.Message}".TrimStart();
        }
    }

    public void Dispose() => Stop();
}
