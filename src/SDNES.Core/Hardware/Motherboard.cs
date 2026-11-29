using SDNES.Hardware.Cpu;
using SDNES.Hardware.Ppu;
using SDNES.Cartridges;

namespace SDNES.Hardware;

internal sealed class Motherboard
{
    internal const string CpuDataSignalId = "Board.CpuData";
    internal const string PpuAddressDataSignalId = "Rp2C02G.AddressData";
    private readonly Sn74Ls373AddressLatch ppuAddressLatch;
    private readonly ControllerReadBuffer controller1ReadBuffer;
    private readonly ControllerReadBuffer controller2ReadBuffer;
    private readonly DataBusDriver wramDataDriver;
    private readonly DataBusDriver ciramDataDriver;

    public ulong MasterTransition { get; private set; }
    public ConsoleReset Reset { get; } = new();

    public AddressBus16 CpuAddress { get; } = new();
    public DataBus8 CpuData { get; } = new(initialRetainedValue: 0) { SignalId = CpuDataSignalId };
    public Signal CpuRead { get; } = new() { Value = true };
    public Signal M2 { get; } = new();
    public Signal M2Driven { get; } = new();
    public Signal CpuBusValid { get; } = new();
    public Signal WramChipEnableN { get; } = new() { Value = true };
    public Signal PpuCpuChipSelectN { get; } = new() { Value = true };
    public Signal CartridgeRomSelectN { get; } = new() { Value = true };
    public Signal NmiN { get; } = new() { Value = true };
    public Signal CartridgeIrqN { get; } = new() { Value = true };
    public Signal ControllerRead1N { get; } = new() { Value = true };
    public Signal ControllerRead2N { get; } = new() { Value = true };
    // The unconnected controller inputs are pulled to raw high on the motherboard.
    public Signal ControllerSerial1N { get; } = new() { Value = true };
    public Signal ControllerSerial2N { get; } = new() { Value = true };
    public Signal Out0 { get; } = new();
    public Signal Out1 { get; } = new();
    public Signal Out2 { get; } = new();

    public AddressBus16 PpuUpperAddress { get; } = new();
    public DataBus8 PpuAddressData { get; } = new() { SignalId = PpuAddressDataSignalId };
    public Signal PpuAle { get; } = new();
    public Signal PpuReadN { get; } = new() { Value = true };
    public Signal PpuWriteN { get; } = new() { Value = true };
    public Signal CiramChipEnableN { get; } = new() { Value = true };
    public Signal CiramA10 { get; } = new();
    public AddressBus16 LatchedPpuLowAddress { get; } = new();
    public AddressBus16 CiramAddress { get; } = new();
    public AddressBus16 PpuMemoryAddress { get; } = new();

    public Ram Wram { get; } = new();
    public Ram Ciram { get; } = new();
    public Rp2A03G Cpu { get; }
    public Rp2C02G Ppu { get; }
    public NromBoard? Cartridge { get; }
    public StandardController? Controller1 { get; }
    public StandardController? Controller2 { get; }

    public Motherboard(
        NromCartridge? cartridge = null,
        bool controller1Connected = true,
        bool controller2Connected = true,
        int ppuStartupOffset = 0,
        bool resetReleaseStartsOnGet = true)
    {
        Cpu = new Rp2A03G(Reset.ResetN, NmiN, CartridgeIrqN, CpuAddress,
            CpuData, CpuRead, M2, M2Driven, CpuBusValid, ControllerRead1N, ControllerRead2N, Out0, Out1, Out2,
            resetReleaseStartsOnGet);
        Ppu = new Rp2C02G(Reset.ResetN, NmiN, CpuAddress, CpuData, CpuRead,
            PpuCpuChipSelectN, PpuUpperAddress, PpuAddressData, PpuAle, PpuReadN, PpuWriteN, ppuStartupOffset);
        wramDataDriver = CpuData.ConnectDriver();

        ppuAddressLatch = new Sn74Ls373AddressLatch(PpuAddressData, PpuAle, LatchedPpuLowAddress);
        ciramDataDriver = PpuAddressData.ConnectDriver();
        if (cartridge is not null)
        {
            Cartridge = new NromBoard(cartridge, CpuData, PpuUpperAddress, PpuAddressData,
                CiramChipEnableN, CiramA10);
        }

        if (controller1Connected)
            Controller1 = new StandardController(Out0, ControllerRead1N, ControllerSerial1N);
        if (controller2Connected)
            Controller2 = new StandardController(Out0, ControllerRead2N, ControllerSerial2N);
        controller1ReadBuffer = new ControllerReadBuffer(ControllerRead1N, ControllerSerial1N, CpuData);
        controller2ReadBuffer = new ControllerReadBuffer(ControllerRead2N, ControllerSerial2N, CpuData);
    }

    public int TransitionsToNextAction => PpuAle.Value && PpuAddressData.ResolutionPending ? 1 :
        Math.Min(Cpu.TransitionsToNextStrobe, Ppu.TransitionsToNextDot);

    internal void AdvanceMasterTime(int transitions) => MasterTransition += (uint)transitions;

    public void StepClockEdge(int transitions = 1)
    {
        AdvanceMasterTime(transitions);
        bool wramDrivingOamRead = false;
        ControllerReadBuffer? selectedController = null;
        if (Cpu.CpuCyclePhase + transitions == Rp2A03G.MasterTransitionsPerCpuCycle)
        {
            // These selects still describe the closing cycle. Only qualified
            // controller bits can override the data retained at its close.
            wramDrivingOamRead = !WramChipEnableN.Value && Cpu.OamDmaReading;
            if (Cartridge is not null && !CartridgeRomSelectN.Value && Cpu.DmaControllerReadOverlap)
                selectedController = ControllerRead1N.Value ? controller2ReadBuffer : controller1ReadBuffer;
        }
        Cpu.AdvanceClock(transitions, wramDrivingOamRead);
        Ppu.AdvanceClock(transitions);
        if (Cpu.ExternalTransferCompleted)
            CpuData.RetainCompletedTransfer(selectedController?.DrivenValue ?? 0, selectedController?.KnownMask ?? 0);

        // /CS can start a PPU register access at the same timestamp as a raster dot.
        // Held OUT0 can reload the controllers between CPU bus strobes.
        if (Cpu.DriveCpuBusPinsForCurrentPhase() || Out0.Value)
            SettleCpuMemoryPins();
        else
            Ppu.AdvanceCpuPortTime(MasterTransition);
        Ppu.AdvanceDot();
        if (Ppu.DriveLiveSpriteStatusBits())
            ResolveCpuDataPins();
        // A CPU /CS release can restart the PPUDATA read strobe between raster dots.
        if (Ppu.DotBoundary || Cpu.CpuCycleBoundary)
        {
            Ppu.DriveMemoryPins();
            SettlePpuMemoryPins();
        }
        else if (PpuAle.Value && PpuAddressData.ResolutionPending)
        {
            // The transparent latch still follows any change to AD while ALE is held.
            SettlePpuMemoryPins();
        }

        if (Cpu.CpuCycleBoundary)
        {
            AdvanceSharedResetAtCpuBoundary();
            bool cpuResetChanged = Cpu.SampleResetLine();
            bool ppuResetChanged = Ppu.SampleResetLine();
            if (cpuResetChanged || ppuResetChanged)
            {
                Cpu.DriveCpuBusPins();
                SettleCpuMemoryPins();
                Ppu.DriveMemoryPins();
                SettlePpuMemoryPins();
            }
        }

        Ppu.DriveNmiPin();
    }

    public void SettleCpuMemoryPins()
    {
        // M2 qualifies all three external ranges, including PPU and WRAM mirrors.
        // PRG is selected on writes as well as reads and can contend with the CPU.
        ushort address = CpuAddress.Value;
        bool accessSelected = M2.Value && M2Driven.Value && CpuBusValid.Value;
        WramChipEnableN.Value = !accessSelected || address >= 0x2000;
        PpuCpuChipSelectN.Value = !accessSelected || (address & 0xE000) != 0x2000;
        CartridgeRomSelectN.Value = !accessSelected || address < 0x8000;
        int wramAddress = address & (Ram.Capacity - 1);
        bool wramSelected = !WramChipEnableN.Value;
        Wram.UpdateWriteWindow(wramAddress, wramSelected && !CpuRead.Value, CpuData);
        if (wramSelected && CpuRead.Value)
            wramDataDriver.Drive(Wram.ReadPhysicalByte(wramAddress));
        else
            wramDataDriver.Release();
        Ppu.SampleCpuPortPins(MasterTransition);
        Cartridge?.DriveProgramData(address, !CartridgeRomSelectN.Value);
        Controller1?.SampleLoadAndClock();
        Controller2?.SampleLoadAndClock();
        controller1ReadBuffer.DriveCpuDataPins();
        controller2ReadBuffer.DriveCpuDataPins();

        ResolveCpuDataPins();
        Ppu.LatchSelectedControlWrite();
    }

    private void ResolveCpuDataPins()
    {
        bool nromWriteContention = Cartridge is not null && !CartridgeRomSelectN.Value && !CpuRead.Value;
        bool dmaControllerContention = Cpu.DmaControllerReadOverlap &&
            ((Cartridge is not null && !CartridgeRomSelectN.Value) || (!WramChipEnableN.Value && Cpu.OamDmaReading));
        CpuData.Resolve(nromWriteContention ? byte.MaxValue : dmaControllerContention ? (byte)0x1F : (byte)0);
    }

    private ulong? ppuOverlapCaptureEdge;
    private bool ppuReadWasActive;

    public void SettlePpuMemoryPins()
    {
        Cartridge?.DriveNametableAndChrSelectPins();
        bool readWasAlreadyDrivingData = ppuReadWasActive;
        ppuReadWasActive = !PpuReadN.Value;
        if (PpuAle.Value && !PpuReadN.Value)
        {
            if (ppuOverlapCaptureEdge != MasterTransition && Ppu.DotBoundary)
            {
                // A newly asserted /RD drives AD from the old latched address before
                // U2 samples the shared AD pins. An active /RD has settled that drive.
                if (!readWasAlreadyDrivingData)
                    SettlePpuDataDriveAtLatchedAddress();
                ppuAddressLatch.LatchLowAddress();
                ppuOverlapCaptureEdge = MasterTransition;
            }

            SettlePpuDataDriveAtLatchedAddress();
            return;
        }

        if (PpuAle.Value)
        {
            // A new address phase releases the previous memory drive. A closing write
            // still needs the old settled AD value before the address replaces it.
            SettlePpuDataDrive();
            ppuAddressLatch.LatchLowAddress();
            DrivePpuAndCiramAddressBuses();
            return;
        }

        SettlePpuDataDriveAtLatchedAddress();
    }

    private void SettlePpuDataDriveAtLatchedAddress()
    {
        DrivePpuAndCiramAddressBuses();
        SettlePpuDataDrive();
    }

    private void SettlePpuDataDrive()
    {
        int address = CiramAddress.Value & (Ram.Capacity - 1);
        bool ciramSelected = !CiramChipEnableN.Value;
        bool writing = !PpuWriteN.Value;
        Ciram.UpdateWriteWindow(address, ciramSelected && writing, PpuAddressData);
        if (ciramSelected && !writing && !PpuReadN.Value)
            ciramDataDriver.Drive(Ciram.ReadPhysicalByte(address));
        else
            ciramDataDriver.Release();
        Cartridge?.DriveCharacterData(PpuMemoryAddress.Value, !PpuReadN.Value);
        PpuAddressData.Resolve();
    }

    public void AdvanceSharedResetAtCpuBoundary()
    {
        // The caller has settled any natural closing strobes at this edge.
        Reset.AdvanceAtCpuCycleBoundary();
        if (!Reset.ResetN.Value)
        {
            Wram.CancelWriteWindow();
            Ciram.CancelWriteWindow();
        }
    }

    private void DrivePpuAndCiramAddressBuses()
    {
        // U2 supplies A0–A7. The cartridge routes the physical CIRAM A10 line.
        PpuMemoryAddress.Value = (ushort)((PpuUpperAddress.Value & 0x3F00) | LatchedPpuLowAddress.Value);
        CiramAddress.Value = (ushort)((PpuMemoryAddress.Value & 0x03FF) | (CiramA10.Value ? 0x0400 : 0));
    }
}
