using SDNES.Cartridges;
using SDNES.Hardware;
using SDNES.Hardware.Apu;
using SDNES.Hardware.Ppu;
using SDNES.Observation;

namespace SDNES;

public sealed partial class NesMachine
{
    private readonly List<ObservationReader<VideoEvent>> videoReaders = [];
    private readonly List<ObservationReader<VideoFrame>> videoFrameReaders = [];
    private readonly List<ObservationReader<AudioEvent>> audioReaders = [];
    private ulong frameNumber;
    private ulong elapsedPpuDots;
    private ulong generatedVideoFrames;
    private AudioLevels settledAudioLevels;
    private VideoPixel[]? videoFramePixels;
    private int nextFramePixel;
    private ulong videoFrameFirstEdge;

    public PhysicalMemoryRead InspectPhysicalMemory(MemoryRegion region, int offset, int length) => AdmitControl(() =>
        ReadPhysicalMemory(RequireOperationalBoard(), region, offset, length));

    private PhysicalMemoryRead ReadPhysicalMemory(Motherboard board, MemoryRegion region, int offset, int length)
    {
        (int Capacity, Func<int, byte> ReadByte) storage = region switch
        {
            MemoryRegion.Wram => (Ram.Capacity, board.Wram.ReadPhysicalByte),
            MemoryRegion.Ciram => (Ram.Capacity, board.Ciram.ReadPhysicalByte),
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
        return new PhysicalMemoryRead(sessionId, settledClock.Edge, region, offset, Array.AsReadOnly(bytes));
    }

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
        Motherboard board = RequireOperationalBoard();
        var reader = new ObservationReader<AudioEvent>(capacity);
        settledAudioLevels = board.Cpu.Apu.ChannelLevels;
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

    private void BeginObservationSession()
    {
        frameNumber = 0;
        elapsedPpuDots = 0;
        generatedVideoFrames = 0;
    }

    private void CloseObservationReaders()
    {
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
        videoReaders.Clear();
        audioReaders.Clear();
        videoFrameReaders.Clear();
        videoFramePixels = null;
    }

    private void PublishSettledEdge(Motherboard board)
    {
        if (board.Ppu.DotBoundary && board.Reset.Released)
        {
            elapsedPpuDots++;
            if (board.Ppu.Scanline == 0 && board.Ppu.Dot == 0)
            {
                frameNumber++;
                if (videoReaders.Count != 0)
                    PublishToReaders(videoReaders, new VideoEvent(sessionId, settledClock.Edge, frameNumber, VideoEventKind.FrameStart,
                        0, 0, 0, 0, 0, 0));
                videoFrameReaders.RemoveAll(reader => reader.Closed);
                videoFramePixels = videoFrameReaders.Count == 0 ? null : new VideoPixel[VideoFrame.Width * VideoFrame.Height];
                nextFramePixel = 0;
                videoFrameFirstEdge = settledClock.Edge;
            }
            if (board.Ppu.PixelAtThisEdge is { } pixel)
            {
                if (pixel is { X: 255, Y: 239 })
                    generatedVideoFrames++;
                if (videoReaders.Count != 0)
                    PublishToReaders(videoReaders, new VideoEvent(sessionId, settledClock.Edge, frameNumber, VideoEventKind.Pixel,
                        board.Ppu.Scanline, board.Ppu.Dot, pixel.X, pixel.Y, pixel.Color, pixel.Emphasis));
                if (videoFramePixels is not null)
                    StoreFramePixel(pixel);
            }
        }

        // Register writes, DMC fetches, channel clocks and reset change the DACs at CPU closure.
        if (!board.Cpu.CpuCycleBoundary || audioReaders.Count == 0)
            return;

        AudioLevels channelLevels = board.Cpu.Apu.ChannelLevels;
        if (settledAudioLevels != channelLevels)
        {
            settledAudioLevels = channelLevels;
            PublishToReaders(audioReaders, ReadAudioEvent());
        }
    }

    private AudioEvent ReadAudioEvent() => new(sessionId, settledClock.Edge,
        settledAudioLevels.Pulse1, settledAudioLevels.Pulse2, settledAudioLevels.Triangle,
        settledAudioLevels.Noise, settledAudioLevels.Dmc);

    private static void PublishToReaders<T>(List<ObservationReader<T>> readers, T record)
    {
        // Publication checks closure under the queue lock. Use that result
        // to retire readers without locking each active reader twice.
        for (int index = 0; index < readers.Count;)
        {
            if (readers[index].Publish(record))
                index++;
            else
                readers.RemoveAt(index);
        }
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
            PublishToReaders(videoFrameReaders, frame);
        }
    }

    private Motherboard RequireOperationalBoard()
    {
        if (powerState is not (MachinePowerState.Paused or MachinePowerState.Running))
            throw new InvalidOperationException("This observation requires a powered, operational machine.");
        return motherboard!;
    }

}
