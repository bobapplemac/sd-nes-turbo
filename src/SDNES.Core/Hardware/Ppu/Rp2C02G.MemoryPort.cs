namespace SDNES.Hardware.Ppu;

internal readonly record struct PpuMemoryStrobes(bool LatchAddress = false, bool Read = false, bool Write = false);

internal sealed partial class Rp2C02G
{
    private enum MemoryPhase
    {
        Idle,
        Address,
        Data
    }

    private enum MemoryReadTarget
    {
        CpuReadBuffer,
        Nametable,
        Attribute,
        PatternLow,
        PatternHigh,
        SpriteLow,
        SpriteHigh,
        Dummy
    }

    private readonly record struct MemoryAccess(
        ushort Address, bool Read, byte WriteData, MemoryReadTarget Target = MemoryReadTarget.CpuReadBuffer);

    private MemoryPhase memoryPhase;
    private int renderingReadStrobeDotsRemaining;
    private bool RenderingCpuAle => renderingReadStrobeDotsRemaining == 3;
    private bool RenderingCpuRead => renderingReadStrobeDotsRemaining == 1;
    private MemoryAccess currentMemoryAccess;
    private MemoryAccess? pendingMemoryAccess;

    public ushort UpperMemoryAddress { get; private set; }
    public PpuMemoryStrobes MemoryStrobes { get; private set; }

    private bool RenderingAddressingActive => RenderingEnabled && (Scanline < 240 || Scanline == PreRenderLine);

    private ushort CpuVramMemoryAddress() => RenderingAddressingActive && memoryPhase != MemoryPhase.Idle
        ? currentMemoryAccess.Address
        : (ushort)(v & PpuAddressMask);

    private void QueueCpuMemoryRead(ushort address)
    {
        pendingMemoryAccess = new MemoryAccess(address, Read: true, WriteData: 0);
    }

    private void QueueCpuMemoryWrite(ushort address, byte writeData)
    {
        pendingMemoryAccess = new MemoryAccess(address, Read: false, WriteData: writeData);
    }

    private void SamplePreviousMemoryDataPhase(DataBus8 settledMemoryData)
    {
        if (RenderingCpuRead && !MemoryStrobes.Write)
        {
            if (settledMemoryData.KnownMask != byte.MaxValue)
                throw new UndefinedHardwareSampleException("PPUDATA refill", null, settledMemoryData.ReadFaultSample());
            vramReadBuffer = settledMemoryData.Value;
        }

        if (memoryPhase != MemoryPhase.Data || !currentMemoryAccess.Read)
            return;

        if (settledMemoryData.KnownMask != byte.MaxValue)
            throw new UndefinedHardwareSampleException("PPU memory read", currentMemoryAccess.Address, settledMemoryData.ReadFaultSample());

        byte readData = settledMemoryData.Value;
        LatchPpuMemoryRead(currentMemoryAccess.Target, readData);
        if (RenderingAddressingActive && pendingMemoryAccess is { Read: true } cpuRead
            && cpuRead.Address == currentMemoryAccess.Address
            && currentMemoryAccess.Target != MemoryReadTarget.CpuReadBuffer)
        {
            vramReadBuffer = readData;
            pendingMemoryAccess = null;
        }
    }

    private void AdvanceMemoryPort(ushort nametableAddressBeforeScrollClock)
    {
        if (memoryPhase == MemoryPhase.Address)
        {
            if (RenderingAddressingActive && pendingMemoryAccess is { Read: false } cpuWrite
                && cpuWrite.Address == currentMemoryAccess.Address
                && currentMemoryAccess.Target != MemoryReadTarget.CpuReadBuffer)
            {
                // A rendering-time write uses the low address byte already on the PPU path.
                currentMemoryAccess = currentMemoryAccess with
                {
                    Read = false,
                    WriteData = unchecked((byte)currentMemoryAccess.Address)
                };
                pendingMemoryAccess = null;
            }
            memoryPhase = MemoryPhase.Data;
        }
        else if (pendingMemoryAccess is MemoryAccess nextAccess)
        {
            if (RenderingAddressingActive && !nextAccess.Read)
                nextAccess = nextAccess with { WriteData = unchecked((byte)nextAccess.Address) };
            currentMemoryAccess = nextAccess;
            pendingMemoryAccess = null;
            memoryPhase = MemoryPhase.Address;
        }
        else if (PrepareRenderingFetch(nametableAddressBeforeScrollClock) is MemoryAccess renderingFetch)
        {
            currentMemoryAccess = renderingFetch;
            memoryPhase = MemoryPhase.Address;
        }
        else
        {
            memoryPhase = MemoryPhase.Idle;
        }
    }

    public byte? PublishMemoryPhase()
    {
        bool latchAddress = memoryPhase == MemoryPhase.Address ||
            (RenderingCpuAle && (memoryPhase != MemoryPhase.Data || currentMemoryAccess.Read));
        bool memoryWriteActive = memoryPhase == MemoryPhase.Data && !currentMemoryAccess.Read;
        bool memoryReadActive = !memoryWriteActive && (RenderingCpuRead || memoryPhase == MemoryPhase.Data);
        MemoryStrobes = new(latchAddress, memoryReadActive, memoryWriteActive);

        if (memoryPhase != MemoryPhase.Idle)
            UpperMemoryAddress = (ushort)(currentMemoryAccess.Address & 0x3F00);
        else if (RenderingCpuAle || RenderingCpuRead || !RenderingAddressingActive)
            UpperMemoryAddress = (ushort)(v & 0x3F00);
        else if (Scanline < 240 && Dot == 0)
            // No read strobe at dot 0, but the CHR pattern address is on the pins.
            UpperMemoryAddress = (ushort)(BackgroundPatternAddress() & 0x3F00);

        if (latchAddress && !memoryReadActive)
            return unchecked((byte)(memoryPhase == MemoryPhase.Idle ? v : currentMemoryAccess.Address));
        return memoryWriteActive ? currentMemoryAccess.WriteData : null;
    }

    private void AdvanceAddressRegisters(bool renderingWasEnabled)
    {
        bool cpuVramIncrement = incrementVramAddressPending;
        incrementVramAddressPending = false;
        // Like the OAM reset, the terminal scroll strobe uses the prior render gate.
        bool terminalYClock = renderingWasEnabled && Dot == 256 && (Scanline < 240 || Scanline == PreRenderLine);
        if (RenderingAddressingActive)
        {
            ClockRenderingScroll(cpuVramIncrement, terminalYClock);
        }
        else
        {
            if (terminalYClock)
                IncrementFineAndCoarseY();
            if (cpuVramIncrement)
            {
                int increment = (Control & 0x04) == 0 ? 1 : 32;
                v = (ushort)((v + increment) & 0x7FFF);
            }
        }

        if (addressCopyDelayDots > 0 && --addressCopyDelayDots == 0)
        {
            // Related scroll loads can reach the same address latch on this dot.
            if (RenderingAddressingActive && Dot == 257)
                v &= addressCopyValue;
            else if (RenderingAddressingActive && CoarseXClockDot)
                v = (ushort)((addressCopyValue & ~HorizontalScrollMask) | (v & addressCopyValue & HorizontalScrollMask));
            else
                v = addressCopyValue;
            t = v;
        }
        if (vramReadHoldoffDots > 0)
            vramReadHoldoffDots--;

    }

    private void IncrementCoarseX()
    {
        if ((v & 0x001F) == 31)
            v = (ushort)((v & ~0x001F) ^ 0x0400);
        else
            v++;
    }

    private void IncrementFineAndCoarseY()
    {
        if ((v & 0x7000) != 0x7000)
        {
            v += 0x1000;
            return;
        }

        int coarseY = (v >> 5) & 31;
        v &= 0x0FFF;
        if (coarseY == 29)
        {
            coarseY = 0;
            v ^= 0x0800;
        }
        else
        {
            coarseY = (coarseY + 1) & 31;
        }
        v = (ushort)((v & ~0x03E0) | (coarseY << 5));
    }
}
