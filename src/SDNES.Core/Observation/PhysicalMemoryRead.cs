namespace SDNES.Observation;

public enum MemoryRegion
{
    Wram,
    Ciram,
    PrgRom,
    ChrRom,
    PrimaryOam,
    SecondaryOam,
    Palette
}

public sealed record PhysicalMemoryRead(
    Guid SessionId, ulong Edge, MemoryRegion Region, int Offset, IReadOnlyList<byte> Bytes);
