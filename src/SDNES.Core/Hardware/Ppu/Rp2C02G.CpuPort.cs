namespace SDNES.Hardware.Ppu;

internal sealed partial class Rp2C02G
{
    private const byte NmiEnableMask = 0x80;
    private const byte VblankFlagMask = 0x80;
    private const byte SpriteStatusMask = 0x60;
    private const ushort TemporaryNametableMask = 0x0C00;
    private const int NametableShift = 10;
    private const ushort PpuAddressMask = 0x3FFF;
    private const ulong IoDecayMasterTransitions = 2_858_944;

    private readonly byte[] primaryOam = new byte[256];
    private readonly byte[] paletteRam = new byte[32];
    private readonly ulong[] ioBitRefresh = new ulong[8];
    private ulong currentMasterTransition;
    private byte cpuIoLatch;
    private byte cpuReadData;
    private bool cpuAccessSelected;
    private bool cpuAccessRead;
    private bool controlWriteLatched;
    private byte selectedRegister;
    private byte vramReadBuffer;
    private ushort v;
    private ushort t;
    private byte fineX;
    private bool secondScrollWrite;
    private int addressCopyDelayDots;
    private ushort addressCopyValue;
    private bool incrementVramAddressPending;
    private int vramReadHoldoffDots;
    private bool startRenderingReadOnClose;

    public byte Control { get; private set; }
    public byte Mask { get; private set; }
    public bool NmiEnabled => (Control & NmiEnableMask) != 0;
    public byte OamAddress { get; private set; }
    public ushort CurrentVramAddress => v;
    public ushort TemporaryVramAddress => t;
    public byte FineX => fineX;
    public bool SecondScrollWrite => secondScrollWrite;
    public byte VramReadBuffer => vramReadBuffer;
    public byte CpuIoLatchValue => ReadCpuIoLatch();

    public void AdvanceCpuPortTime(ulong masterTransition) => currentMasterTransition = masterTransition;

    public (byte? ReadData, bool RestartedRenderingRead) SettleCpuPort(
        bool selected, ushort address, bool read, ulong masterTransition, DataBus8 previousCpuData)
    {
        AdvanceCpuPortTime(masterTransition);
        bool resetReleased = reset.Released;
        selected &= resetReleased;
        bool restartedRenderingRead = false;
        if (cpuAccessSelected && !selected && cpuAccessRead && startRenderingReadOnClose)
        {
            startRenderingReadOnClose = false;
            if (resetReleased)
            {
                renderingReadStrobeDotsRemaining = 5 + (dotAdvancePending ? 1 : 0);
                restartedRenderingRead = true;
            }
        }

        if (cpuAccessSelected && !selected && !cpuAccessRead && resetReleased)
        {
            // The closing access consumes the previous settled data.
            if (previousCpuData.KnownMask != byte.MaxValue)
                throw new UndefinedHardwareSampleException("PPU CPU-port write", 0x2000 | selectedRegister, previousCpuData.ReadFaultSample());
            if (selectedRegister != 0)
                LatchCpuRegisterWrite(selectedRegister, previousCpuData.Value);
        }

        if (!cpuAccessSelected && selected)
        {
            selectedRegister = (byte)(address & 7);
            controlWriteLatched = false;
            cpuAccessRead = read;
            if (cpuAccessRead)
                cpuReadData = SampleCpuRegister(selectedRegister);
        }

        cpuAccessSelected = selected;
        return (selected && cpuAccessRead ? cpuReadData : null, restartedRenderingRead);
    }

    public void LatchSelectedControlWrite(DataBus8 settledCpuData)
    {
        if (reset.Released && cpuAccessSelected && !cpuAccessRead && selectedRegister == 0
            && !controlWriteLatched && settledCpuData.DrivenMask == byte.MaxValue && settledCpuData.KnownMask == byte.MaxValue)
        {
            controlWriteLatched = true;
            LatchCpuRegisterWrite(0, settledCpuData.Value);
        }
    }

    private byte? RefreshLiveSpriteStatusBits()
    {
        if (!cpuAccessSelected || !cpuAccessRead || selectedRegister != 2)
            return null;

        // Only the sprite status bits track the raster while the access stays selected.
        byte liveStatusData = (byte)((cpuReadData & ~SpriteStatusMask) | ReadSpriteStatusBits());
        if (liveStatusData == cpuReadData)
            return null;

        cpuReadData = liveStatusData;
        RefreshCpuIoLatch(liveStatusData, SpriteStatusMask);
        return liveStatusData;
    }

    private byte ReadSpriteStatusBits() =>
        (byte)((SpriteZeroHit ? 0x40 : 0) | (cpuVisibleSpriteOverflow ? 0x20 : 0));

    public byte ReadPhysicalOam(int address) => primaryOam[address];
    public byte ReadPhysicalPalette(int address) => paletteRam[address];

    private byte SampleCpuRegister(byte register)
    {
        switch (register)
        {
            case 2:
                byte status = (byte)((Vblank ? VblankFlagMask : 0) | ReadSpriteStatusBits());
                if ((Scanline == VblankStartLine && Dot == 0)
                    || (dotAdvancePending && Scanline == VblankStartLine - 1 && Dot == LastDot))
                    suppressNextVblankSet = true;
                Vblank = false;
                secondScrollWrite = false;
                return LatchReadBits(status, 0xE0);
            case 4:
                return LatchReadBits(SampleOamData(), byte.MaxValue);
            case 7:
                return SampleVramDataRegister();
            default:
                return ReadCpuIoLatch();
        }
    }

    private void LatchCpuRegisterWrite(byte register, byte writeData)
    {
        RefreshCpuIoLatch(writeData, byte.MaxValue);
        if (!RegisterWarmupComplete && register is 0 or 1 or 5 or 6)
            return;

        switch (register)
        {
            case 0:
                Control = writeData;
                TemporaryNametable = (byte)(writeData & 3);
                break;
            case 1:
                Mask = writeData;
                break;
            case 3:
                OamAddress = writeData;
                break;
            case 4:
                WriteOamData(writeData);
                break;
            case 5:
                LatchScrollWrite(writeData);
                break;
            case 6:
                LatchAddressWrite(writeData);
                break;
            case 7:
                LatchVramDataWrite(writeData);
                break;
        }
    }

    private void WriteOamData(byte writeData)
    {
        if (RenderingAddressingActive)
        {
            // The rendering write clocks the sprite index and clears the two byte-index bits.
            OamAddress = (byte)((OamAddress + 4) & 0xFC);
            return;
        }

        // OAM attribute bits 2–4 have no storage on this PPU.
        primaryOam[OamAddress] = (OamAddress & 3) == 2 ? (byte)(writeData & 0xE3) : writeData;
        OamAddress = unchecked((byte)(OamAddress + 1));
    }

    private void LatchScrollWrite(byte writeData)
    {
        if (!secondScrollWrite)
        {
            t = (ushort)((t & ~0x001F) | (writeData >> 3));
            fineX = (byte)(writeData & 7);
        }
        else
        {
            t = (ushort)((t & ~0x73E0) | ((writeData & 0xF8) << 2) | ((writeData & 7) << 12));
        }
        secondScrollWrite = !secondScrollWrite;
    }

    private byte TemporaryNametable
    {
        set => t = (ushort)((t & ~TemporaryNametableMask) | ((value & 3) << NametableShift));
    }

    private void LatchAddressWrite(byte writeData)
    {
        if (!secondScrollWrite)
        {
            t = (ushort)((t & 0x00FF) | ((writeData & 0x3F) << 8));
        }
        else
        {
            t = (ushort)((t & 0x7F00) | writeData);
            addressCopyValue = t;
            addressCopyDelayDots = 3 + (dotAdvancePending ? 1 : 0);
        }
        secondScrollWrite = !secondScrollWrite;
    }

    private byte SampleVramDataRegister()
    {
        if (vramReadHoldoffDots > 0)
            return ReadCpuIoLatch();

        ushort address = CpuVramMemoryAddress();
        bool paletteSelected = address >= 0x3F00;
        byte readData = paletteSelected ? ReadPaletteColor(address) : vramReadBuffer;
        ushort refillAddress = paletteSelected ? (ushort)(address - 0x1000) : address;
        if (RenderingAddressingActive)
            startRenderingReadOnClose = true;
        else
        {
            QueueCpuMemoryRead(refillAddress);
            incrementVramAddressPending = true;
        }

        vramReadHoldoffDots = 6;
        return LatchReadBits(readData, paletteSelected ? (byte)0x3F : byte.MaxValue);
    }

    private void LatchVramDataWrite(byte writeData)
    {
        ushort address = CpuVramMemoryAddress();
        if (address >= 0x3F00)
            paletteRam[PaletteRamIndex(address)] = (byte)(writeData & 0x3F);
        else
            QueueCpuMemoryWrite(address, writeData);
        incrementVramAddressPending = true;
    }

    private byte ReadPaletteColor(ushort address)
    {
        byte color = paletteRam[PaletteRamIndex(address)];
        return (Mask & 1) != 0 ? (byte)(color & 0x30) : color;
    }

    private static int PaletteRamIndex(ushort address)
    {
        int index = address & 0x1F;
        return (index & 0x13) == 0x10 ? index & 0x0F : index;
    }

    private byte LatchReadBits(byte value, byte driveMask)
    {
        byte result = (byte)((ReadCpuIoLatch() & ~driveMask) | (value & driveMask));
        RefreshCpuIoLatch(value, driveMask);
        return result;
    }

    private byte ReadCpuIoLatch()
    {
        int visibleBits = cpuIoLatch;
        for (int bit = 0; bit < 8; bit++)
        {
            if (currentMasterTransition - ioBitRefresh[bit] >= IoDecayMasterTransitions)
                visibleBits &= ~(1 << bit);
        }
        return (byte)visibleBits;
    }

    private void RefreshCpuIoLatch(byte value, byte driveMask)
    {
        cpuIoLatch = (byte)((cpuIoLatch & ~driveMask) | (value & driveMask));
        for (int bit = 0; bit < 8; bit++)
        {
            if ((driveMask & (1 << bit)) != 0)
                ioBitRefresh[bit] = currentMasterTransition;
        }
    }

    private void ResetPortRegisters()
    {
        Control = 0;
        Mask = 0;
        t = 0;
        fineX = 0;
        secondScrollWrite = false;
        vramReadBuffer = 0;
        cpuIoLatch = 0;
        cpuAccessSelected = false;
        addressCopyDelayDots = 0;
        incrementVramAddressPending = false;
        vramReadHoldoffDots = 0;
        startRenderingReadOnClose = false;
        renderingReadStrobeDotsRemaining = 0;
        pendingMemoryAccess = null;
        memoryPhase = MemoryPhase.Idle;
    }
}
