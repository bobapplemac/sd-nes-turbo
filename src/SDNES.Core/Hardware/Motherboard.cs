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
    private CpuMemorySelection cpuMemorySelection;
    private bool mmc3CpuDriving;

    public ulong MasterTransition { get; private set; }
    public ConsoleReset Reset { get; } = new();

    public DataBus8 CpuData { get; } = new(initialRetainedValue: 0) { SignalId = CpuDataSignalId };
    public bool WramSelected => cpuMemorySelection == CpuMemorySelection.Wram;
    public bool PpuRegistersSelected => cpuMemorySelection == CpuMemorySelection.PpuRegisters;
    public bool ProgramRomSelected => cpuMemorySelection == CpuMemorySelection.ProgramRom;
    public bool NmiN => Ppu.NmiN;
    public bool CartridgeIrqN => Mmc3?.IrqN ?? true;

    public DataBus8 PpuAddressData { get; } = new() { SignalId = PpuAddressDataSignalId };
    public bool CiramSelected => CartridgeInserted && (Ppu.UpperMemoryAddress & 0x2000) != 0;
    public byte LatchedPpuLowAddress => unchecked((byte)PpuMemoryAddress);
    public ushort CiramAddress => Mmc3?.MapNametableAddress(PpuMemoryAddress) ?? Mmc1?.MapNametableAddress(PpuMemoryAddress) ?? Cartridge?.MapNametableAddress(PpuMemoryAddress) ?? (ushort)(PpuMemoryAddress & 0x03FF);
    public ushort PpuMemoryAddress { get; private set; }

    public Ram Wram { get; } = new();
    public Ram Ciram { get; } = new();
    public Rp2A03G Cpu { get; }
    public Rp2C02G Ppu { get; }
    public NromBoard? Cartridge { get; }
    public Mmc1Board? Mmc1 { get; }
    public Mmc3Board? Mmc3 { get; }
    private bool CartridgeInserted => Cartridge is not null || Mmc1 is not null || Mmc3 is not null;
    public StandardController? Controller1 { get; }
    public StandardController? Controller2 { get; }

    public Motherboard(
        CartridgeImage? cartridge = null,
        bool controller1Connected = true,
        bool controller2Connected = true,
        int ppuStartupOffset = 0,
        bool resetReleaseStartsOnGet = true)
    {
        Cpu = new Rp2A03G(Reset, resetReleaseStartsOnGet);
        Ppu = new Rp2C02G(Reset, ppuStartupOffset);
        if (cartridge is NromCartridge nrom)
            Cartridge = new NromBoard(nrom);
        else if (cartridge is Mmc1Cartridge mmc1)
            Mmc1 = new Mmc1Board(mmc1);
        else if (cartridge is Mmc3Cartridge mmc3)
            Mmc3 = new Mmc3Board(mmc3);

        if (controller1Connected)
            Controller1 = new StandardController();
        if (controller2Connected)
            Controller2 = new StandardController();
    }

    public int TransitionsToNextAction => Ppu.MemoryStrobes.LatchAddress && PpuAddressData.ResolutionPending ? 1 :
        Math.Min(Cpu.TransitionsToNextStrobe, Ppu.TransitionsToNextDot);

    internal void AdvanceMasterTime(int transitions) => MasterTransition += (uint)transitions;

    // Advance by up to the distance to the next scheduled action.
    public void AdvanceClockBy(int transitions = 1, bool? testNmiLevel = null)
    {
        AdvanceMasterTime(transitions);
        bool wramDrivingOamRead = false;
        bool retainControllerBits = false;
        int cpuPhase = Cpu.CpuCyclePhase + transitions;
        if (cpuPhase == Rp2A03G.MasterTransitionsPerCpuCycle)
        {
            // These selects still describe the closing cycle. Only qualified
            // controller bits can override the data retained at its close.
            wramDrivingOamRead = WramSelected && Cpu.OamDmaReading;
            retainControllerBits = (((Cartridge is not null || Mmc1 is not null) && ProgramRomSelected) || mmc3CpuDriving)
                && Cpu.DmaControllerReadOverlap;
        }
        // The CPU samples the settled level before this transition changes the PPU or reset.
        if (Cpu.SamplesNmiAtPhase(cpuPhase))
            Cpu.SampleNmi(testNmiLevel ?? NmiN);
        bool externalTransferCompleted = Cpu.AdvanceClockToPhase(cpuPhase, CpuData, wramDrivingOamRead, CartridgeIrqN);
        Ppu.AdvanceClock(transitions, CpuData, PpuAddressData);
        if (externalTransferCompleted)
            CpuData.RetainCompletedTransfer(retainControllerBits);

        // /CS can start a PPU register access at the same timestamp as a raster dot.
        // Held OUT0 can reload the controllers between CPU bus strobes.
        bool controllerLoad = ControllerParallelLoad;
        bool restartedRenderingRead = false;
        if (Cpu.TryPublishCpuStrobe(out byte? cpuDataDrive))
        {
            CpuData.SetChipDrive(cpuDataDrive);
            restartedRenderingRead = SettleCpuMemoryPins(controllerLoad);
        }
        else
        {
            Ppu.AdvanceCpuPortTime(MasterTransition);
            if (controllerLoad)
            {
                SettleControllerPorts(Cpu.ControllerReadPort, parallelLoad: true);
                ResolveCpuDataPins(Cpu.ExternalRead);
            }
        }
        bool ppuDotBoundary = Ppu.DotBoundary;
        if (ppuDotBoundary && Ppu.AdvanceDot() is byte liveStatus)
        {
            CpuData.SetExternalDrive(liveStatus);
            ResolveCpuDataPins(Cpu.ExternalRead);
        }
        // A CPU /CS release can restart the PPUDATA read strobe between raster dots.
        if (ppuDotBoundary || restartedRenderingRead)
            PublishPpuMemoryPhase();
        else if (Ppu.MemoryStrobes.LatchAddress && PpuAddressData.ResolutionPending)
        {
            // The transparent latch still follows any change to AD while ALE is held.
            SettlePpuMemoryPins();
        }

        if (Cpu.CpuCycleBoundary && AdvanceSharedResetAtCpuBoundary())
        {
            Cpu.ApplyResetLineChange();
            Ppu.ApplyResetLineChange();
            PublishCpuBusCycle();
            SettleCpuMemoryPins();
            PublishPpuMemoryPhase();
        }
    }

    private bool ControllerParallelLoad => (Cpu.ControllerOutputs & 1) != 0;

    internal void PublishCpuBusCycle() => CpuData.SetChipDrive(Cpu.PublishCpuBusCycle());

    public void SettleCpuMemoryPins() => SettleCpuMemoryPins(ControllerParallelLoad);

    internal bool SettleCpuMemoryPins(bool controllerLoad) =>
        SettleCpuMemoryPins(Cpu.ExternalAddress, Cpu.ExternalRead, Cpu.M2High, controllerLoad);

    internal bool SettleCpuMemoryPins(ushort address, bool read, bool accessSelected, bool controllerLoad)
    {
        // M2 qualifies all three external ranges, including PPU and WRAM mirrors.
        // NROM drives PRG on writes as well as reads. MMC1 drives it only on reads.
        cpuMemorySelection = !accessSelected ? CpuMemorySelection.None : address switch
        {
            < 0x2000 => CpuMemorySelection.Wram,
            < 0x4000 => CpuMemorySelection.PpuRegisters,
            >= 0x8000 => CpuMemorySelection.ProgramRom,
            _ => CpuMemorySelection.None
        };
        if (WramSelected && !read)
            Wram.HoldWriteWindow(address & (Ram.Capacity - 1));
        else
            CloseRamWrite(Wram, CpuData);
        var (registerRead, restartedRenderingRead) = Ppu.SettleCpuPort(
            PpuRegistersSelected, address, read, MasterTransition, CpuData);
        byte? mappedData = Mmc1?.SettleCpuPins(address, accessSelected, read, MasterTransition, CpuData);
        byte? mmc3Data = Mmc3?.SettleCpuPins(address, accessSelected, read, CpuData);
        mmc3CpuDriving = mmc3Data.HasValue;
        mappedData ??= mmc3Data;
        byte? externalData = registerRead ?? mappedData;
        if (WramSelected && read)
            externalData = Wram.ReadPhysicalByte(address & (Ram.Capacity - 1));
        else if (ProgramRomSelected)
            externalData = Cartridge?.ReadMappedProgramByte(address) ?? mappedData;
        CpuData.SetExternalDrive(externalData);
        SettleControllerPorts(Cpu.ControllerReadPort, controllerLoad);

        ResolveCpuDataPins(read);
        Ppu.LatchSelectedControlWrite(CpuData);
        return restartedRenderingRead;
    }

    internal void SettleControllerPorts(int readPort, bool parallelLoad)
    {
        Controller1?.ApplyPortLevels(parallelLoad, readPort == 1);
        Controller2?.ApplyPortLevels(parallelLoad, readPort == 2);
        if (readPort != 0)
        {
            // The port inverts its inputs onto D0–D4. Disconnected inputs are raw high.
            StandardController? controller = readPort == 1 ? Controller1 : Controller2;
            CpuData.SetControllerDrive(controller is { SerialDataN: false });
        }
        else
            CpuData.SetControllerDrive(null);
    }

    private void ResolveCpuDataPins(bool read)
    {
        bool nromWriteContention = Cartridge is not null && ProgramRomSelected && !read;
        bool dmaControllerContention = Cpu.DmaControllerReadOverlap &&
            (((Cartridge is not null || Mmc1 is not null) && ProgramRomSelected) || mmc3CpuDriving || (WramSelected && Cpu.OamDmaReading));
        CpuData.Resolve(nromWriteContention ? byte.MaxValue : dmaControllerContention ? DataBus8.ControllerDriveMask : (byte)0);
    }

    private ulong? ppuOverlapCaptureEdge;
    private bool ppuMemoryReadWasActive;

    internal void PublishPpuMemoryPhase()
    {
        PpuAddressData.SetChipDrive(Ppu.PublishMemoryPhase());
        SettlePpuMemoryPins();
    }

    public void SettlePpuMemoryPins() => SettlePpuMemoryPins(Ppu.UpperMemoryAddress, Ppu.MemoryStrobes);

    internal void SettlePpuMemoryPins(ushort upperAddress, PpuMemoryStrobes strobes)
    {
        Mmc3?.SetPpuAddress(upperAddress);
        bool readWasAlreadyDrivingData = ppuMemoryReadWasActive;
        ppuMemoryReadWasActive = strobes.Read;
        if (strobes.LatchAddress && !strobes.Read)
        {
            // Close any write on the old settled AD byte before capturing the new address.
            SettlePpuDataDrive(upperAddress, strobes);
            CapturePpuLowAddress(upperAddress);
            return;
        }

        if (strobes.LatchAddress && Ppu.DotBoundary && ppuOverlapCaptureEdge != MasterTransition)
        {
            // A newly asserted read drives AD using the old low address before capture.
            if (!readWasAlreadyDrivingData)
            {
                UpdatePpuUpperAddress(upperAddress);
                SettlePpuDataDrive(upperAddress, strobes);
            }
            CapturePpuLowAddress(upperAddress);
            ppuOverlapCaptureEdge = MasterTransition;
        }
        else
        {
            UpdatePpuUpperAddress(upperAddress);
        }
        SettlePpuDataDrive(upperAddress, strobes);
    }

    private void SettlePpuDataDrive(ushort upperAddress, PpuMemoryStrobes strobes)
    {
        // The cartridge selects either CIRAM or CHR ROM from the current A13 level.
        bool ciramSelected = CartridgeInserted && (upperAddress & 0x2000) != 0;
        byte? readData = null;
        byte? mmc3Data = Mmc3?.SettleChrPins(PpuMemoryAddress, !ciramSelected, strobes.Read, strobes.Write, PpuAddressData);
        if (strobes.Write && ciramSelected)
            Ciram.HoldWriteWindow(CiramAddress);
        else
        {
            CloseRamWrite(Ciram, PpuAddressData);
            if (strobes.Read)
                readData = ciramSelected
                    ? Ciram.ReadPhysicalByte(CiramAddress)
                    : mmc3Data ?? Mmc1?.ReadPatternByte(PpuMemoryAddress) ?? Cartridge?.ReadPatternByte(PpuMemoryAddress);
        }
        PpuAddressData.SetExternalDrive(readData);
        PpuAddressData.Resolve();
    }

    private static void CloseRamWrite(Ram ram, DataBus8 previousData)
    {
        if (!ram.TryCloseWriteWindow(out int address))
            return;
        // Consume the closing window even when the previous bus sample faults.
        if (previousData.KnownMask != byte.MaxValue)
            throw new UndefinedSramWriteException(address, previousData.ReadFaultSample());
        ram.WritePhysicalByte(address, previousData.Value);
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
            Mmc1?.CancelWriteWindow();
            Mmc3?.CancelWriteWindows();
        }
        return true;
    }

    private void CapturePpuLowAddress(ushort upperAddress)
    {
        if (PpuAddressData.KnownMask != byte.MaxValue)
            throw new UndefinedHardwareSampleException("U2 PPU low address", null, PpuAddressData.ReadFaultSample());
        PpuMemoryAddress = (ushort)(upperAddress | PpuAddressData.Value);
    }

    private void UpdatePpuUpperAddress(ushort upperAddress) =>
        PpuMemoryAddress = (ushort)(upperAddress | (PpuMemoryAddress & 0xFF));
}
