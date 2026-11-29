using SDNES.Cartridges;

namespace SDNES.Hardware;

internal sealed class Mmc1Board
{
    private readonly Mmc1Cartridge cartridge;
    private readonly byte[] batteryRam;
    private readonly Mmc1Registers registers = new();
    private ushort? writeAddress;

    public Mmc1Board(Mmc1Cartridge cartridge)
    {
        this.cartridge = cartridge;
        batteryRam = new byte[cartridge.BatteryRamSize];
    }

    public byte? SettleCpuPins(ushort address, bool m2, bool read, ulong edge, DataBus8 previousData)
    {
        bool ramSelected = address is >= 0x6000 and < 0x8000 &&
            batteryRam.Length != 0 && registers.RamEnabled;
        bool writing = m2 && !read && (address >= 0x8000 || ramSelected);
        // Sample the prior resolved byte as the selected write window closes.
        if (!writing && writeAddress is ushort closing)
        {
            writeAddress = null;
            if (closing >= 0x8000)
            {
                if ((previousData.KnownMask & 0x81) != 0x81)
                    throw new UndefinedHardwareSampleException("MMC1 serial write", closing, previousData.ReadFaultSample());
                registers.CloseWrite(closing, previousData.Value, edge);
            }
            else
            {
                int offset = closing & 0x1FFF;
                if (previousData.KnownMask != byte.MaxValue)
                    throw new UndefinedSramWriteException(offset, previousData.ReadFaultSample());
                batteryRam[offset] = previousData.Value;
            }
        }
        if (writing)
            writeAddress = address;

        if (!m2 || !read)
            return null;
        if (address >= 0x8000)
            return cartridge.ReadPrg(registers.PrgAddress(address, cartridge.PrgRom.Length,
                fixedPrg: cartridge.Board == Mmc1BoardKind.Serom));
        return ramSelected ? batteryRam[address & 0x1FFF] : null;
    }

    public byte ReadPatternByte(ushort address) =>
        cartridge.ReadChr(registers.ChrAddress(address, cartridge.ChrRom.Length));

    public ushort MapNametableAddress(ushort address) =>
        (ushort)((address & 0x03FF) | (registers.CiramA10(address) ? 0x0400 : 0));

    public void CancelWriteWindow() => writeAddress = null;
}
