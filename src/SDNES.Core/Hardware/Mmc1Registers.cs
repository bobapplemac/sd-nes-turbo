namespace SDNES.Hardware;

// The MMC1B serial port lives on the cartridge. Console reset has no connection to it.
internal sealed class Mmc1Registers
{
    private byte shift;
    private int shiftedBits;
    private ulong? lastWrite;
    private byte control = 0x0C;
    private byte chrBank0;
    private byte chrBank1;
    private byte prgBank;

    public bool RamEnabled => (prgBank & 0x10) == 0;

    public void CloseWrite(ushort address, byte data, ulong edge)
    {
        bool consecutive = lastWrite is ulong previous && edge - previous == 24;
        lastWrite = edge;

        // D7 clears the port and forces fixed-$C000 mode even on a following
        // write cycle. The consecutive-cycle inhibit applies to D0 shifts.
        if ((data & 0x80) != 0)
        {
            shift = 0;
            shiftedBits = 0;
            control |= 0x0C;
            return;
        }
        if (consecutive)
            return;

        shift |= (byte)((data & 1) << shiftedBits);
        if (++shiftedBits != 5)
            return;

        // The fifth write's address selects the destination register.
        switch ((address >> 13) & 3)
        {
            case 0: control = shift; break;
            case 1: chrBank0 = shift; break;
            case 2: chrBank1 = shift; break;
            case 3: prgBank = shift; break;
        }
        shift = 0;
        shiftedBits = 0;
    }

    public int PrgAddress(ushort address, int size, bool fixedPrg)
    {
        if (fixedPrg)
            return address & 0x7FFF;
        int bank = prgBank & 0x0F;
        bool upper = (address & 0x4000) != 0;
        bank = ((control >> 2) & 3) switch
        {
            0 or 1 => (bank & ~1) | (upper ? 1 : 0),
            2 => upper ? bank : 0,
            _ => upper ? (size >> 14) - 1 : bank
        };
        return ((bank << 14) | (address & 0x3FFF)) & (size - 1);
    }

    public int ChrAddress(ushort address, int size)
    {
        bool upper = (address & 0x1000) != 0;
        int bank = (control & 0x10) == 0
            ? (chrBank0 & ~1) | (upper ? 1 : 0)
            : upper ? chrBank1 : chrBank0;
        return ((bank << 12) | (address & 0x0FFF)) & (size - 1);
    }

    public bool CiramA10(ushort address) => (control & 3) switch
    {
        0 => false,
        1 => true,
        2 => (address & 0x0400) != 0,
        _ => (address & 0x0800) != 0
    };
}
