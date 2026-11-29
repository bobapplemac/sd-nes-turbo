using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SDL;
using SDNES.Presentation;

namespace SDNES.Desktop;

internal sealed unsafe class LiveAudioOutput : IDisposable
{
    private const int SampleRate = 48_000;
    private const int TargetSamples = SampleRate * 55 / 1_000;
    private const int MaximumSamples = SampleRate * 150 / 1_000;
    private readonly NesAudioOutputFilter filter = new();
    private readonly float[] buffer = new float[MaximumSamples];
    private GCHandle callbackOwner;
    private SDL_AudioStream* stream;
    private bool running;
    private long shortfalls;
    private long estimatedMissingSamples;

    public LiveAudioOutput()
    {
        Check(SDL3.SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_AUDIO));
        var format = new SDL_AudioSpec
        {
            format = BitConverter.IsLittleEndian ? SDL_AudioFormat.SDL_AUDIO_F32LE : SDL_AudioFormat.SDL_AUDIO_F32BE,
            channels = 1,
            freq = SampleRate
        };
        callbackOwner = GCHandle.Alloc(this);
        stream = SDL3.SDL_OpenAudioDeviceStream(SDL3.SDL_AUDIO_DEVICE_DEFAULT_PLAYBACK, &format,
            &CountShortfall, GCHandle.ToIntPtr(callbackOwner));
        if (stream == null)
        {
            string? error = SDL3.SDL_GetError();
            callbackOwner.Free();
            SDL3.SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_AUDIO);
            throw new InvalidOperationException(error);
        }
    }

    public int PeakQueuedSamples { get; private set; }
    public float Gain
    {
        get => SDL3.SDL_GetAudioStreamGain(stream);
        set => Check(SDL3.SDL_SetAudioStreamGain(stream, value));
    }
    public ulong StreamShortfalls => (ulong)Interlocked.Read(ref shortfalls);
    public ulong EstimatedMissingSamples => (ulong)Interlocked.Read(ref estimatedMissingSamples);

    public int EnqueueSamples(IReadOnlyList<float> samples, out bool overflow)
    {
        int queued = QueuedSamples();
        int count = Math.Min(samples.Count, MaximumSamples);
        overflow = samples.Count > MaximumSamples || queued + count > MaximumSamples;
        if (overflow)
        {
            Clear();
            queued = 0;
        }

        int first = samples.Count - count;
        for (int i = 0; i < count; i++)
            buffer[i] = filter.RemoveDcAndSetGain(samples[first + i]);

        // Keep the input queue near its target despite small host clock differences.
        // SDL adjusts the playback rate after deterministic PCM has been generated.
        float correction = Math.Clamp((queued + count - TargetSamples) / (float)SampleRate, -0.03f, 0.03f);
        Check(SDL3.SDL_SetAudioStreamFrequencyRatio(stream, 1 + correction));
        fixed (float* pcm = buffer)
            Check(SDL3.SDL_PutAudioStreamData(stream, (nint)pcm, count * sizeof(float)));
        PeakQueuedSamples = Math.Max(PeakQueuedSamples, QueuedSamples());

        if (!running && queued + count >= TargetSamples)
        {
            Check(SDL3.SDL_ResumeAudioStreamDevice(stream));
            running = true;
        }
        return count;
    }

    public void Clear()
    {
        if (running)
            Check(SDL3.SDL_PauseAudioStreamDevice(stream));
        running = false;
        Check(SDL3.SDL_ClearAudioStream(stream));
        filter.Clear();
    }

    public void Dispose()
    {
        if (stream == null)
            return;
        SDL3.SDL_DestroyAudioStream(stream);
        stream = null;
        callbackOwner.Free();
        SDL3.SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_AUDIO);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void CountShortfall(nint context, SDL_AudioStream* _, int additionalBytes, int totalBytes)
    {
        // SDL includes resampler padding and rounding in its request estimate.
        if (additionalBytes > 0 && totalBytes > 0
            && GCHandle.FromIntPtr(context).Target is LiveAudioOutput output)
        {
            Interlocked.Increment(ref output.shortfalls);
            Interlocked.Add(ref output.estimatedMissingSamples, Math.Min(additionalBytes, totalBytes) / sizeof(float));
        }
    }

    private int QueuedSamples()
    {
        int bytes = SDL3.SDL_GetAudioStreamQueued(stream);
        Check(bytes >= 0);
        return bytes / sizeof(float);
    }

    private static void Check(bool success)
    {
        if (!success)
            throw new InvalidOperationException(SDL3.SDL_GetError());
    }
}
