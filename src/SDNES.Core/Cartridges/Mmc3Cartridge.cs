namespace SDNES.Cartridges;

internal enum Mmc3BoardKind
{
    Tlrom,
    Tsrom,
    Tkrom,
    Tgrom
}

internal sealed class Mmc3Cartridge(
    Mmc3BoardKind board, bool alternateIrq, NametableMirroring mirroring,
    ReadOnlySpan<byte> prgRom, ReadOnlySpan<byte> chrRom)
    : CartridgeImage(prgRom, chrRom)
{
    public Mmc3BoardKind Board { get; } = board;
    public bool AlternateIrq { get; } = alternateIrq;
    public NametableMirroring InitialMirroring { get; } = mirroring;
    public override string BoardName => $"NES-{Board.ToString().ToUpperInvariant()} (MMC3)";
    public int PrgRamSize => Board is Mmc3BoardKind.Tsrom or Mmc3BoardKind.Tkrom ? 8192 : 0;
    public int ChrRamSize => Board == Mmc3BoardKind.Tgrom ? 8192 : 0;
}
