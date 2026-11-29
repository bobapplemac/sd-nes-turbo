using SDNES.Hardware.Cpu;
using SDNES.Hardware.Ppu;
using SDNES.Cartridges;

namespace SDNES.Hardware;

internal sealed class Motherboard
{
    private enum CpuMemorySelection
    {
        None,
        Wram,
        PpuRegisters,
        ProgramRom
    }

    internal const string CpuDataSignalId = "Board.CpuData";
    internal const string PpuAddressDataSignalId = "Rp2C02G.AddressData";
    private readonly DataBusDriver controller1DataDriver;
    private readonly DataBusDriver controller2DataDriver;
    private readonly DataBusDriver wramDataDriver;
    private readonly DataBusDriver ppuMemoryDataDriver;
    private CpuMemorySelection cpuMemorySelection;

    public ulong MasterTransition { get; private set; }
    public ConsoleReset Reset { get; } = new();

    public AddressBus16 CpuAddress { get; } = new();
    public DataBus8 CpuData { get; } = new(initialRetainedValue: 0) { SignalId = CpuDataSignalId };
    public Signal CpuRead { get; } = new() { Value = true };
    public bool WramSelected => cpuMemorySelection == CpuMemorySelection.Wram;
    public bool PpuRegistersSelected => cpuMemorySelection == CpuMemorySelection.PpuRegisters;
    public bool ProgramRomSelected => cpuMemorySelection == CpuMemorySelection.ProgramRom;
    public bool NmiN => Ppu.NmiN;
    public Signal ControllerRead1N { get; } = new() { Value = true };
    public Signal ControllerRead2N { get; } = new() { Value = true };

    public DataBus8 PpuAddressData { get; } = new() { SignalId = PpuAddressDataSignalId };
    public Signal PpuAle { get; } = new();
    public Signal PpuReadN { get; } = new() { Value = true };
    public Signal PpuWriteN { get; } = new() { Value = true };
    public bool CiramSelected => SelectsCiram(Ppu.UpperMemoryAddress);
    public byte LatchedPpuLowAddress { get; private set; }
    public ushort CiramAddress => Cartridge?.MapNametableAddress(PpuMemoryAddress) ?? (ushort)(PpuMemoryAddress & 0x03FF);
    public ushort PpuMemoryAddress { get; private set; }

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
        Cpu = new Rp2A03G(Reset, CpuAddress,
            CpuData, CpuRead, ControllerRead1N, ControllerRead2N,
            resetReleaseStartsOnGet);
        Ppu = new Rp2C02G(Reset, CpuData, PpuAddressData, PpuAle, PpuReadN, PpuWriteN, ppuStartupOffset);
        wramDataDriver = CpuData.ConnectDriver();

        ppuMemoryDataDriver = PpuAddressData.ConnectDriver();
        if (cartridge is not null)
            Cartridge = new NromBoard(cartridge, CpuData);

        if (controller1Connected)
            Controller1 = new StandardController();
        if (controller2Connected)
            Controller2 = new StandardController();
        controller1DataDriver = CpuData.ConnectDriver();
        controller2DataDriver = CpuData.ConnectDriver();
    }

    public int TransitionsToNextAction => PpuAle.Value && PpuAddressData.ResolutionPending ? 1 :
        Math.Min(Cpu.TransitionsToNextStrobe, Ppu.TransitionsToNextDot);

    internal void AdvanceMasterTime(int transitions) => MasterTransition += (uint)transitions;

    public void StepClockEdge(int transitions = 1, bool? testNmiLevel = null)
    {
        AdvanceMasterTime(transitions);
        bool wramDrivingOamRead = false;
        DataBusDriver? selectedControllerData = null;
        int cpuPhase = Cpu.CpuCyclePhase + transitions;
        if (cpuPhase == Rp2A03G.MasterTransitionsPerCpuCycle)
        {
            // These selects still describe the closing cycle. Only qualified
            // controller bits can override the data retained at its close.
            wramDrivingOamRead = WramSelected && Cpu.OamDmaReading;
            if (Cartridge is not null && ProgramRomSelected && Cpu.DmaControllerReadOverlap)
                selectedControllerData = ControllerRead1N.Value ? controller2DataDriver : controller1DataDriver;
        }
        // The CPU samples the settled level before this transition changes the PPU or reset.
        if (Cpu.SamplesNmiAtPhase(cpuPhase))
            Cpu.SampleNmi(testNmiLevel ?? NmiN);
        Cpu.AdvanceClock(transitions, wramDrivingOamRead);
        Ppu.AdvanceClock(transitions);
        if (Cpu.ExternalTransferCompleted)
            CpuData.RetainCompletedTransfer(selectedControllerData?.DrivenValue ?? 0, selectedControllerData?.KnownMask ?? 0);

        // /CS can start a PPU register access at the same timestamp as a raster dot.
        // Held OUT0 can reload the controllers between CPU bus strobes.
        bool cpuPinsChanged = Cpu.DriveCpuBusPinsForCurrentPhase();
        bool controllerLoad = ControllerParallelLoad;
        if (cpuPinsChanged || controllerLoad)
            SettleCpuMemoryPins(controllerLoad);
        else
            Ppu.AdvanceCpuPortTime(MasterTransition);
        if (Ppu.DotBoundary)
        {
            // A held $2002 read only needs a new sprite status drive
            // when the raster can change those bits.
            Ppu.AdvanceDot();
            if (Ppu.DriveLiveSpriteStatusBits())
                ResolveCpuDataPins();
        }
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

        if (Cpu.CpuCycleBoundary && AdvanceSharedResetAtCpuBoundary())
        {
            Cpu.ApplyResetLineChange();
            Ppu.ApplyResetLineChange();
            Cpu.DriveCpuBusPins();
            SettleCpuMemoryPins();
            Ppu.DriveMemoryPins();
            SettlePpuMemoryPins();
        }
    }

    private bool ControllerParallelLoad => (Cpu.ControllerOutputs & 1) != 0;

    public void SettleCpuMemoryPins() => SettleCpuMemoryPins(ControllerParallelLoad);

    internal void SettleCpuMemoryPins(bool controllerLoad) => SettleCpuMemoryPins(Cpu.M2High, controllerLoad);

    internal void SettleCpuMemoryPins(bool accessSelected, bool controllerLoad)
    {
        // M2 qualifies all three external ranges, including PPU and WRAM mirrors.
        // PRG is selected on writes as well as reads and can contend with the CPU.
        ushort address = CpuAddress.Value;
        cpuMemorySelection = !accessSelected ? CpuMemorySelection.None : address switch
        {
            < 0x2000 => CpuMemorySelection.Wram,
            < 0x4000 => CpuMemorySelection.PpuRegisters,
            >= 0x8000 => CpuMemorySelection.ProgramRom,
            _ => CpuMemorySelection.None
        };
        bool read = CpuRead.Value;
        int wramAddress = address & (Ram.Capacity - 1);
        Wram.UpdateWriteWindow(wramAddress, WramSelected && !read, CpuData);
        if (WramSelected && read)
            wramDataDriver.Drive(Wram.ReadPhysicalByte(wramAddress));
        else
            wramDataDriver.Release();
        Ppu.SettleCpuPort(PpuRegistersSelected, address, read, MasterTransition);
        Cartridge?.DriveProgramData(address, ProgramRomSelected);
        SettleControllerPort(Controller1, controller1DataDriver, controllerLoad, !ControllerRead1N.Value);
        SettleControllerPort(Controller2, controller2DataDriver, controllerLoad, !ControllerRead2N.Value);

        ResolveCpuDataPins();
        Ppu.LatchSelectedControlWrite();
    }

    private static void SettleControllerPort(StandardController? controller, DataBusDriver data,
        bool parallelLoad, bool selected)
    {
        controller?.Update(parallelLoad, selected);
        if (selected)
        {
            // The port inverts its inputs onto D0–D4. Disconnected inputs are raw high.
            byte serialBit = controller is { SerialDataN: false } ? (byte)1 : (byte)0;
            data.Drive(serialBit, 0x1F);
        }
        else
            data.Release();
    }

    private void ResolveCpuDataPins()
    {
        bool nromWriteContention = Cartridge is not null && ProgramRomSelected && !CpuRead.Value;
        bool dmaControllerContention = Cpu.DmaControllerReadOverlap &&
            ((Cartridge is not null && ProgramRomSelected) || (WramSelected && Cpu.OamDmaReading));
        CpuData.Resolve(nromWriteContention ? byte.MaxValue : dmaControllerContention ? (byte)0x1F : (byte)0);
    }

    private ulong? ppuOverlapCaptureEdge;
    private bool ppuReadWasActive;

    private bool SelectsCiram(ushort upperAddress) => Cartridge is not null && (upperAddress & 0x2000) != 0;

    public void SettlePpuMemoryPins() => SettlePpuMemoryPins(Ppu.UpperMemoryAddress);

    internal void SettlePpuMemoryPins(ushort upperAddress)
    {
        bool ciramSelected = SelectsCiram(upperAddress);
        bool readWasAlreadyDrivingData = ppuReadWasActive;
        ppuReadWasActive = !PpuReadN.Value;
        if (PpuAle.Value && !PpuReadN.Value)
        {
            if (ppuOverlapCaptureEdge != MasterTransition && Ppu.DotBoundary)
            {
                // A newly asserted /RD drives AD from the old latched address before
                // capturing the low address. An active /RD has settled that drive.
                if (!readWasAlreadyDrivingData)
                    SettlePpuDataDriveAtLatchedAddress(upperAddress, ciramSelected);
                CapturePpuLowAddress();
                ppuOverlapCaptureEdge = MasterTransition;
            }

            SettlePpuDataDriveAtLatchedAddress(upperAddress, ciramSelected);
            return;
        }

        if (PpuAle.Value)
        {
            // A new address phase releases the previous memory drive. A closing write
            // still needs the old settled AD value before the address replaces it.
            SettlePpuDataDrive(ciramSelected);
            CapturePpuLowAddress();
            UpdatePpuMemoryAddress(upperAddress);
            return;
        }

        SettlePpuDataDriveAtLatchedAddress(upperAddress, ciramSelected);
    }

    private void SettlePpuDataDriveAtLatchedAddress(ushort upperAddress, bool ciramSelected)
    {
        UpdatePpuMemoryAddress(upperAddress);
        SettlePpuDataDrive(ciramSelected);
    }

    private void SettlePpuDataDrive(bool ciramSelected)
    {
        int address = ciramSelected ? CiramAddress : 0;
        bool reading = !PpuReadN.Value;
        bool writing = !PpuWriteN.Value;
        Ciram.UpdateWriteWindow(address, ciramSelected && writing, PpuAddressData);
        // NROM selects either CIRAM or CHR ROM from A13. Their drives cannot overlap.
        if (ciramSelected && !writing && reading)
            ppuMemoryDataDriver.Drive(Ciram.ReadPhysicalByte(address));
        else if (reading && !ciramSelected && Cartridge is NromBoard cartridge)
            ppuMemoryDataDriver.Drive(cartridge.ReadPatternByte(PpuMemoryAddress));
        else
            ppuMemoryDataDriver.Release();
        PpuAddressData.Resolve();
    }

    public bool AdvanceSharedResetAtCpuBoundary()
    {
        // The caller has settled any natural closing strobes at this edge.
        if (!Reset.AdvanceAtCpuCycleBoundary())
            return false;

        if (!Reset.Released)
        {
            Wram.CancelWriteWindow();
            Ciram.CancelWriteWindow();
        }
        return true;
    }

    private void CapturePpuLowAddress()
    {
        if (PpuAddressData.KnownMask != byte.MaxValue)
            throw new UndefinedHardwareSampleException("U2 PPU low address", null, PpuAddressData.ReadFaultSample());
        LatchedPpuLowAddress = PpuAddressData.Value;
    }

    private void UpdatePpuMemoryAddress(ushort upperAddress) =>
        PpuMemoryAddress = (ushort)(upperAddress | LatchedPpuLowAddress);
}
