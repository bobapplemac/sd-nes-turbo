namespace SDNES.Cartridges;

public sealed class NromCartridge : CartridgeImage
{
    internal const int Nrom128PrgSize = 16 * 1024;
    internal const int Nrom256PrgSize = 32 * 1024;
    internal const int ChrRomSize = 8 * 1024;

    private NromCartridge(
        NromVariant variant, NametableMirroring mirroring, ReadOnlySpan<byte> prgRom, ReadOnlySpan<byte> chrRom)
        : base(prgRom, chrRom)
    {
        Variant = variant;
        Mirroring = mirroring;
    }

    public NromVariant Variant { get; }
    public NametableMirroring Mirroring { get; }
    public override string BoardName => Variant.ToString();

    public static NromCartridge Create(
        NromVariant variant, NametableMirroring mirroring, ReadOnlySpan<byte> prgRom, ReadOnlySpan<byte> chrRom)
    {
        int requiredPrgSize = variant switch
        {
            NromVariant.Nrom128 => Nrom128PrgSize,
            NromVariant.Nrom256 => Nrom256PrgSize,
            _ => throw new ArgumentOutOfRangeException(nameof(variant))
        };
        if (mirroring is not (NametableMirroring.Horizontal or NametableMirroring.Vertical))
            throw new ArgumentOutOfRangeException(nameof(mirroring));
        if (prgRom.Length != requiredPrgSize)
            throw new ArgumentException($"{variant} requires {requiredPrgSize} PRG-ROM bytes.", nameof(prgRom));
        if (chrRom.Length != ChrRomSize)
            throw new ArgumentException($"NROM requires {ChrRomSize} CHR-ROM bytes.", nameof(chrRom));

        return new NromCartridge(variant, mirroring, prgRom, chrRom);
    }
}
