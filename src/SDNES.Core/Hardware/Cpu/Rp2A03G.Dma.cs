using SDNES.Hardware.Apu;

namespace SDNES.Hardware.Cpu;

internal sealed partial class Rp2A03G
{
    private enum CpuBusOwner
    {
        Core,
        HeldCoreRead,
        OamRead,
        OamWrite,
        DmcRead
    }

    private CpuBusOwner busOwner;
    private byte oamSourcePage;
    private bool oamHaltPending;
    private bool oamDmaActive;
    private int oamSourceOffset;
    private byte? oamBufferedByte;
    private DmcHaltRequest dmcHaltPending;
    private bool dmcHaltDelayedByWrite;
    private bool dmcDummyReadPending;
    private bool dmcSampleGetPending;

    private bool DmaOwnsReadPins => busOwner is CpuBusOwner.DmcRead or CpuBusOwner.OamRead;

    public bool CoreReadHeld => busOwner != CpuBusOwner.Core;
    public bool OamDmaReading => busOwner == CpuBusOwner.OamRead;
    public bool OamDmaWriting => busOwner == CpuBusOwner.OamWrite;
    public bool DmcDmaReading => busOwner == CpuBusOwner.DmcRead;
    public byte OamDmaSourcePage => oamSourcePage;
    public bool OamDmaHaltPending => oamHaltPending;
    public byte? OamDmaSourceOffset => oamDmaActive ? (byte)oamSourceOffset : null;
    public byte? OamDmaBufferedByte => oamBufferedByte;
    public bool DmcHaltDelayedByWrite => dmcHaltDelayedByWrite;
    public bool DmcDummyReadPending => dmcDummyReadPending;
    public bool DmcSampleGetPending => dmcSampleGetPending;

    public bool DmaControllerReadOverlap => DmaOwnsReadPins && ControllerReadPort != 0;

    public ushort InternalReadAddress => DmaOwnsReadPins
        ? (ushort)((Core.BusAddress & 0xFFE0) | (ExternalAddress & 0x1F))
        : Core.BusAddress;

    private void RequestOamTransfer(byte sourcePage)
    {
        oamSourcePage = sourcePage;
        oamHaltPending = true;
    }

    private void SelectCpuBusOwner()
    {
        if (Apu.Dmc.StopReaderAtBoundary)
        {
            // The output unit can empty its buffer on GET, one boundary before
            // a stop and the pending reload both reach the following PUT.
            bool abortsScheduledReload = !DmaGetCycle && dmcHaltPending == DmcHaltRequest.Reload
                && !dmcHaltDelayedByWrite;
            dmcHaltPending = abortsScheduledReload ? DmcHaltRequest.AbortedReload : DmcHaltRequest.None;
            dmcHaltDelayedByWrite = false;
            // A DMA that already halted before this stop still uses its physical
            // bus cycle. The stopped reader discards the returned byte.
        }
        if (Apu.Dmc.HaltRequest != DmcHaltRequest.None)
        {
            dmcHaltPending = Apu.Dmc.HaltRequest;
            dmcHaltDelayedByWrite = false;
        }

        busOwner = CpuBusOwner.Core;
        bool dmcHalt = dmcHaltPending switch
        {
            DmcHaltRequest.Load => DmaGetCycle || dmcHaltDelayedByWrite,
            DmcHaltRequest.Reload => !DmaGetCycle || dmcHaltDelayedByWrite,
            DmcHaltRequest.AbortedReload => !DmaGetCycle,
            _ => false
        };
        if (!Core.BusRead)
        {
            // Writes cannot be held. An aborted request has only one halt opportunity.
            if (dmcHalt)
            {
                if (dmcHaltPending == DmcHaltRequest.AbortedReload)
                    dmcHaltPending = DmcHaltRequest.None;
                else
                    dmcHaltDelayedByWrite = true;
            }
            return;
        }
        bool dmaWasHoldingCore = oamDmaActive || dmcDummyReadPending || dmcSampleGetPending;

        if (oamHaltPending)
        {
            oamHaltPending = false;
            oamDmaActive = true;
            oamSourceOffset = 0;
        }
        if (dmcHalt)
        {
            dmcDummyReadPending = dmcHaltPending != DmcHaltRequest.AbortedReload;
            dmcHaltPending = DmcHaltRequest.None;
            dmcHaltDelayedByWrite = false;
        }
        else if (dmcSampleGetPending && DmaGetCycle)
        {
            busOwner = CpuBusOwner.DmcRead;
            return;
        }
        else if (dmcDummyReadPending)
        {
            // An overlapping OAM cycle can satisfy the DMC dummy cycle.
            dmcDummyReadPending = false;
            dmcSampleGetPending = true;
        }

        if (oamDmaActive && dmaWasHoldingCore)
        {
            if (DmaGetCycle && oamBufferedByte is null)
            {
                busOwner = CpuBusOwner.OamRead;
                return;
            }
            if (!DmaGetCycle && oamBufferedByte.HasValue)
            {
                busOwner = CpuBusOwner.OamWrite;
                return;
            }
        }

        if (oamDmaActive || dmaWasHoldingCore || dmcHalt)
            busOwner = CpuBusOwner.HeldCoreRead;
    }

    private void CompleteHeldOrDmaCycle(DataBus8 previousCpuData, bool wramDrivingOamRead)
    {
        Core.HoldReadCycle();
        switch (busOwner)
        {
            case CpuBusOwner.HeldCoreRead:
                SampleCoreRead(previousCpuData);
                break;
            case CpuBusOwner.OamRead:
                oamBufferedByte = SampleDmaRead(previousCpuData, wramDrivingOamRead);
                break;
            case CpuBusOwner.OamWrite:
                oamBufferedByte = null;
                oamSourceOffset++;
                oamDmaActive = oamSourceOffset != 256;
                ExternalTransferCompleted = true;
                break;
            case CpuBusOwner.DmcRead:
                Apu.Dmc.LatchFetchedByte(SampleDmaRead(previousCpuData));
                dmcSampleGetPending = false;
                break;
        }
    }

    private byte SampleDmaRead(DataBus8 previousCpuData, bool wramDrivingOamRead = false)
    {
        ExternalTransferCompleted = true;
        if (InternalReadAddress == ApuStatusAddress)
        {
            byte statusData = wramDrivingOamRead && (previousCpuData.KnownMask & previousCpuData.DrivenMask & 0x20) != 0
                ? (byte)((internalRetainedData & ~0x20) | (previousCpuData.Value & 0x20)) : internalRetainedData;
            return Apu.SampleStatusAndAcknowledgeFrameInterrupt(statusData);
        }

        return SampleExternalData(previousCpuData);
    }

    private void ClearDmaOnReset()
    {
        busOwner = CpuBusOwner.Core;
        oamHaltPending = false;
        oamDmaActive = false;
        oamBufferedByte = null;
        dmcHaltPending = DmcHaltRequest.None;
        dmcHaltDelayedByWrite = false;
        dmcDummyReadPending = false;
        dmcSampleGetPending = false;
    }
}
