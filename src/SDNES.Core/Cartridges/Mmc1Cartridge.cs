namespace SDNES.Cartridges;

internal enum Mmc1BoardKind
{
    Serom,
    Slrom,
    Skrom
}

internal sealed class Mmc1Cartridge(
    Mmc1BoardKind board, ReadOnlySpan<byte> prgRom, ReadOnlySpan<byte> chrRom)
    : CartridgeImage(prgRom, chrRom)
{
    public Mmc1BoardKind Board { get; } = board;
    public override string BoardName => $"NES-{Board.ToString().ToUpperInvariant()} (MMC1)";
    public int BatteryRamSize => Board == Mmc1BoardKind.Skrom ? 8192 : 0;
}
