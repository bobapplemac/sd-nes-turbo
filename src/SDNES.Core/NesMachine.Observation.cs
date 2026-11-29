using System.Collections.ObjectModel;
using SDNES.Cartridges;
using SDNES.Hardware;
using SDNES.Hardware.Apu;
using SDNES.Hardware.Cpu;
using SDNES.Hardware.Ppu;
using SDNES.Observation;

namespace SDNES;

public sealed partial class NesMachine
{
    private readonly SignalReading[] acquiredSignals = new SignalReading[SignalCatalog.Descriptions.Count];
    private readonly ulong?[] signalAcquiredAtEdge = new ulong?[SignalCatalog.Descriptions.Count];
    private readonly List<TraceCapture> traces = [];
    private readonly List<ObservationReader<VideoEvent>> videoReaders = [];
    private readonly List<ObservationReader<VideoFrame>> videoFrameReaders = [];
    private readonly List<ObservationReader<AudioEvent>> audioReaders = [];
    private ReferenceConfiguration? referenceConfiguration;
    private ulong frameNumber;
    private ulong elapsedPpuDots;
    private ulong generatedVideoFrames;
    private AudioLevels settledAudioLevels;
    private VideoPixel[]? videoFramePixels;
    private int nextFramePixel;
    private ulong videoFrameFirstEdge;

    public IReadOnlyList<SignalDescription> GetSignalDescriptions() => AdmitControl(() => SignalCatalog.Descriptions);

    public MachineSnapshot GetSnapshot(params string[] signalIds)
    {
        int[] selected = SelectSignals(signalIds, allIfEmpty: true);
        return AdmitControl(() =>
        {
            Dictionary<string, SignalReading> signals = new(StringComparer.Ordinal);
            List<string>? unavailable = null;
            if (powerState == MachinePowerState.Faulted)
            {
                foreach (int index in selected)
                {
                    string id = SignalCatalog.Descriptions[index].Id;
                    if (signalAcquiredAtEdge[index] == settledClock.Edge)
                        signals.Add(id, acquiredSignals[index]);
                    else
                        (unavailable ??= []).Add(id);
                }
            }
            else if (referenceConfiguration is not null)
            {
                SettledSignalReadings readings = CurrentSignalReadings(motherboard!);
                foreach (int index in selected)
                    signals.Add(SignalCatalog.Descriptions[index].Id, readings.Read(index));
            }
            return new MachineSnapshot(MaterializeMachineState(), referenceConfiguration,
                new ReadOnlyDictionary<string, SignalReading>(signals))
            {
                UnavailableSignalIds = unavailable is null ? [] : unavailable.AsReadOnly()
            };
        });
    }

    public FaultedHardwareSnapshot InspectFaultedHardware(params string[] signalIds)
    {
        int[] selected = SelectSignals(signalIds, allIfEmpty: true);
        return AdmitControl(() =>
        {
            Motherboard board = RequireFaultedBoard();
            var signals = new Dictionary<string, SignalReading>(StringComparer.Ordinal);
            foreach (int index in selected)
                signals.Add(SignalCatalog.Descriptions[index].Id, SignalCatalog.ReadSettledSignal(board, index));
            return new FaultedHardwareSnapshot(MaterializeMachineState(), referenceConfiguration!,
                new ReadOnlyDictionary<string, SignalReading>(signals));
        });
    }

    public PhysicalMemoryRead InspectPhysicalMemory(MemoryRegion region, int offset, int length) => AdmitControl(() =>
        ReadPhysicalMemory(RequireOperationalBoard(), region, offset, length, memoryFault: null));

    public PhysicalMemoryRead InspectFaultedPhysicalMemory(MemoryRegion region, int offset, int length) => AdmitControl(() =>
        ReadPhysicalMemory(RequireFaultedBoard(), region, offset, length, fault));

    private PhysicalMemoryRead ReadPhysicalMemory(Motherboard board, MemoryRegion region, int offset, int length,
        MachineFault? memoryFault)
    {
        (int Capacity, Func<int, byte> ReadByte) storage = region switch
        {
            MemoryRegion.Wram => (Mb8416A.Capacity, board.Wram.ReadPhysicalByte),
            MemoryRegion.Ciram => (Mb8416A.Capacity, board.Ciram.ReadPhysicalByte),
            MemoryRegion.PrgRom => (insertedCartridge!.PrgRom.Length, board.Cartridge!.ReadProgramByte),
            MemoryRegion.ChrRom => (NromCartridge.ChrRomSize, board.Cartridge!.ReadCharacterByte),
            MemoryRegion.PrimaryOam => (256, board.Ppu.ReadPhysicalOam),
            MemoryRegion.SecondaryOam => (32, board.Ppu.ReadPhysicalSecondaryOam),
            MemoryRegion.Palette => (32, board.Ppu.ReadPhysicalPalette),
            _ => throw new ArgumentOutOfRangeException(nameof(region))
        };

        if (offset < 0 || offset > storage.Capacity)
            throw new ArgumentOutOfRangeException(nameof(offset));
        if (length < 0 || length > storage.Capacity - offset)
            throw new ArgumentOutOfRangeException(nameof(length));

        var bytes = new byte[length];
        for (int index = 0; index < bytes.Length; index++)
            bytes[index] = storage.ReadByte(offset + index);
        return new PhysicalMemoryRead(sessionId, memoryFault?.AttemptedEdge ?? settledClock.Edge, region, offset,
            Array.AsReadOnly(bytes))
        {
            RegionCapacity = storage.Capacity,
            Fault = memoryFault
        };
    }

    public TraceCapture CreateTraceCapture(string[] signalIds, int capacity, TraceTrigger? trigger = null) =>
        AttachTrace(signalIds, capacity, trigger, previous: null);

    public TraceCapture ReplaceTraceCapture(TraceCapture previous, string[] signalIds, int capacity, TraceTrigger? trigger = null)
    {
        ArgumentNullException.ThrowIfNull(previous);
        return AttachTrace(signalIds, capacity, trigger, previous);
    }

    private TraceCapture AttachTrace(string[] signalIds, int capacity, TraceTrigger? trigger, TraceCapture? previous)
    {
        int[] selected = SelectSignals(signalIds, allIfEmpty: false);
        return AdmitControl(() =>
        {
            Motherboard board = RequireOperationalBoard();
            if (previous is not null && !previous.BelongsTo(this))
                throw new ArgumentException("The previous trace belongs to another machine.", nameof(previous));
            var trace = new TraceCapture(this, sessionId, settledClock.Edge, referenceConfiguration!,
                selected, capacity, trigger, CurrentSignalReadings(board));
            if (previous is not null && traces.Remove(previous))
                previous.CloseAtEdge(settledClock.Edge);
            traces.Add(trace);
            return trace;
        });
    }

    internal void DetachTrace(TraceCapture trace) => InAdmissionOrder(() =>
    {
        // Disposal and session closure may have already removed this capture.
        if (traces.Remove(trace))
            trace.CloseAtEdge(settledClock.Edge);
        return true;
    });

    public ObservationReader<VideoEvent> OpenVideoReader(int capacity) => AdmitControl(() =>
    {
        RequireOperationalBoard();
        var reader = new ObservationReader<VideoEvent>(capacity);
        videoReaders.RemoveAll(reader => reader.Closed);
        videoReaders.Add(reader);
        return reader;
    });

    public ObservationReader<AudioEvent> OpenAudioReader(int capacity) => AdmitControl(() =>
    {
        RequireOperationalBoard();
        var reader = new ObservationReader<AudioEvent>(capacity);
        reader.Publish(ReadAudioEvent());
        audioReaders.RemoveAll(reader => reader.Closed);
        audioReaders.Add(reader);
        return reader;
    });

    public ObservationReader<VideoFrame> OpenVideoFrameReader(int capacity) => AdmitControl(() =>
    {
        RequireOperationalBoard();
        var reader = new ObservationReader<VideoFrame>(capacity);
        videoFrameReaders.RemoveAll(reader => reader.Closed);
        videoFrameReaders.Add(reader);
        return reader;
    });

    // A recording needs the settled stop edge even when the DAC levels were held.
    public void CloseAudioReader(ObservationReader<AudioEvent> reader) => AdmitControl(() =>
    {
        ArgumentNullException.ThrowIfNull(reader);
        if (audioReaders.Remove(reader))
            reader.CloseAtEdge(settledClock.Edge);
    });

    private void BeginObservationSession(NromCartridge cartridge)
    {
        referenceConfiguration = new ReferenceConfiguration("NTSC NES-001", "NES-CPU-07",
            "RP2A03G", "RP2C02G-0", ppuStartupOffset, cartridge.Variant, cartridge.Mirroring);
        frameNumber = 0;
        elapsedPpuDots = 0;
        generatedVideoFrames = 0;
        settledAudioLevels = motherboard!.Cpu.Apu.ChannelLevels;
        Array.Clear(signalAcquiredAtEdge);
    }

    private void CloseObservationSession()
    {
        CloseObservationReaders();
        referenceConfiguration = null;
    }

    private void CloseObservationReaders()
    {
        foreach (TraceCapture trace in traces)
            trace.CloseAtEdge(settledClock.Edge);
        foreach (ObservationReader<VideoEvent> reader in videoReaders)
        {
            if (powerState == MachinePowerState.Faulted)
                reader.CloseAtEdge(settledClock.Edge);
            else
                reader.Dispose();
        }
        foreach (ObservationReader<AudioEvent> reader in audioReaders)
            reader.CloseAtEdge(settledClock.Edge);
        foreach (ObservationReader<VideoFrame> reader in videoFrameReaders)
            reader.CloseAtEdge(settledClock.Edge);
        traces.Clear();
        videoReaders.Clear();
        audioReaders.Clear();
        videoFrameReaders.Clear();
        videoFramePixels = null;
    }

    private void PublishSettledEdge(Motherboard board)
    {
        if (traces.Count != 0)
        {
            SettledSignalReadings readings = CurrentSignalReadings(board);
            foreach (TraceCapture trace in traces)
                trace.ObserveEdge(settledClock.Edge, readings);
        }

        if (board.Reset.ResetN.Value && board.Ppu.DotBoundary)
        {
            elapsedPpuDots++;
            if (board.Ppu.Scanline == 0 && board.Ppu.Dot == 0)
            {
                frameNumber++;
                if (videoReaders.Count != 0)
                    PublishVideo(new VideoEvent(sessionId, settledClock.Edge, frameNumber, VideoEventKind.FrameStart,
                        0, 0, 0, 0, 0, 0));
                videoFrameReaders.RemoveAll(reader => reader.Closed);
                videoFramePixels = videoFrameReaders.Count == 0 ? null : new VideoPixel[VideoFrame.Width * VideoFrame.Height];
                nextFramePixel = 0;
                videoFrameFirstEdge = settledClock.Edge;
            }
        }
        if (board.Ppu.PixelAtThisEdge is { } pixel)
        {
            if (pixel is { X: 255, Y: 239 })
                generatedVideoFrames++;
            if (videoReaders.Count != 0)
                PublishVideo(new VideoEvent(sessionId, settledClock.Edge, frameNumber, VideoEventKind.Pixel,
                    board.Ppu.Scanline, board.Ppu.Dot, pixel.X, pixel.Y, pixel.Color, pixel.Emphasis));
            if (videoFramePixels is not null)
                StoreFramePixel(pixel);
        }

        // Register writes, DMC fetches, channel clocks and reset change the DACs at CPU closure.
        if (!board.Cpu.CpuCycleBoundary)
            return;

        AudioLevels channelLevels = board.Cpu.Apu.ChannelLevels;
        if (settledAudioLevels != channelLevels)
        {
            settledAudioLevels = channelLevels;
            AudioEvent audio = ReadAudioEvent();
            audioReaders.RemoveAll(reader => reader.Closed);
            foreach (ObservationReader<AudioEvent> reader in audioReaders)
                reader.Publish(audio);
        }
    }

    private SettledSignalReadings CurrentSignalReadings(Motherboard board) =>
        new(board, settledClock.Edge, acquiredSignals, signalAcquiredAtEdge);

    private AudioEvent ReadAudioEvent() => new(sessionId, settledClock.Edge,
        settledAudioLevels.Pulse1, settledAudioLevels.Pulse2, settledAudioLevels.Triangle,
        settledAudioLevels.Noise, settledAudioLevels.Dmc);

    private void PublishVideo(VideoEvent video)
    {
        videoReaders.RemoveAll(reader => reader.Closed);
        foreach (ObservationReader<VideoEvent> reader in videoReaders)
            reader.Publish(video);
    }

    private void StoreFramePixel(DigitalPixel pixel)
    {
        VideoPixel[] pixels = videoFramePixels!;
        if (pixel.Y * VideoFrame.Width + pixel.X != nextFramePixel)
        {
            videoFramePixels = null;
            return;
        }

        pixels[nextFramePixel++] = new VideoPixel(pixel.Color, pixel.Emphasis);
        if (nextFramePixel == pixels.Length)
        {
            videoFramePixels = null;
            var frame = new VideoFrame(sessionId, frameNumber, videoFrameFirstEdge, settledClock.Edge, pixels);
            foreach (ObservationReader<VideoFrame> reader in videoFrameReaders)
                reader.Publish(frame);
        }
    }

    private Motherboard RequireOperationalBoard()
    {
        if (powerState is not (MachinePowerState.Paused or MachinePowerState.Running))
            throw new InvalidOperationException("This observation requires a powered, operational machine.");
        return motherboard!;
    }

    private Motherboard RequireFaultedBoard()
    {
        if (powerState != MachinePowerState.Faulted)
            throw new InvalidOperationException("Faulted live inspection requires a stopped faulted machine.");
        return motherboard!;
    }

    private static int[] SelectSignals(string[] signalIds, bool allIfEmpty)
    {
        ArgumentNullException.ThrowIfNull(signalIds);
        if (signalIds.Length == 0)
        {
            if (!allIfEmpty)
                throw new ArgumentException("Select at least one signal.", nameof(signalIds));
            return Enumerable.Range(0, SignalCatalog.Descriptions.Count).ToArray();
        }

        return signalIds.Select(SignalCatalog.IndexOf).Distinct().ToArray();
    }
}
