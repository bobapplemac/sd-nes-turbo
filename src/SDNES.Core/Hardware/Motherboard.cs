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
    private readonly DataBusDriver controllerDataDriver;
    private readonly DataBusDriver cpuDataDriver;
    private readonly DataBusDriver cpuMemoryDataDriver;
    private readonly DataBusDriver ppuAddressDataDriver;
    private readonly DataBusDriver ppuMemoryDataDriver;
    private CpuMemorySelection cpuMemorySelection;

    public ulong MasterTransition { get; private set; }
    public ConsoleReset Reset { get; } = new();

    public DataBus8 CpuData { get; } = new(initialRetainedValue: 0) { SignalId = CpuDataSignalId };
    public bool WramSelected => cpuMemorySelection == CpuMemorySelection.Wram;
    public bool PpuRegistersSelected => cpuMemorySelection == CpuMemorySelection.PpuRegisters;
    public bool ProgramRomSelected => cpuMemorySelection == CpuMemorySelection.ProgramRom;
    public bool NmiN => Ppu.NmiN;

    public DataBus8 PpuAddressData { get; } = new() { SignalId = PpuAddressDataSignalId };
    public bool CiramSelected => SelectsCiram(Ppu.UpperMemoryAddress);
    public byte LatchedPpuLowAddress => unchecked((byte)PpuMemoryAddress);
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
        Cpu = new Rp2A03G(Reset, resetReleaseStartsOnGet);
        Ppu = new Rp2C02G(Reset, ppuStartupOffset);
        cpuDataDriver = CpuData.ConnectDriver();
        cpuMemoryDataDriver = CpuData.ConnectDriver();

        ppuAddressDataDriver = PpuAddressData.ConnectDriver();
        ppuMemoryDataDriver = PpuAddressData.ConnectDriver();
        if (cartridge is not null)
            Cartridge = new NromBoard(cartridge);

        if (controller1Connected)
            Controller1 = new StandardController();
        if (controller2Connected)
            Controller2 = new StandardController();
        controllerDataDriver = CpuData.ConnectDriver();
    }

    public int TransitionsToNextAction => Ppu.MemoryStrobes.LatchAddress && PpuAddressData.ResolutionPending ? 1 :
        Math.Min(Cpu.TransitionsToNextStrobe, Ppu.TransitionsToNextDot);

    internal void AdvanceMasterTime(int transitions) => MasterTransition += (uint)transitions;

    public void StepClockEdge(int transitions = 1, bool? testNmiLevel = null)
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
            retainControllerBits = Cartridge is not null && ProgramRomSelected && Cpu.DmaControllerReadOverlap;
        }
        // The CPU samples the settled level before this transition changes the PPU or reset.
        if (Cpu.SamplesNmiAtPhase(cpuPhase))
            Cpu.SampleNmi(testNmiLevel ?? NmiN);
        Cpu.AdvanceClock(transitions, CpuData, wramDrivingOamRead);
        Ppu.AdvanceClock(transitions, CpuData, PpuAddressData);
        if (Cpu.ExternalTransferCompleted)
            CpuData.RetainCompletedTransfer(retainControllerBits ? controllerDataDriver.DrivenValue : (byte)0,
                retainControllerBits ? controllerDataDriver.KnownMask : (byte)0);

        // /CS can start a PPU register access at the same timestamp as a raster dot.
        // Held OUT0 can reload the controllers between CPU bus strobes.
        bool controllerLoad = ControllerParallelLoad;
        bool restartedRenderingRead = false;
        if (Cpu.PublishCpuBusStrobe(out byte? cpuDataDrive))
        {
            ApplyCpuDataDrive(cpuDataDrive);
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
        if (Ppu.DotBoundary)
        {
            // A held $2002 read only needs a new sprite status drive
            // when the raster can change those bits.
            Ppu.AdvanceDot();
            if (Ppu.RefreshLiveSpriteStatusBits() is byte liveStatus)
            {
                cpuMemoryDataDriver.Drive(liveStatus);
                ResolveCpuDataPins(Cpu.ExternalRead);
            }
        }
        // A CPU /CS release can restart the PPUDATA read strobe between raster dots.
        if (Ppu.DotBoundary || restartedRenderingRead)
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

    internal void PublishCpuBusCycle() => ApplyCpuDataDrive(Cpu.PublishCpuBusCycle());

    private void ApplyCpuDataDrive(byte? dataDrive)
    {
        if (dataDrive is byte data)
            cpuDataDriver.Drive(data);
        else
            cpuDataDriver.Release();
    }

    public void SettleCpuMemoryPins() => SettleCpuMemoryPins(ControllerParallelLoad);

    internal bool SettleCpuMemoryPins(bool controllerLoad) =>
        SettleCpuMemoryPins(Cpu.ExternalAddress, Cpu.ExternalRead, Cpu.M2High, controllerLoad);

    internal bool SettleCpuMemoryPins(ushort address, bool read, bool accessSelected, bool controllerLoad)
    {
        // M2 qualifies all three external ranges, including PPU and WRAM mirrors.
        // PRG is selected on writes as well as reads and can contend with the CPU.
        cpuMemorySelection = !accessSelected ? CpuMemorySelection.None : address switch
        {
            < 0x2000 => CpuMemorySelection.Wram,
            < 0x4000 => CpuMemorySelection.PpuRegisters,
            >= 0x8000 => CpuMemorySelection.ProgramRom,
            _ => CpuMemorySelection.None
        };
        int wramAddress = address & (Ram.Capacity - 1);
        if (WramSelected && !read)
            Wram.HoldWriteWindow(wramAddress);
        else
            Wram.CloseWriteWindow(CpuData);
        var (registerRead, restartedRenderingRead) = Ppu.SettleCpuPort(
            PpuRegistersSelected, address, read, MasterTransition, CpuData);
        if (WramSelected && read)
            cpuMemoryDataDriver.Drive(Wram.ReadPhysicalByte(wramAddress));
        else if (ProgramRomSelected && Cartridge is NromBoard cartridge)
            cpuMemoryDataDriver.Drive(cartridge.ReadMappedProgramByte(address));
        else if (registerRead is byte data)
            cpuMemoryDataDriver.Drive(data);
        else
            cpuMemoryDataDriver.Release();
        SettleControllerPorts(Cpu.ControllerReadPort, controllerLoad);

        ResolveCpuDataPins(read);
        Ppu.LatchSelectedControlWrite(CpuData);
        return restartedRenderingRead;
    }

    internal void SettleControllerPorts(int readPort, bool parallelLoad)
    {
        Controller1?.Update(parallelLoad, readPort == 1);
        Controller2?.Update(parallelLoad, readPort == 2);
        if (readPort != 0)
        {
            // The port inverts its inputs onto D0–D4. Disconnected inputs are raw high.
            StandardController? controller = readPort == 1 ? Controller1 : Controller2;
            byte serialBit = controller is { SerialDataN: false } ? (byte)1 : (byte)0;
            controllerDataDriver.Drive(serialBit, 0x1F);
        }
        else
            controllerDataDriver.Release();
    }

    private void ResolveCpuDataPins(bool read)
    {
        bool nromWriteContention = Cartridge is not null && ProgramRomSelected && !read;
        bool dmaControllerContention = Cpu.DmaControllerReadOverlap &&
            ((Cartridge is not null && ProgramRomSelected) || (WramSelected && Cpu.OamDmaReading));
        CpuData.Resolve(nromWriteContention ? byte.MaxValue : dmaControllerContention ? (byte)0x1F : (byte)0);
    }

    private ulong? ppuOverlapCaptureEdge;
    private bool ppuReadWasActive;

    private bool SelectsCiram(ushort upperAddress) => Cartridge is not null && (upperAddress & 0x2000) != 0;

    internal void PublishPpuMemoryPhase()
    {
        if (Ppu.PublishMemoryPhase() is byte addressOrData)
            ppuAddressDataDriver.Drive(addressOrData);
        else
            ppuAddressDataDriver.Release();
        SettlePpuMemoryPins();
    }

    public void SettlePpuMemoryPins() => SettlePpuMemoryPins(Ppu.UpperMemoryAddress, Ppu.MemoryStrobes);

    internal void SettlePpuMemoryPins(ushort upperAddress, PpuMemoryStrobes strobes)
    {
        bool ciramSelected = SelectsCiram(upperAddress);
        bool readWasAlreadyDrivingData = ppuReadWasActive;
        ppuReadWasActive = strobes.Read;
        if (strobes.LatchAddress && !strobes.Read)
        {
            // Close any write on the old settled AD byte before capturing the new address.
            SettlePpuDataDrive(ciramSelected, strobes);
            CapturePpuLowAddress(upperAddress);
            return;
        }

        if (strobes.LatchAddress && Ppu.DotBoundary && ppuOverlapCaptureEdge != MasterTransition)
        {
            // A newly asserted read drives AD using the old low address before capture.
            if (!readWasAlreadyDrivingData)
            {
                UpdatePpuUpperAddress(upperAddress);
                SettlePpuDataDrive(ciramSelected, strobes);
            }
            CapturePpuLowAddress(upperAddress);
            ppuOverlapCaptureEdge = MasterTransition;
        }
        else
        {
            UpdatePpuUpperAddress(upperAddress);
        }
        SettlePpuDataDrive(ciramSelected, strobes);
    }

    private void SettlePpuDataDrive(bool ciramSelected, PpuMemoryStrobes strobes)
    {
        if (ciramSelected && strobes.Write)
            Ciram.HoldWriteWindow(CiramAddress);
        else
            Ciram.CloseWriteWindow(PpuAddressData);
        // NROM selects either CIRAM or CHR ROM from A13. Their drives cannot overlap.
        if (ciramSelected && !strobes.Write && strobes.Read)
            ppuMemoryDataDriver.Drive(Ciram.ReadPhysicalByte(CiramAddress));
        else if (strobes.Read && !ciramSelected && Cartridge is NromBoard cartridge)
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

    private void CapturePpuLowAddress(ushort upperAddress)
    {
        if (PpuAddressData.KnownMask != byte.MaxValue)
            throw new UndefinedHardwareSampleException("U2 PPU low address", null, PpuAddressData.ReadFaultSample());
        PpuMemoryAddress = (ushort)(upperAddress | PpuAddressData.Value);
    }

    private void UpdatePpuUpperAddress(ushort upperAddress) =>
        PpuMemoryAddress = (ushort)(upperAddress | (PpuMemoryAddress & 0xFF));
}
