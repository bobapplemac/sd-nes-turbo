using SDNES.Cartridges;

namespace SDNES.Hardware;

internal sealed class Mmc3Board
{
    private readonly Mmc3Cartridge cartridge;
    private readonly Mmc3Registers mmc3;
    private readonly byte[] prgRam;
    private readonly byte[] chrRam;
    private ushort? cpuWrite;
    private int? chrWrite;
    private bool previousM2;

    public Mmc3Board(Mmc3Cartridge cartridge)
    {
        this.cartridge = cartridge;
        mmc3 = new(cartridge.AlternateIrq, cartridge.InitialMirroring == NametableMirroring.Horizontal);
        prgRam = new byte[cartridge.PrgRamSize];
        chrRam = new byte[cartridge.ChrRamSize];
    }

    internal byte ReadPrgRamByte(int offset) => prgRam[offset];
    public bool IrqN => mmc3.IrqN;
    public ushort MapNametableAddress(ushort address) =>
        (ushort)((address & 0x3FF) | (mmc3.CiramA10(address) ? 0x400 : 0));
    public void SetPpuAddress(ushort upper) => mmc3.SetA12((upper & 0x1000) != 0);

    public byte? SettleCpuPins(ushort address, bool m2, bool read, DataBus8 previousData)
    {
        if (previousM2 && !m2)
            mmc3.M2Falling();
        previousM2 = m2;

        bool ram = address is >= 0x6000 and < 0x8000 && prgRam.Length != 0 && mmc3.RamEnabled;
        bool writing = m2 && !read && (address >= 0x8000 || (ram && mmc3.RamWritable));
        if (!writing && cpuWrite is ushort closing)
        {
            cpuWrite = null;
            if (previousData.KnownMask != byte.MaxValue)
                throw new UndefinedHardwareSampleException("MMC3 CPU write", closing, previousData.ReadFaultSample());
            if (closing >= 0x8000)
                mmc3.Write(closing, previousData.Value);
            else
                prgRam[closing & 0x1FFF] = previousData.Value;
        }
        if (writing)
            cpuWrite = address;

        if (!m2 || !read)
            return null;
        if (address >= 0x8000)
            return cartridge.ReadPrg(mmc3.PrgAddress(address, cartridge.PrgRom.Length));
        return ram ? prgRam[address & 0x1FFF] : null;
    }

    public byte? SettleChrPins(ushort address, bool selected, bool read, bool write, DataBus8 previousData)
    {
        int size = chrRam.Length == 0 ? cartridge.ChrRom.Length : chrRam.Length;
        int offset = mmc3.ChrAddress(address, size);
        if (selected && write && chrRam.Length != 0)
            chrWrite = offset;
        else if (chrWrite is int closing)
        {
            chrWrite = null;
            if (previousData.KnownMask != byte.MaxValue)
                throw new UndefinedSramWriteException(closing, previousData.ReadFaultSample());
            chrRam[closing] = previousData.Value;
        }

        if (!selected || !read)
            return null;
        return chrRam.Length == 0 ? cartridge.ReadChr(offset) : chrRam[offset];
    }

    public void CancelWriteWindows()
    {
        cpuWrite = null;
        chrWrite = null;
    }
}
