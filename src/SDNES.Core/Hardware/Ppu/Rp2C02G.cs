namespace SDNES.Hardware.Ppu;

internal sealed partial class Rp2C02G
{
    private const int MasterTransitionsPerDot = 8;
    private const int LastDot = 340;
    private const int VblankStartLine = 241;
    private const int PreRenderLine = 261;

    private readonly Signal resetN;
    private readonly Signal nmiN;
    private readonly AddressBus16 cpuAddress;
    private readonly DataBus8 cpuData;
    private readonly Signal cpuRead;
    private readonly Signal cpuChipSelectN;
    private readonly AddressBus16 upperMemoryAddress;
    private readonly DataBus8 addressDataBus;
    private readonly Signal ale;
    private readonly Signal memoryReadN;
    private readonly Signal memoryWriteN;
    private readonly DataBusDriver cpuDataDriver;
    private readonly DataBusDriver addressDataDriver;
    private readonly int startupPhaseOffset;

    private bool previousResetN;
    private int dotPhase;
    private int transitionsUntilInitialDot;
    private bool firstDotBoundary;
    private bool dotAdvancePending;
    private bool suppressNextVblankSet;

    public int Scanline { get; private set; }
    public int Dot { get; private set; }
    public int DotPhase => dotPhase;
    public bool OddFrame { get; private set; }
    public bool DotBoundary { get; private set; }
    public bool RegisterWarmupComplete { get; private set; }
    public bool Vblank { get; private set; }
    public bool SpriteZeroHit { get; private set; }
    public bool SpriteOverflow { get; private set; }
    private bool cpuVisibleSpriteOverflow;

    public bool RenderingEnabled { get; private set; }
    public int TransitionsToNextDot => !resetN.Value ? int.MaxValue :
        transitionsUntilInitialDot > 0 ? transitionsUntilInitialDot : MasterTransitionsPerDot - dotPhase;

    public Rp2C02G(
        Signal resetN,
        Signal nmiN,
        AddressBus16 cpuAddress,
        DataBus8 cpuData,
        Signal cpuRead,
        Signal cpuChipSelectN,
        AddressBus16 upperMemoryAddress,
        DataBus8 addressDataBus,
        Signal ale,
        Signal memoryReadN,
        Signal memoryWriteN,
        int startupPhaseOffset)
    {
        if (startupPhaseOffset is not (0 or 2 or 4 or 6))
            throw new ArgumentOutOfRangeException(nameof(startupPhaseOffset));

        this.resetN = resetN;
        this.nmiN = nmiN;
        this.cpuAddress = cpuAddress;
        this.cpuData = cpuData;
        this.cpuRead = cpuRead;
        this.cpuChipSelectN = cpuChipSelectN;
        this.upperMemoryAddress = upperMemoryAddress;
        this.addressDataBus = addressDataBus;
        this.ale = ale;
        this.memoryReadN = memoryReadN;
        this.memoryWriteN = memoryWriteN;
        this.startupPhaseOffset = startupPhaseOffset;
        cpuDataDriver = cpuData.ConnectDriver();
        addressDataDriver = addressDataBus.ConnectDriver();
        previousResetN = resetN.Value;
        ResetSpritePipeline();
    }

    private byte? horizontalCopyCpuD0;

    public void AdvanceClock(int transitions)
    {
        PixelAtThisEdge = null;
        DotBoundary = false;
        firstDotBoundary = false;
        if (!resetN.Value)
            return;

        if (transitionsUntilInitialDot > 0)
        {
            transitionsUntilInitialDot -= transitions;
            firstDotBoundary = transitionsUntilInitialDot == 0;
            DotBoundary = firstDotBoundary;
        }
        else
        {
            dotPhase = (dotPhase + transitions) % MasterTransitionsPerDot;
            DotBoundary = dotPhase == 0;
        }

        dotAdvancePending = DotBoundary;
        // Sample the previous settled CPU data when the raster copy and the write drive share an edge.
        horizontalCopyCpuD0 = dotAdvancePending && Scanline is >= 0 and < 240 && Dot == 256
            && cpuAccessSelected && !cpuAccessRead && selectedRegister == 0
            && cpuData.DrivenMask == 0 && (cpuData.KnownMask & 1) != 0
            ? (byte)(cpuData.Value & 1)
            : null;
        if (dotAdvancePending)
            SamplePreviousMemoryDataPhase();
    }

    public void AdvanceDot()
    {
        if (!dotAdvancePending)
            return;

        dotAdvancePending = false;
        if (!firstDotBoundary)
            AdvanceRasterPosition();
        // Sprite-zero comparison arrives at the status latch on the following dot.
        if (spriteZeroHitPending)
        {
            SpriteZeroHit = true;
            spriteZeroHitPending = false;
        }
        if (Scanline == VblankStartLine && Dot == 1)
        {
            if (!suppressNextVblankSet)
                Vblank = true;
            suppressNextVblankSet = false;
        }
        else if (Scanline == PreRenderLine && Dot == 1)
        {
            Vblank = false;
            SpriteZeroHit = false;
            SpriteOverflow = false;
            RegisterWarmupComplete = true;
        }

        cpuVisibleSpriteOverflow = SpriteOverflow;
        bool renderingWasEnabled = RenderingEnabled;
        RenderingEnabled = (Mask & 0x18) != 0;
        ClockOamRowHandoff(renderingWasEnabled);
        if (renderingReadStrobeDotsRemaining > 0)
            renderingReadStrobeDotsRemaining--;
        // The first sprite dummy fetch samples v before the horizontal reload.
        ushort nametableAddressBeforeScrollClock = NametableFetchAddress();
        AdvanceAddressRegisters(renderingWasEnabled);
        ClockBackgroundShifters(renderingWasEnabled);
        ClockSecondaryOamFetchAddress(renderingWasEnabled);
        ClockSpriteEvaluationAndFetch(renderingWasEnabled);
        AdvancePrimaryOamAddressOnEvaluationDisable(renderingWasEnabled);
        ResetSecondaryOamAddressOnStrobe(renderingWasEnabled);
        SelectVisiblePixel();
        ClockSpriteOutputUnits();
        AdvanceMemoryPort(nametableAddressBeforeScrollClock);
        if (RenderingCpuRead)
            incrementVramAddressPending = true;
    }

    public bool SampleResetLine()
    {
        if (resetN.Value == previousResetN)
            return false;

        previousResetN = resetN.Value;
        if (resetN.Value)
        {
            transitionsUntilInitialDot = startupPhaseOffset;
            // With no offset, the reset release itself establishes raster 0:0.
            DotBoundary = startupPhaseOffset == 0;
            return true;
        }

        Scanline = 0;
        Dot = 0;
        dotPhase = 0;
        dotAdvancePending = false;
        OddFrame = false;
        RegisterWarmupComplete = false;
        SpriteZeroHit = false;
        SpriteOverflow = false;
        cpuVisibleSpriteOverflow = false;
        RenderingEnabled = false;
        suppressNextVblankSet = false;
        ResetPortRegisters();
        ResetBackgroundPipeline();
        ResetSpritePipeline();
        return true;
    }

    public void DriveNmiPin()
    {
        nmiN.Value = !(resetN.Value && Vblank && NmiEnabled);
    }

    private void AdvanceRasterPosition()
    {
        bool shortenPreRenderLine = Scanline == PreRenderLine && Dot == LastDot - 1
            && OddFrame && RenderingEnabled;
        if (Dot == LastDot || shortenPreRenderLine)
        {
            Dot = 0;
            if (Scanline == PreRenderLine)
            {
                Scanline = 0;
                OddFrame = !OddFrame;
            }
            else
            {
                Scanline++;
            }
        }
        else
        {
            Dot++;
        }
    }
}
