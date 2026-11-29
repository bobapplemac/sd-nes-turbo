namespace SDNES.Cartridges;

public abstract class CartridgeImage
{
    private readonly byte[] prgRom;
    private readonly byte[] chrRom;

    internal CartridgeImage(ReadOnlySpan<byte> prgRom, ReadOnlySpan<byte> chrRom)
    {
        this.prgRom = prgRom.ToArray();
        this.chrRom = chrRom.ToArray();
    }

    internal ReadOnlySpan<byte> PrgRom => prgRom;
    internal ReadOnlySpan<byte> ChrRom => chrRom;
    public abstract string BoardName { get; }
    internal byte ReadPrg(int address) => prgRom[address];
    internal byte ReadChr(int address) => chrRom[address];
}
