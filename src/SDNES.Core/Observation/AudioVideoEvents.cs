namespace SDNES.Observation;

public enum VideoEventKind
{
    FrameStart,
    Pixel
}

public readonly record struct VideoEvent(
    Guid SessionId, ulong Edge, ulong Frame, VideoEventKind Kind,
    int Scanline, int Dot, byte X, byte Y, byte PaletteCode, byte Emphasis);

public readonly record struct AudioEvent(
    Guid SessionId, ulong Edge, byte Pulse1, byte Pulse2, byte Triangle, byte Noise, byte Dmc);

public readonly record struct VideoPixel(byte PaletteCode, byte Emphasis);

public sealed class VideoFrame
{
    public const int Width = 256;
    public const int Height = 240;

    private readonly VideoPixel[] pixels;

    internal VideoFrame(Guid sessionId, ulong number, ulong firstEdge, ulong lastEdge, VideoPixel[] pixels)
    {
        SessionId = sessionId;
        Number = number;
        FirstEdge = firstEdge;
        LastEdge = lastEdge;
        this.pixels = pixels;
    }

    public Guid SessionId { get; }
    public ulong Number { get; }
    public ulong FirstEdge { get; }
    public ulong LastEdge { get; }
    public ReadOnlySpan<VideoPixel> Pixels => pixels;
}
