using SDNES.Hardware.Apu;

namespace SDNES.Hardware.Cpu;

internal sealed partial class Rp2A03G(
    Signal resetN,
    Signal nmiN,
    Signal cartridgeIrqN,
    AddressBus16 address,
    DataBus8 dataBus,
    Signal read,
    Signal m2,
    Signal m2Driven,
    Signal busValid,
    Signal controllerRead1N,
    Signal controllerRead2N,
    Signal out0,
    Signal out1,
    Signal out2,
    bool resetReleaseStartsOnGet = true)
{
    internal const int MasterTransitionsPerCpuCycle = 24;
    private const int M2RisePhase = 9;
    private const int WriteDriveStartPhase = 12;
    private const int NmiSamplePhase = 17;
    private const ushort ApuStatusAddress = 0x4015;
    private const ushort OamDmaAddress = 0x4014;
    private const ushort Controller1Address = 0x4016;
    private const ushort Controller2Address = 0x4017;

    private readonly DataBusDriver dataDriver = dataBus.ConnectDriver();
    private bool previousResetN = resetN.Value;
    private byte internalRetainedData;
    private byte controllerOutputLatch;
    private byte? pendingControllerOutput;

    public CpuCore Core { get; } = new();
    public AudioProcessingUnit Apu { get; } = new();
    public int CpuCyclePhase { get; private set; }
    public bool CpuCycleBoundary { get; private set; }
    public bool ExternalTransferCompleted { get; private set; }
    public bool DmaGetCycle { get; private set; } = true;
    public byte InternalRetainedData => internalRetainedData;

    public int TransitionsToNextStrobe => CpuCyclePhase switch
    {
        < M2RisePhase => M2RisePhase - CpuCyclePhase,
        < WriteDriveStartPhase when !read.Value => WriteDriveStartPhase - CpuCyclePhase,
        < NmiSamplePhase => NmiSamplePhase - CpuCyclePhase,
        _ => MasterTransitionsPerCpuCycle - CpuCyclePhase
    };

    // The board stops at or before the next strobe, so at most one can be due.
    public void AdvanceClock(int transitions, bool wramDrivingOamRead)
    {
        int phase = CpuCyclePhase + transitions;
        CpuCyclePhase = phase == MasterTransitionsPerCpuCycle ? 0 : phase;
        CpuCycleBoundary = CpuCyclePhase == 0;
        ExternalTransferCompleted = false;

        if (resetN.Value && CpuCyclePhase == NmiSamplePhase)
            Core.SampleNmiPin(nmiN.Value);

        if (!CpuCycleBoundary || !resetN.Value)
            return;

        CompleteCpuCycle(wramDrivingOamRead);
        DmaGetCycle = !DmaGetCycle;
        Apu.ClockCpuBoundary(DmaGetCycle);
        SelectCpuBusOwner();
        if (!DmaGetCycle && pendingControllerOutput is byte nextControllerOutput)
        {
            // OUT0–2 publish only when the APU phase enters PUT.
            controllerOutputLatch = nextControllerOutput;
            pendingControllerOutput = null;
        }
    }

    public bool SampleResetLine()
    {
        if (previousResetN == resetN.Value)
            return false;

        previousResetN = resetN.Value;
        if (resetN.Value)
        {
            // Preserve the deterministic GET baseline and allow validation on the other phase.
            DmaGetCycle = resetReleaseStartsOnGet;
            Core.PrepareResetSequence();
            Apu.ReleaseReset(firstCycleGet: DmaGetCycle);
        }
        else
        {
            Apu.AssertReset();
            ClearDmaOnReset();
            pendingControllerOutput = null;
        }

        return true;
    }

    public bool DriveCpuBusPinsForCurrentPhase()
    {
        // Address, R/W and OUT0–2 latch at cycle closure. M2 and write data
        // have separate strobes. The pins hold their levels between these phases.
        if (!(CpuCycleBoundary || CpuCyclePhase == M2RisePhase ||
            (CpuCyclePhase == WriteDriveStartPhase && !read.Value)))
            return false;

        DriveCpuBusPins();
        return true;
    }

    public void DriveCpuBusPins()
    {
        // M2's early rise precedes the core's write-data phase by three transitions.
        bool resetReleased = resetN.Value;
        m2Driven.Value = resetReleased;
        m2.Value = resetReleased && CpuCyclePhase >= M2RisePhase;
        busValid.Value = resetReleased;
        address.Value = busOwner switch
        {
            CpuBusOwner.OamRead => (ushort)((oamSourcePage << 8) | oamSourceOffset),
            CpuBusOwner.OamWrite => 0x2004,
            CpuBusOwner.DmcRead => Apu.Dmc.ReaderAddress,
            _ => Core.BusAddress
        };
        bool isReadCycle = busOwner == CpuBusOwner.Core ? Core.BusRead : busOwner != CpuBusOwner.OamWrite;
        read.Value = isReadCycle;

        // The RP2A03G's controller selects follow the entire read cycle.
        bool reading = resetReleased && isReadCycle;
        ushort internalReadAddress = InternalReadAddress;
        controllerRead1N.Value = !(reading && internalReadAddress == Controller1Address);
        controllerRead2N.Value = !(reading && internalReadAddress == Controller2Address);
        out0.Value = (controllerOutputLatch & 1) != 0;
        out1.Value = (controllerOutputLatch & 2) != 0;
        out2.Value = (controllerOutputLatch & 4) != 0;

        if (resetReleased && !isReadCycle && CpuCyclePhase >= WriteDriveStartPhase)
            dataDriver.Drive(busOwner == CpuBusOwner.OamWrite ? oamBufferedByte!.Value : Core.BusWriteData);
        else
            dataDriver.Release();
    }

    private void CompleteCpuCycle(bool wramDrivingOamRead)
    {
        bool irqN = cartridgeIrqN.Value && !Apu.Status.FrameInterruptRequested && !Apu.Dmc.InterruptRequested;
        Core.SampleIrqPin(irqN);
        if (busOwner != CpuBusOwner.Core)
        {
            CompleteHeldOrDmaCycle(wramDrivingOamRead);
            return;
        }

        if (!Core.BusRead)
        {
            internalRetainedData = Core.BusWriteData;
            if (Core.BusAddress == Controller1Address)
                pendingControllerOutput = (byte)(internalRetainedData & 7);
            else if (Core.BusAddress == OamDmaAddress)
                RequestOamTransfer(internalRetainedData);
            else if (Core.BusAddress is >= 0x4000 and <= 0x4017)
                Apu.LatchRegisterWrite(Core.BusAddress, internalRetainedData, DmaGetCycle);
            ExternalTransferCompleted = true;
            Core.CompleteBusCycle(0);
            return;
        }

        Core.CompleteBusCycle(SampleCoreRead());
    }

    private byte SampleCoreRead()
    {
        if (Core.BusAddress == ApuStatusAddress)
        {
            // The peripheral supplies the internal data path while the external bus floats.
            return Apu.SampleStatusAndAcknowledgeFrameInterrupt(internalRetainedData);
        }

        internalRetainedData = SampleExternalData();
        ExternalTransferCompleted = true;
        return internalRetainedData;
    }

    private byte SampleExternalData()
    {
        if (dataBus.KnownMask != byte.MaxValue)
        {
            string access = busOwner switch
            {
                CpuBusOwner.HeldCoreRead => "CPU held read",
                CpuBusOwner.OamRead => "OAM DMA read",
                CpuBusOwner.DmcRead => "DMC DMA read",
                _ => "CPU read"
            };
            throw new UndefinedCpuReadException(address.Value, dataBus.ReadFaultSample(), access);
        }

        return dataBus.Value;
    }
}
