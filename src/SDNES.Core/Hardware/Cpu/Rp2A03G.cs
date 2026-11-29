using SDNES.Hardware.Apu;

namespace SDNES.Hardware.Cpu;

internal sealed partial class Rp2A03G(
    ConsoleReset reset,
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

    private byte internalRetainedData;
    private byte? pendingControllerOutput;

    public CpuCore Core { get; } = new();
    public AudioProcessingUnit Apu { get; } = new();
    public ushort ExternalAddress { get; private set; }
    public bool ExternalRead { get; private set; } = true;
    public int CpuCyclePhase { get; private set; }
    public bool M2High => CpuCyclePhase >= M2RisePhase && reset.Released;
    public bool CpuCycleBoundary { get; private set; }
    public bool DmaGetCycle { get; private set; } = true;
    public byte InternalRetainedData => internalRetainedData;
    public byte ControllerOutputs { get; private set; }
    public int ControllerReadPort { get; private set; }

    public int TransitionsToNextStrobe => CpuCyclePhase switch
    {
        < M2RisePhase => M2RisePhase - CpuCyclePhase,
        < WriteDriveStartPhase when !ExternalRead => WriteDriveStartPhase - CpuCyclePhase,
        < NmiSamplePhase => NmiSamplePhase - CpuCyclePhase,
        _ => MasterTransitionsPerCpuCycle - CpuCyclePhase
    };

    public bool SamplesNmiAtPhase(int phase) => phase == NmiSamplePhase && reset.Released;

    public void SampleNmi(bool nmiN) => Core.SampleNmiPin(nmiN);

    // The board stops at or before the next strobe. Report whether the closing
    // cycle completed an external transfer whose settled data can be retained.
    public bool AdvanceClockToPhase(int phase, DataBus8 previousCpuData, bool wramDrivingOamRead)
    {
        CpuCyclePhase = phase == MasterTransitionsPerCpuCycle ? 0 : phase;
        CpuCycleBoundary = CpuCyclePhase == 0;
        if (!CpuCycleBoundary || !reset.Released)
            return false;

        bool externalTransferCompleted = CompleteCpuCycle(previousCpuData, wramDrivingOamRead);
        DmaGetCycle = !DmaGetCycle;
        Apu.ClockCpuBoundary(DmaGetCycle);
        SelectCpuBusOwner();
        if (!DmaGetCycle && pendingControllerOutput is byte nextControllerOutput)
        {
            // OUT0–2 publish only when the APU phase enters PUT.
            ControllerOutputs = nextControllerOutput;
            pendingControllerOutput = null;
        }
        return externalTransferCompleted;
    }

    public void ApplyResetLineChange()
    {
        if (reset.Released)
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
    }

    // A strobe requests board settlement even when the CPU releases the data bus.
    public bool TryPublishCpuStrobe(out byte? dataDrive)
    {
        if (CpuCycleBoundary)
        {
            dataDrive = PublishCpuBusCycle();
            return true;
        }
        // M2 follows the phase. Its rise only requires motherboard settlement.
        bool writeDriveStarts = CpuCyclePhase == WriteDriveStartPhase && !ExternalRead;
        dataDrive = writeDriveStarts ? CpuWriteDrive() : null;
        return CpuCyclePhase == M2RisePhase || writeDriveStarts;
    }

    public byte? PublishCpuBusCycle()
    {
        ExternalAddress = busOwner switch
        {
            CpuBusOwner.OamRead => (ushort)((oamSourcePage << 8) | oamSourceOffset),
            CpuBusOwner.OamWrite => 0x2004,
            CpuBusOwner.DmcRead => Apu.Dmc.ReaderAddress,
            _ => Core.BusAddress
        };
        ExternalRead = busOwner == CpuBusOwner.Core ? Core.BusRead : busOwner != CpuBusOwner.OamWrite;

        // Controller reads follow the entire cycle, including during DMA overlap.
        bool reading = reset.Released && ExternalRead;
        ControllerReadPort = !reading ? 0 : InternalReadAddress switch
        {
            Controller1Address => 1,
            Controller2Address => 2,
            _ => 0
        };

        return CpuWriteDrive();
    }

    private byte? CpuWriteDrive() => reset.Released && !ExternalRead && CpuCyclePhase >= WriteDriveStartPhase
        ? busOwner == CpuBusOwner.OamWrite ? oamBufferedByte!.Value : Core.BusWriteData
        : null;

    private bool CompleteCpuCycle(DataBus8 previousCpuData, bool wramDrivingOamRead)
    {
        // NROM leaves cartridge /IRQ undriven, so only the two APU sources can pull it low.
        bool irqN = !Apu.Status.FrameInterruptRequested && !Apu.Dmc.InterruptRequested;
        Core.SampleIrqPin(irqN);
        if (busOwner != CpuBusOwner.Core)
        {
            return CompleteHeldOrDmaCycle(previousCpuData, wramDrivingOamRead);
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
            Core.CompleteBusCycle(0);
            return true;
        }

        return ServiceCoreRead(previousCpuData, held: false);
    }

    // A held read still samples the port and applies its side effects.
    private bool ServiceCoreRead(DataBus8 previousCpuData, bool held)
    {
        bool externalRead = Core.BusAddress != ApuStatusAddress;
        byte data;
        if (externalRead)
        {
            internalRetainedData = SampleExternalData(previousCpuData);
            data = internalRetainedData;
        }
        else
        {
            // The peripheral supplies the internal data path while the external bus floats.
            data = Apu.SampleStatusAndAcknowledgeFrameInterrupt(internalRetainedData);
        }

        if (!held)
            Core.CompleteBusCycle(data);
        return externalRead;
    }

    private byte SampleExternalData(DataBus8 previousCpuData)
    {
        if (previousCpuData.KnownMask != byte.MaxValue)
        {
            string access = busOwner switch
            {
                CpuBusOwner.HeldCoreRead => "CPU held read",
                CpuBusOwner.OamRead => "OAM DMA read",
                CpuBusOwner.DmcRead => "DMC DMA read",
                _ => "CPU read"
            };
            throw new UndefinedCpuReadException(ExternalAddress, previousCpuData.ReadFaultSample(), access);
        }

        return previousCpuData.Value;
    }
}
