namespace SDNES.Hardware;

internal sealed class Mmc3Registers(bool alternateIrq, bool horizontalMirroring)
{
    private readonly byte[] banks = new byte[8];
    private byte bankSelect;
    private byte ramProtect;
    private bool horizontal = horizontalMirroring;
    private byte latch;
    private byte counter;
    private bool reload;
    private bool irqEnabled;
    private bool a12;
    private int lowM2Edges;

    public bool IrqN { get; private set; } = true;
    public bool RamEnabled => (ramProtect & 0x80) != 0;
    public bool RamWritable => (ramProtect & 0xC0) == 0x80;

    public void Write(ushort address, byte value)
    {
        switch (address & 0xE001)
        {
            case 0x8000: bankSelect = value; break;
            case 0x8001: banks[bankSelect & 7] = value; break;
            case 0xA000: horizontal = (value & 1) != 0; break;
            case 0xA001: ramProtect = value; break;
            case 0xC000: latch = value; break;
            case 0xC001: counter = 0; reload = true; break;
            case 0xE000: irqEnabled = false; IrqN = true; break;
            case 0xE001: irqEnabled = true; break;
        }
    }

    public int PrgAddress(ushort address, int size)
    {
        int last = (size >> 13) - 1;
        int slot = (address >> 13) & 3;
        if ((bankSelect & 0x40) != 0 && (slot & 1) == 0)
            slot ^= 2;
        int bank = slot switch
        {
            0 => banks[6] & 0x3F,
            1 => banks[7] & 0x3F,
            2 => last - 1,
            _ => last
        };
        return ((bank << 13) | (address & 0x1FFF)) & (size - 1);
    }

    public int ChrAddress(ushort address, int size)
    {
        int slot = ((address >> 10) & 7) ^ ((bankSelect & 0x80) != 0 ? 4 : 0);
        int bank = slot < 4 ? (banks[slot >> 1] & 0xFE) | (slot & 1) : banks[slot - 2];
        return ((bank << 10) | (address & 0x03FF)) & (size - 1);
    }

    public bool CiramA10(ushort address) => ((address >> (horizontal ? 11 : 10)) & 1) != 0;

    public void M2Falling()
    {
        if (!a12 && lowM2Edges < 3)
            ++lowM2Edges;
    }

    public void SetA12(bool high)
    {
        if (high == a12)
            return;
        a12 = high;
        // A rise clocks the counter only after three falling M2 edges while A12 was low.
        if (!high)
            return;
        if (lowM2Edges == 3)
        {
            bool decremented = counter != 0 && !reload;
            bool explicitlyReloaded = reload;
            counter = decremented ? (byte)(counter - 1) : latch;
            reload = false;
            if (counter == 0 && irqEnabled && (!alternateIrq || decremented || explicitlyReloaded))
                IrqN = false;
        }
        lowM2Edges = 0;
    }
}
