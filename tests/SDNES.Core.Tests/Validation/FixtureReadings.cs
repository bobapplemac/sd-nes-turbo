using SDNES.Hardware;

namespace SDNES.Observation;

internal static class FixtureReadings
{
    private readonly record struct SignalSource(SignalDescription Description, Func<Motherboard, SignalReading> Read);

    private static readonly SignalSource[] Sources =
    [
        Address("Board.CpuAddress", 16, board => board.Cpu.ExternalAddress),
        Bus(Motherboard.CpuDataSignalId, board => board.CpuData),
        new(new SignalDescription("Board.CpuBusValid", 1),
            board => new SignalReading(board.Reset.Released ? 1U : 0U, 1, 1, 0)),
        new(new SignalDescription("Board.WramChipEnableN", 1),
            board => new SignalReading(board.WramSelected ? 0U : 1U, 1, 1, 0)),
        new(new SignalDescription("Board.CartridgeRomSelectN", 1),
            board => new SignalReading(board.ProgramRomSelected ? 0U : 1U, 1, 1, 0)),
        new(new SignalDescription("Nrom.ChrChipEnableN", 1),
            board => board.Cartridge is null ? default : new SignalReading(board.CiramSelected ? 1U : 0U, 1, 1, 0)),
        new(new SignalDescription("Board.CiramChipEnableN", 1),
            board => new SignalReading(board.CiramSelected ? 0U : 1U, 1, 1, 0)),
        Address("Board.CiramAddress", 11, board => board.CiramAddress),
        Address("Board.LatchedPpuLowAddress", 8, board => board.LatchedPpuLowAddress),
        new(new SignalDescription("Rp2A03G.M2", 1),
            board => board.Reset.Released
                ? new SignalReading(board.Cpu.M2High ? 1U : 0U, 1, 1, 0)
                : default),
        new(new SignalDescription("Rp2A03G.Read", 1),
            board => new SignalReading(board.Cpu.ExternalRead ? 1U : 0U, 1, 1, 0)),
        new(new SignalDescription("Rp2A03G.NmiN", 1),
            board => new SignalReading(board.NmiN ? 1U : 0U, 1, 1, 0)),
        new(new SignalDescription("Rp2A03G.ControllerRead1N", 1),
            board => new SignalReading(board.Cpu.ControllerReadPort == 1 ? 0U : 1U, 1, 1, 0)),
        new(new SignalDescription("Rp2A03G.ControllerRead2N", 1),
            board => new SignalReading(board.Cpu.ControllerReadPort == 2 ? 0U : 1U, 1, 1, 0)),
        ControllerSerial("Board.ControllerSerial1N", board => board.Controller1),
        ControllerSerial("Board.ControllerSerial2N", board => board.Controller2),
        ControllerShiftRegister("Controller1.ShiftRegister", board => board.Controller1),
        ControllerShiftRegister("Controller2.ShiftRegister", board => board.Controller2),
        Counter("Rp2A03G.CoreReadHeld", 1, board => board.Cpu.CoreReadHeld ? 1U : 0U),
        Counter("Rp2A03G.OamDmaReading", 1, board => board.Cpu.OamDmaReading ? 1U : 0U),
        Counter("Rp2A03G.OamDmaWriting", 1, board => board.Cpu.OamDmaWriting ? 1U : 0U),
        Counter("Rp2A03G.DmcDmaReading", 1, board => board.Cpu.DmcDmaReading ? 1U : 0U),
        Counter("Rp2A03G.OamDmaSourcePage", 8, board => board.Cpu.OamDmaSourcePage),
        new(new SignalDescription("Rp2A03G.OamDmaSourceOffset", 8),
            board => board.Cpu.OamDmaSourceOffset is byte offset ? new SignalReading(offset, 0, 0xFF, 0) : default),
        new(new SignalDescription("Rp2A03G.OamDmaBufferedByte", 8),
            board => board.Cpu.OamDmaBufferedByte is byte data ? new SignalReading(data, 0, 0xFF, 0) : default),
        Counter("Rp2A03G.DmcSampleGetPending", 1, board => board.Cpu.DmcSampleGetPending ? 1U : 0U),
        Counter("Rp2A03G.CoreBusAddress", 16, board => board.Cpu.Core.BusAddress),
        Counter("Rp2A03G.CoreOpcodeFetchPending", 1, board => board.Cpu.Core.OpcodeFetchPending ? 1U : 0U),
        new(new SignalDescription("Rp2A03G.CoreComputedEffectiveAddress", 16),
            board => board.Cpu.Core.ComputedEffectiveAddress is ushort address
                ? new SignalReading(address, 0, 0xFFFF, 0) : default),
        new(new SignalDescription("Rp2A03G.CorePreparedWriteData", 8),
            board => !board.Cpu.Core.BusRead ? new SignalReading(board.Cpu.Core.BusWriteData, 0, 0xFF, 0) : default),
        new(new SignalDescription("Rp2A03G.CoreReadModifyWriteOriginalOperand", 8),
            board => board.Cpu.Core.ReadModifyWriteOriginalOperand is byte operand
                ? new SignalReading(operand, 0, 0xFF, 0) : default),
        Counter("Rp2A03G.A", 8, board => board.Cpu.Core.A),
        Counter("Rp2A03G.PC", 16, board => board.Cpu.Core.ProgramCounter),
        Counter("Rp2A03G.P", 8, board => board.Cpu.Core.ProcessorStatus),
        Counter("Rp2A03G.NmiEdgePending", 1, board => board.Cpu.Core.NmiEdgePending ? 1U : 0U),
        Counter("Rp2A03G.IrqLevelSampled", 1, board => board.Cpu.Core.IrqLevelSampled ? 1U : 0U),
        Counter("Rp2A03G.NmiAccepted", 1, board => board.Cpu.Core.NmiAccepted ? 1U : 0U),
        Counter("Rp2A03G.IrqAccepted", 1, board => board.Cpu.Core.IrqAccepted ? 1U : 0U),
        new(new SignalDescription("Rp2A03G.SelectedInterruptVector", 16),
            board => board.Cpu.Core.SelectedInterruptVector is ushort vector
                ? new SignalReading(vector, 0, 0xFFFF, 0) : default),
        Bus(Motherboard.PpuAddressDataSignalId, board => board.PpuAddressData),
        Address("Rp2C02G.A8ToA13", 6, board => board.Ppu.UpperMemoryAddress, firstBit: 8),
        Address("Rp2C02G.MemoryAddress", 14, board => board.PpuMemoryAddress),
        new(new SignalDescription("Rp2C02G.ALE", 1),
            board => new SignalReading(board.Ppu.MemoryStrobes.LatchAddress ? 1U : 0U, 1, 1, 0)),
        new(new SignalDescription("Rp2C02G.ReadN", 1),
            board => new SignalReading(board.Ppu.MemoryStrobes.Read ? 0U : 1U, 1, 1, 0)),
        new(new SignalDescription("Rp2C02G.WriteN", 1),
            board => new SignalReading(board.Ppu.MemoryStrobes.Write ? 0U : 1U, 1, 1, 0)),
        Counter("Rp2C02G.PPUMASK", 8, board => board.Ppu.Mask),
        Counter("Rp2C02G.OamDataLatch", 8, board => board.Ppu.OamDataLatch),
        Counter("Rp2C02G.SecondaryOamEvaluationWriteIndex", 6, board => (uint)board.Ppu.SecondaryOamEvaluationWriteIndex),
        Counter("Rp2C02G.SpriteEvaluationStartAddress", 8, board => board.Ppu.SpriteEvaluationStartAddress),
        Counter("Rp2C02G.SpriteCopyBytesRemaining", 2, board => (uint)board.Ppu.SpriteCopyBytesRemaining),
        Counter("Rp2C02G.PrimaryOamScanWrapped", 1, board => board.Ppu.PrimaryOamScanWrapped ? 1U : 0U),
        Counter("Rp2C02G.SpriteOverflowCopyBytesRemaining", 2, board => (uint)board.Ppu.SpriteOverflowCopyBytesRemaining),
        Counter("Rp2C02G.SpriteOverflowCandidateFound", 1, board => board.Ppu.SpriteOverflowCandidateFound ? 1U : 0U),
        Counter("Rp2C02G.SpriteFetchSlot", 3, board => (uint)board.Ppu.SpriteFetchSlot),
        Counter("Rp2C02G.SpriteFetchY", 8, board => board.Ppu.SpriteFetchY),
        Counter("Rp2C02G.SpriteFetchTile", 8, board => board.Ppu.SpriteFetchTile),
        Counter("Rp2C02G.SpriteOutput0.Active", 1, board => board.Ppu.ReadSpriteOutputRegisters(0).Active ? 1U : 0U),
        Counter("Rp2C02G.SpriteOutput0.SpriteZero", 1, board => board.Ppu.ReadSpriteOutputRegisters(0).SpriteZero ? 1U : 0U),
        Counter("Rp2C02G.SpriteOutput0.XCounter", 8, board => board.Ppu.ReadSpriteOutputRegisters(0).XCounter),
        Counter("Rp2C02G.SpriteOutput0.Attributes", 8, board => board.Ppu.ReadSpriteOutputRegisters(0).Attributes),
        Counter("Rp2C02G.SpriteOutput0.PatternLow", 8, board => board.Ppu.ReadSpriteOutputRegisters(0).PatternLow),
        Counter("Rp2C02G.SpriteOutput0.PatternHigh", 8, board => board.Ppu.ReadSpriteOutputRegisters(0).PatternHigh),
        Counter("Rp2C02G.SpriteOutput1.SpriteZero", 1, board => board.Ppu.ReadSpriteOutputRegisters(1).SpriteZero ? 1U : 0U),
        Counter("Rp2C02G.SpriteOutput1.PatternLow", 8, board => board.Ppu.ReadSpriteOutputRegisters(1).PatternLow),
        Counter("Rp2C02G.v", 15, board => board.Ppu.CurrentVramAddress),
        Counter("Rp2C02G.SecondScrollWrite", 1, board => board.Ppu.SecondScrollWrite ? 1U : 0U),
        Counter("Rp2C02G.VramReadBuffer", 8, board => board.Ppu.VramReadBuffer),
        Counter("Rp2C02G.CpuIoLatchValue", 8, board => board.Ppu.CpuIoLatchValue),
        Counter("Rp2C02G.BackgroundPatternLow", 16, board => board.Ppu.BackgroundPatternLow),
        Counter("Rp2C02G.BackgroundPatternHigh", 16, board => board.Ppu.BackgroundPatternHigh),
        Counter("Rp2C02G.BackgroundAttributeLow", 16, board => board.Ppu.BackgroundAttributeLow),
        Counter("Rp2C02G.BackgroundAttributeHigh", 16, board => board.Ppu.BackgroundAttributeHigh),
        Counter("Rp2C02G.FetchedTileIndex", 8, board => board.Ppu.FetchedTileIndex),
        Counter("Rp2C02G.FetchedAttributePalette", 2, board => board.Ppu.FetchedAttributePalette),
        Counter("Rp2C02G.FetchedAttributeQuadrantShift", 3, board => (uint)board.Ppu.FetchedAttributeQuadrantShift),
        Counter("Rp2C02G.FetchedPatternLow", 8, board => board.Ppu.FetchedPatternLow),
        Counter("Rp2C02G.FetchedPatternHigh", 8, board => board.Ppu.FetchedPatternHigh),
        Counter("Rp2C02G.RegisterWarmupComplete", 1, board => board.Ppu.RegisterWarmupComplete ? 1U : 0U),
        Counter("Apu.FrameFiveStepMode", 1, board => board.Cpu.Apu.ActiveFiveStepMode ? 1U : 0U),
        Counter("Apu.FrameProgrammedFiveStepMode", 1, board => board.Cpu.Apu.ProgrammedFiveStepMode ? 1U : 0U),
        Counter("Apu.FrameRestartCyclesRemaining", 3, board => (uint)board.Cpu.Apu.FrameRestartCyclesRemaining),
        Counter("Apu.FrameIrqInhibited", 1, board => board.Cpu.Apu.FrameIrqInhibited ? 1U : 0U),
        Counter("Apu.FrameIrqStatus", 1, board => board.Cpu.Apu.Status.FrameInterruptStatus ? 1U : 0U),
        Counter("Apu.FrameIrqRequested", 1, board => board.Cpu.Apu.Status.FrameInterruptRequested ? 1U : 0U),
        Counter("Apu.DmcIrqRequested", 1, board => board.Cpu.Apu.Dmc.InterruptRequested ? 1U : 0U),
        Counter("Apu.DmcReloadPeriodCpuCycles", 9, board => board.Cpu.Apu.Dmc.ReloadPeriodCpuCycles),
        Counter("Apu.DmcTimerCyclesRemaining", 9, board => (uint)board.Cpu.Apu.Dmc.TimerCyclesRemaining),
        Counter("Apu.DmcBitsRemaining", 4, board => (uint)board.Cpu.Apu.Dmc.BitsRemaining),
        Counter("Apu.Dmc.RateIndex", 4, board => board.Cpu.Apu.Dmc.RateIndex),
        Counter("Apu.Dmc.LoopSample", 1, board => board.Cpu.Apu.Dmc.LoopSample ? 1U : 0U),
        Counter("Apu.Dmc.InterruptEnabled", 1, board => board.Cpu.Apu.Dmc.InterruptEnabled ? 1U : 0U),
        Counter("Apu.Dmc.SampleStartAddress", 16, board => board.Cpu.Apu.Dmc.SampleStartAddress),
        Counter("Apu.Dmc.SampleLength", 12, board => board.Cpu.Apu.Dmc.SampleLength),
        Counter("Apu.Dmc.ReaderAddress", 16, board => board.Cpu.Apu.Dmc.ReaderAddress),
        Counter("Apu.Dmc.BytesRemaining", 12, board => board.Cpu.Apu.Dmc.BytesRemaining),
        new(new SignalDescription("Apu.Dmc.SampleBuffer", 8),
            board => board.Cpu.Apu.Dmc.SampleBuffer is byte data ? new SignalReading(data, 0, 0xFF, 0) : default),
        Counter("Apu.Dmc.OutputShiftRegister", 8, board => board.Cpu.Apu.Dmc.OutputShiftRegister),
        Counter("Apu.Dmc.OutputSilent", 1, board => board.Cpu.Apu.Dmc.OutputSilent ? 1U : 0U),
        Counter("Apu.Pulse1Level", 4, board => board.Cpu.Apu.Pulse1.DigitalLevel),
        Counter("Apu.Pulse1.TimerPeriod", 11, board => board.Cpu.Apu.Pulse1.TimerPeriod),
        Counter("Apu.Pulse1.TimerDivider", 11, board => board.Cpu.Apu.Pulse1.TimerDivider),
        Counter("Apu.Pulse1.DutySelection", 2, board => board.Cpu.Apu.Pulse1.DutySelection),
        Counter("Apu.Pulse1.DutyIndex", 3, board => board.Cpu.Apu.Pulse1.DutyIndex),
        Counter("Apu.Pulse1.LengthCounter", 8, board => board.Cpu.Apu.Pulse1.Length.Value),
        Counter("Apu.Pulse1.LengthEnabled", 1, board => board.Cpu.Apu.Pulse1.Length.Enabled ? 1U : 0U),
        Counter("Apu.Pulse1.LengthHalted", 1, board => board.Cpu.Apu.Pulse1.Length.Halted ? 1U : 0U),
        Counter("Apu.Pulse1.DutyHigh", 1, board => board.Cpu.Apu.Pulse1.DutyHigh ? 1U : 0U),
        Counter("Apu.Pulse1.SweepEnabled", 1, board => board.Cpu.Apu.Pulse1.SweepEnabled ? 1U : 0U),
        Counter("Apu.Pulse1.SweepDividerReload", 3, board => board.Cpu.Apu.Pulse1.SweepDividerReload),
        Counter("Apu.Pulse1.SweepNegate", 1, board => board.Cpu.Apu.Pulse1.SweepNegate ? 1U : 0U),
        Counter("Apu.Pulse1.SweepShift", 3, board => board.Cpu.Apu.Pulse1.SweepShift),
        Counter("Apu.Pulse1.SweepTarget", 12, board => (uint)board.Cpu.Apu.Pulse1.SweepTarget),
        Counter("Apu.Pulse1.SweepMutes", 1, board => board.Cpu.Apu.Pulse1.SweepMutes ? 1U : 0U),
        Counter("Apu.Pulse1.SweepDivider", 3, board => board.Cpu.Apu.Pulse1.SweepDivider),
        Counter("Apu.Pulse1.SweepReloadPending", 1, board => board.Cpu.Apu.Pulse1.SweepReloadPending ? 1U : 0U),
        Counter("Apu.Pulse1.EnvelopePeriodOrConstantVolume", 4, board => board.Cpu.Apu.Pulse1.Envelope.PeriodOrConstantVolume),
        Counter("Apu.Pulse1.EnvelopeConstantVolumeSelected", 1, board => board.Cpu.Apu.Pulse1.Envelope.ConstantVolumeSelected ? 1U : 0U),
        Counter("Apu.Pulse1.EnvelopeDecayLevel", 4, board => board.Cpu.Apu.Pulse1.Envelope.DecayLevel),
        Counter("Apu.Pulse1.EnvelopeRestartPending", 1, board => board.Cpu.Apu.Pulse1.Envelope.RestartPending ? 1U : 0U),
        Counter("Apu.Pulse2Level", 4, board => board.Cpu.Apu.Pulse2.DigitalLevel),
        Counter("Apu.Pulse2.TimerPeriod", 11, board => board.Cpu.Apu.Pulse2.TimerPeriod),
        Counter("Apu.Pulse2.DutySelection", 2, board => board.Cpu.Apu.Pulse2.DutySelection),
        Counter("Apu.Pulse2.LengthCounter", 8, board => board.Cpu.Apu.Pulse2.Length.Value),
        Counter("Apu.Pulse2.LengthEnabled", 1, board => board.Cpu.Apu.Pulse2.Length.Enabled ? 1U : 0U),
        Counter("Apu.Pulse2.LengthHalted", 1, board => board.Cpu.Apu.Pulse2.Length.Halted ? 1U : 0U),
        Counter("Apu.Pulse2.SweepEnabled", 1, board => board.Cpu.Apu.Pulse2.SweepEnabled ? 1U : 0U),
        Counter("Apu.Pulse2.SweepDividerReload", 3, board => board.Cpu.Apu.Pulse2.SweepDividerReload),
        Counter("Apu.Pulse2.SweepNegate", 1, board => board.Cpu.Apu.Pulse2.SweepNegate ? 1U : 0U),
        Counter("Apu.Pulse2.SweepShift", 3, board => board.Cpu.Apu.Pulse2.SweepShift),
        Counter("Apu.Pulse2.SweepTarget", 12, board => (uint)board.Cpu.Apu.Pulse2.SweepTarget),
        Counter("Apu.Pulse2.SweepMutes", 1, board => board.Cpu.Apu.Pulse2.SweepMutes ? 1U : 0U),
        Counter("Apu.Pulse2.EnvelopePeriodOrConstantVolume", 4, board => board.Cpu.Apu.Pulse2.Envelope.PeriodOrConstantVolume),
        Counter("Apu.Pulse2.EnvelopeConstantVolumeSelected", 1, board => board.Cpu.Apu.Pulse2.Envelope.ConstantVolumeSelected ? 1U : 0U),
        Counter("Apu.TriangleLevel", 4, board => board.Cpu.Apu.Triangle.DigitalLevel),
        Counter("Apu.Triangle.TimerPeriod", 11, board => board.Cpu.Apu.Triangle.TimerPeriod),
        Counter("Apu.Triangle.TimerDivider", 11, board => board.Cpu.Apu.Triangle.TimerDivider),
        Counter("Apu.Triangle.LinearReloadValue", 7, board => board.Cpu.Apu.Triangle.LinearReloadValue),
        Counter("Apu.Triangle.LinearReloadPending", 1, board => board.Cpu.Apu.Triangle.LinearReloadPending ? 1U : 0U),
        Counter("Apu.Triangle.LinearCounter", 7, board => board.Cpu.Apu.Triangle.LinearCounter),
        Counter("Apu.Triangle.LengthCounter", 8, board => board.Cpu.Apu.Triangle.Length.Value),
        Counter("Apu.Triangle.LengthEnabled", 1, board => board.Cpu.Apu.Triangle.Length.Enabled ? 1U : 0U),
        Counter("Apu.Triangle.LengthHalted", 1, board => board.Cpu.Apu.Triangle.Length.Halted ? 1U : 0U),
        Counter("Apu.Triangle.SequenceIndex", 5, board => board.Cpu.Apu.Triangle.SequenceIndex),
        Counter("Apu.NoiseLevel", 4, board => board.Cpu.Apu.Noise.DigitalLevel),
        Counter("Apu.Noise.PeriodIndex", 4, board => board.Cpu.Apu.Noise.PeriodIndex),
        Counter("Apu.Noise.TimerDivider", 11, board => (uint)board.Cpu.Apu.Noise.TimerDivider),
        Counter("Apu.Noise.ShortMode", 1, board => board.Cpu.Apu.Noise.ShortMode ? 1U : 0U),
        Counter("Apu.Noise.ShiftRegister", 15, board => board.Cpu.Apu.Noise.ShiftRegister),
        Counter("Apu.Noise.EnvelopeLevel", 4, board => board.Cpu.Apu.Noise.Envelope.Level),
        Counter("Apu.Noise.EnvelopePeriodOrConstantVolume", 4, board => board.Cpu.Apu.Noise.Envelope.PeriodOrConstantVolume),
        Counter("Apu.Noise.EnvelopeConstantVolumeSelected", 1, board => board.Cpu.Apu.Noise.Envelope.ConstantVolumeSelected ? 1U : 0U),
        Counter("Apu.Noise.EnvelopeDivider", 4, board => board.Cpu.Apu.Noise.Envelope.Divider),
        Counter("Apu.Noise.EnvelopeDecayLevel", 4, board => board.Cpu.Apu.Noise.Envelope.DecayLevel),
        Counter("Apu.Noise.EnvelopeRestartPending", 1, board => board.Cpu.Apu.Noise.Envelope.RestartPending ? 1U : 0U),
        Counter("Apu.Noise.LengthCounter", 8, board => board.Cpu.Apu.Noise.Length.Value),
        Counter("Apu.Noise.LengthEnabled", 1, board => board.Cpu.Apu.Noise.Length.Enabled ? 1U : 0U),
        Counter("Apu.Noise.LengthHalted", 1, board => board.Cpu.Apu.Noise.Length.Halted ? 1U : 0U),
        Counter("Apu.DmcLevel", 7, board => board.Cpu.Apu.Dmc.DigitalLevel)
    ];

    private static readonly Dictionary<string, int> Indices = Sources
        .Select((source, index) => (source.Description.Id, index))
        .ToDictionary(entry => entry.Id, entry => entry.index, StringComparer.Ordinal);

    public static IReadOnlyList<SignalDescription> Descriptions { get; } =
        Array.AsReadOnly(Sources.Select(source => source.Description).ToArray());

    public static int IndexOf(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        if (!Indices.TryGetValue(id, out int index))
            throw new ArgumentException($"Unknown signal '{id}'.", nameof(id));
        return index;
    }

    public static SignalReading ReadSettledSignal(Motherboard board, int index) => Sources[index].Read(board);

    private static SignalSource Address(string id, int width, Func<Motherboard, ushort> source,
        int firstBit = 0)
    {
        uint widthMask = (1U << width) - 1;
        return new(new SignalDescription(id, width),
            board => new SignalReading(((uint)source(board) >> firstBit) & widthMask, widthMask, widthMask, 0));
    }

    private static SignalSource Bus(string id, Func<Motherboard, DataBus8> readBus) =>
        new(new SignalDescription(id, 8), board =>
        {
            DataBus8 bus = readBus(board);
            return new SignalReading(bus.Value, bus.DrivenMask, bus.KnownMask, bus.ConflictMask);
        });

    private static SignalSource Counter(string id, int width, Func<Motherboard, uint> readValue)
    {
        uint widthMask = (1U << width) - 1;
        return new(new SignalDescription(id, width),
            board => new SignalReading(readValue(board), 0, widthMask, 0));
    }

    private static SignalSource ControllerSerial(string id, Func<Motherboard, StandardController?> controller) =>
        new(new SignalDescription(id, 1), board =>
            new SignalReading(controller(board) is { SerialDataN: false } ? 0U : 1U, 1, 1, 0));

    private static SignalSource ControllerShiftRegister(string id, Func<Motherboard, StandardController?> controller) =>
        new(new SignalDescription(id, 8), board =>
            controller(board) is StandardController pad ? new SignalReading(pad.ShiftRegister, 0, 0xFF, 0) : default);
}
