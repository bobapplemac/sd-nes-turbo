using SDNES.Observation;

namespace SDNES.Presentation;

public static class NesAudioMixer
{
    // The published nonlinear mix combines the two physical DAC groups.
    public static double Mix(AudioEvent levels)
    {
        int pulseSum = levels.Pulse1 + levels.Pulse2;
        double pulseOutput = pulseSum == 0 ? 0 : 95.88 / (8128.0 / pulseSum + 100);
        double triangleNoiseDmc = levels.Triangle / 8227.0 + levels.Noise / 12241.0 + levels.Dmc / 22638.0;
        double otherOutput = triangleNoiseDmc == 0 ? 0 : 159.79 / (1 / triangleNoiseDmc + 100);
        return pulseOutput + otherOutput;
    }
}

public sealed class NtscAudioResampler
{
    private readonly ulong startEdge;
    private readonly Guid sessionId;
    private AudioEvent retainedLevels;
    private float retainedSample;
    private ulong emittedSampleCount;
    private ulong lastProcessedEdge;

    public NtscAudioResampler(AudioEvent initialLevels, int sampleRate = 48_000)
    {
        if (sampleRate is < 8_000 or > 192_000)
            throw new ArgumentOutOfRangeException(nameof(sampleRate));

        SampleRate = sampleRate;
        sessionId = initialLevels.SessionId;
        startEdge = initialLevels.Edge;
        lastProcessedEdge = startEdge;
        SetLevels(initialLevels);
    }

    public int SampleRate { get; }
    internal AudioEvent RetainedLevels => retainedLevels;

    private ulong SampleRateNumerator => (ulong)SampleRate * NtscTiming.MasterTransitionsDenominator;

    internal ulong CountPendingSamples(ulong endEdge)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(endEdge, lastProcessedEdge);
        UInt128 endSample = (UInt128)(endEdge - startEdge) * SampleRateNumerator / NtscTiming.MasterTransitionsNumerator;
        return (ulong)(endSample + 1 - emittedSampleCount);
    }

    // The caller supplies every channel change after the prior edge, through the inclusive end edge.
    public IReadOnlyList<float> ResampleThrough(ulong endEdge, ReadOnlySpan<AudioEvent> changes)
    {
        int newSampleCount = checked((int)CountPendingSamples(endEdge));
        ulong previousChangeEdge = lastProcessedEdge;
        foreach (AudioEvent change in changes)
        {
            if (change.SessionId != sessionId || change.Edge <= previousChangeEdge || change.Edge > endEdge)
                throw new ArgumentException("Audio changes must be ordered and belong to this session and interval.", nameof(changes));
            previousChangeEdge = change.Edge;
        }

        var samples = new float[newSampleCount];
        if (changes.IsEmpty)
            samples.AsSpan().Fill(retainedSample);
        else
            ResampleChanges(samples, changes);
        emittedSampleCount += (ulong)samples.Length;
        lastProcessedEdge = endEdge;
        return Array.AsReadOnly(samples);
    }

    private void ResampleChanges(Span<float> samples, ReadOnlySpan<AudioEvent> changes)
    {
        ulong sampleRateNumerator = SampleRateNumerator;
        int nextChange = 0;
        for (int sample = 0; sample < samples.Length; sample++)
        {
            ulong sampleEdge = startEdge +
                (ulong)((UInt128)(emittedSampleCount + (ulong)sample) * NtscTiming.MasterTransitionsNumerator / sampleRateNumerator);
            int firstChange = nextChange;
            while (nextChange < changes.Length && changes[nextChange].Edge <= sampleEdge)
                nextChange++;
            if (nextChange != firstChange)
                SetLevels(changes[nextChange - 1]);
            samples[sample] = retainedSample;
        }

        // A change after the last due sample becomes the initial DAC state for the next batch.
        if (nextChange < changes.Length)
            SetLevels(changes[^1]);
    }

    private void SetLevels(AudioEvent levels)
    {
        retainedLevels = levels;
        retainedSample = (float)NesAudioMixer.Mix(levels);
    }
}
