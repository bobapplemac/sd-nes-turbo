using SDNES.Cartridges;
using SDNES.Core.Tests.Hardware;
using SDNES.Observation;

namespace SDNES.Core.Tests;

[TestClass]
public sealed class ObservationTests
{
    [TestMethod]
    public async Task ReaderWaitsForRecordsAndWakesWhenClosed()
    {
        using var reader = new ObservationReader<int>(capacity: 2);
        Task<bool> first = reader.WaitToReadAsync();
        Assert.IsFalse(first.IsCompleted);
        reader.Publish([]);
        Assert.IsFalse(first.IsCompleted);
        Assert.IsTrue(reader.Publish(1));
        Assert.IsTrue(await first.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.IsTrue(await reader.WaitToReadAsync());
        Assert.AreEqual(1, reader.ReadAvailable().Records.Single());

        Task<bool> next = reader.WaitToReadAsync();
        reader.Publish([2, 3]);
        reader.CloseAtEdge(100);
        Assert.IsTrue(await next.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.IsTrue(await reader.WaitToReadAsync());
        ObservationBatch<int> final = reader.ReadAvailable();
        CollectionAssert.AreEqual(new[] { 2, 3 }, final.Records.ToArray());
        Assert.AreEqual(100UL, final.FinalEdge);
        Assert.IsFalse(await reader.WaitToReadAsync());
        Assert.IsFalse(reader.Publish(4));

        using var empty = new ObservationReader<int>(capacity: 1);
        Task<bool> closed = empty.WaitToReadAsync();
        empty.Dispose();
        Assert.IsFalse(await closed.WaitAsync(TimeSpan.FromSeconds(3)));
    }

    [TestMethod]
    public void BatchSpanUsesTheRetainedRecordsAcrossLaterDrains()
    {
        using var reader = new ObservationReader<int>(capacity: 2);
        reader.Publish([1, 2, 3]);
        ObservationBatch<int> batch = reader.ReadAvailable();
        ReadOnlySpan<int> snapshot = batch.AsSpan();
        Assert.AreEqual(1UL, batch.DroppedCount);
        Assert.IsTrue(snapshot.SequenceEqual([2, 3]));

        reader.Publish(4);
        Assert.IsTrue(reader.ReadAvailable().AsSpan().SequenceEqual([4]));
        Assert.IsTrue(snapshot.SequenceEqual([2, 3]));

        int[] replacement = [10, 20];
        ObservationBatch<int> replaced = batch with { Records = replacement };
        ReadOnlySpan<int> replacementSnapshot = replaced.AsSpan();
        replacement[0] = 100;
        Assert.IsTrue(replacementSnapshot.SequenceEqual([10, 20]));
        Assert.IsTrue(replaced.AsSpan().SequenceEqual([100, 20]));
    }

    [TestMethod]
    public void DecoderTraceSeparatesCpuBusValidityFromM2AndWramSelect()
    {
        using var machine = StartMachine([0xEA]);
        const string cpuBusValid = "Board.CpuBusValid";
        const string m2 = "Rp2A03G.M2";
        const string wramChipEnableN = "Board.WramChipEnableN";
        const string cpuAddress = "Board.CpuAddress";
        using var trace = machine.CreateTraceCapture([cpuBusValid, m2, wramChipEnableN, cpuAddress], 64);
        machine.QueueReset(34);
        Assert.IsNull(machine.StepEdges(81).Fault);
        ObservationBatch<TraceRecord> batch = trace.ReadAvailable();
        Assert.AreEqual(0UL, batch.DroppedCount);

        SignalReading low = new(0, 1, 1, 0);
        SignalReading high = new(1, 1, 1, 0);
        AssertDecoderInputs(0, low, default, high);
        AssertDecoderInputs(24, high, low, high);
        AssertDecoderInputs(33, high, high, low);
        AssertDecoderInputs(48, low, default, high);
        AssertDecoderInputs(72, high, low, high);
        AssertDecoderInputs(81, high, high, low);

        void AssertDecoderInputs(ulong edge, SignalReading validity, SignalReading m2Level, SignalReading wramSelect)
        {
            Assert.AreEqual(0U, ReadAt(cpuAddress, edge).Value);
            Assert.AreEqual(validity, ReadAt(cpuBusValid, edge));
            Assert.AreEqual(m2Level, ReadAt(m2, edge));
            Assert.AreEqual(wramSelect, ReadAt(wramChipEnableN, edge));
        }

        SignalReading ReadAt(string signalId, ulong edge) => batch.Records.Last(record =>
            record.SignalId == signalId && record.Edge <= edge).Reading;
    }

    [TestMethod]
    public void IndexedReadAndModifyExposeComputedAddressSeparatelyFromPreparedBusCycles()
    {
        using var machine = StartMachine(
        [
            0xA2, 0x01,                          // LDX #$01
            0xA9, 0x11, 0x8D, 0x00, 0x02,        // Wrong-page byte at $0200.
            0xA9, 0x7F, 0x8D, 0x00, 0x03,        // Operand at corrected address $0300.
            0x18,                                // CLC
            0x7D, 0xFF, 0x02,                    // ADC $02FF,X
            0xFE, 0xFF, 0x02,                    // INC $02FF,X
            0x4C, 0x13, 0x80
        ]);
        const string coreAddress = "Rp2A03G.CoreBusAddress";
        const string effective = "Rp2A03G.CoreComputedEffectiveAddress";
        const string operand = "Rp2A03G.CoreReadModifyWriteOriginalOperand";
        const string writeData = "Rp2A03G.CorePreparedWriteData";
        const string opcodeFetch = "Rp2A03G.CoreOpcodeFetchPending";
        const string accumulator = "Rp2A03G.A";
        const string status = "Rp2A03G.P";
        const string boardAddress = "Board.CpuAddress";
        const string boardData = "Board.CpuData";
        using var trace = machine.CreateTraceCapture([coreAddress, effective, operand, writeData, opcodeFetch,
            accumulator, status, boardAddress, boardData], 512);
        Assert.IsNull(machine.StepEdges(1_200).Fault);
        ObservationBatch<TraceRecord> batch = trace.ReadAvailable();
        Assert.AreEqual(0UL, batch.DroppedCount);

        TraceRecord[] tentativeReads = batch.Records.Where(record => record.SignalId == coreAddress
            && record.Reading.Value == 0x0200 && At(effective, record.Edge).Value == 0x0300).ToArray();
        Assert.HasCount(2, tentativeReads);
        foreach (TraceRecord tentative in tentativeReads)
        {
            Assert.AreEqual(new SignalReading(0x0300, 0, 0xFFFF, 0), At(effective, tentative.Edge));
            Assert.AreEqual(0x0200U, At(boardAddress, tentative.Edge).Value);
            Assert.AreEqual(new SignalReading(0x11, 0xFF, 0xFF, 0), At(boardData, tentative.Edge + 20));
            Assert.AreEqual(0x0300U, At(coreAddress, tentative.Edge + 24).Value);
            Assert.AreEqual(0x0300U, At(boardAddress, tentative.Edge + 24).Value);
        }

        TraceRecord sum = batch.Records.Single(record => record.SignalId == accumulator && record.Reading.Value == 0xFE);
        Assert.AreEqual(tentativeReads[0].Edge + 48, sum.Edge);
        Assert.AreEqual(0xC0U, At(status, sum.Edge).Value & 0xC3);
        Assert.AreEqual(1U, At(opcodeFetch, sum.Edge).Value);
        Assert.AreEqual(default, At(effective, sum.Edge));

        TraceRecord originalWrite = batch.Records.Single(record => record.SignalId == operand && record.Reading.KnownMask != 0);
        TraceRecord resultWrite = batch.Records.Single(record => record.SignalId == writeData && record.Reading.Value == 0x80);
        Assert.AreEqual(tentativeReads[1].Edge + 48, originalWrite.Edge);
        Assert.AreEqual(originalWrite.Edge + 24, resultWrite.Edge);
        Assert.AreEqual(new SignalReading(0x7F, 0, 0xFF, 0), At(operand, resultWrite.Edge));
        Assert.AreEqual(new SignalReading(0x7F, 0, 0xFF, 0), At(writeData, originalWrite.Edge));
        Assert.AreEqual(new SignalReading(0x80, 0, 0xFF, 0), At(writeData, resultWrite.Edge));
        Assert.AreEqual(new SignalReading(0x7F, 0xFF, 0xFF, 0), At(boardData, originalWrite.Edge + 12));
        Assert.AreEqual(new SignalReading(0x80, 0xFF, 0xFF, 0), At(boardData, resultWrite.Edge + 12));
        Assert.AreEqual(default, At(operand, resultWrite.Edge + 24));
        Assert.AreEqual(default, At(writeData, resultWrite.Edge + 24));
        Assert.AreEqual((byte)0x80, machine.InspectPhysicalMemory(MemoryRegion.Wram, 0x0300, 1).Bytes.Single());

        SignalReading At(string signalId, ulong edge) => batch.Records.Last(record =>
            record.SignalId == signalId && record.Edge <= edge).Reading;
    }

    [TestMethod]
    public void PhysicalReadsDuringActiveRenderingLeaveTheLaterTraceUnchanged()
    {
        using var observed = FixtureObservations.CreateMachine();
        using var control = FixtureObservations.CreateMachine();
        foreach (NesMachine machine in new[] { observed, control })
        {
            machine.InsertCartridge(ReferenceBoardTests.CreateProgramCartridge());
            machine.PowerOn();
            Assert.AreEqual(MachinePowerState.Paused, machine.StepEdges(1_440_000).PowerState);
        }
        Assert.AreEqual(8U, observed.GetSnapshot("Rp2C02G.PPUMASK").Signals["Rp2C02G.PPUMASK"].Value);

        const string oamDataLatch = "Rp2C02G.OamDataLatch";
        const string secondaryWriteIndex = "Rp2C02G.SecondaryOamEvaluationWriteIndex";
        string[] selected = ["Board.CpuData", "Rp2C02G.v", "Rp2C02G.ALE", "Rp2A03G.NmiN", oamDataLatch, secondaryWriteIndex];
        using TraceCapture observedTrace = observed.CreateTraceCapture(selected, 1_048);
        MachineSnapshot before = observed.GetSnapshot(selected);
        PhysicalMemoryRead oam = observed.InspectPhysicalMemory(MemoryRegion.PrimaryOam, 7, 12);
        PhysicalMemoryRead vram = observed.InspectPhysicalMemory(MemoryRegion.Ciram, 0, 8);
        PhysicalMemoryRead palette = observed.InspectPhysicalMemory(MemoryRegion.Palette, 0, 1);
        Assert.AreEqual(before.State.SessionId, oam.SessionId);
        Assert.AreEqual(before.State.Edge, oam.Edge);
        Assert.AreEqual(12, oam.Bytes.Count);
        Assert.AreEqual((byte)0, vram.Bytes[0]);
        Assert.AreEqual((byte)0x30, palette.Bytes[0]);
        Assert.ThrowsExactly<NotSupportedException>(() => ((IList<byte>)oam.Bytes)[0] = 0xFF);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => observed.InspectPhysicalMemory(MemoryRegion.Wram, 1, int.MaxValue));

        using TraceCapture controlTrace = control.CreateTraceCapture(selected, 1_048);
        // Cross into the next line to see secondary OAM clear and the first evaluation writes.
        observed.StepEdges(1_200);
        control.StepEdges(1_200);
        ObservationBatch<TraceRecord> observedBatch = observedTrace.ReadAvailable();
        ObservationBatch<TraceRecord> controlBatch = controlTrace.ReadAvailable();
        Assert.AreEqual(0UL, observedBatch.DroppedCount);
        Assert.AreEqual(0UL, controlBatch.DroppedCount);
        CollectionAssert.AreEqual(controlBatch.Records.ToArray(), observedBatch.Records.ToArray());
        Assert.IsTrue(observedBatch.Records.Any(record => record.SignalId == oamDataLatch
            && record.Reading == new SignalReading(0xFF, 0, 0xFF, 0)));
        Assert.IsTrue(observedBatch.Records.Any(record => record.SignalId == secondaryWriteIndex
            && record.Reading == new SignalReading(1, 0, 0x3F, 0)));
        Assert.AreEqual(1_440_000UL, before.State.Edge);
        Assert.IsTrue(before.Signals.ContainsKey("Rp2C02G.v"));
    }

    [TestMethod]
    public void ControllerSnapshotsShowBothSerialPathsWithoutClockingEitherPad()
    {
        byte[] program =
        [
            0xA9, 1, 0x8D, 0x16, 0x40,            // Assert OUT0 to load both pads.
            0xA9, 0, 0x8D, 0x16, 0x40,            // Release OUT0 for serial reads.
            0xAD, 0x16, 0x40, 0x85, 0x02,         // Pad 1 A
            0xAD, 0x16, 0x40, 0x85, 0x03,         // Pad 1 B
            0xAD, 0x17, 0x40, 0x85, 0x04,         // Pad 2 A
            0xAD, 0x17, 0x40, 0x85, 0x05,         // Pad 2 B
            0x4C, 0x1E, 0x80                     // JMP $801E
        ];
        using var observed = StartMachine(program);
        using var control = StartMachine(program);
        foreach (NesMachine machine in new[] { observed, control })
        {
            machine.QueueControllerButtons(1, ControllerButtons.A);
            machine.QueueControllerButtons(2, ControllerButtons.B);
        }

        const string port1ReadN = "Rp2A03G.ControllerRead1N";
        const string port2ReadN = "Rp2A03G.ControllerRead2N";
        const string port1SerialN = "Board.ControllerSerial1N";
        const string port2SerialN = "Board.ControllerSerial2N";
        const string pad1ShiftRegister = "Controller1.ShiftRegister";
        const string pad2ShiftRegister = "Controller2.ShiftRegister";
        string[] signals = [port1ReadN, port2ReadN, port1SerialN, port2SerialN, pad1ShiftRegister, pad2ShiftRegister];
        using var observedTrace = observed.CreateTraceCapture(signals, 64);
        using var controlTrace = control.CreateTraceCapture(signals, 64);

        MachineSnapshot selected = observed.GetSnapshot(signals);
        while (selected.Signals[port1ReadN].Value != 0 && selected.State.Edge < 1_200)
        {
            observed.StepEdges(1);
            selected = observed.GetSnapshot(signals);
        }

        Assert.AreEqual(0U, selected.Signals[port1ReadN].Value);
        Assert.AreEqual(new SignalReading(1, 1, 1, 0), selected.Signals[port2ReadN]);
        Assert.AreEqual(new SignalReading(0, 1, 1, 0), selected.Signals[port1SerialN]);
        Assert.AreEqual(new SignalReading(1, 1, 1, 0), selected.Signals[port2SerialN]);
        Assert.AreEqual(new SignalReading(0xFE, 0, 0xFF, 0), selected.Signals[pad1ShiftRegister]);
        Assert.AreEqual(new SignalReading(0xFD, 0, 0xFF, 0), selected.Signals[pad2ShiftRegister]);
        Assert.AreEqual(selected.Signals[pad1ShiftRegister], observed.GetSnapshot(pad1ShiftRegister).Signals[pad1ShiftRegister]);

        const int finalEdge = 1_200;
        observed.StepEdges(finalEdge - (int)selected.State.Edge);
        control.StepEdges(finalEdge);
        var observedBatch = observedTrace.ReadAvailable();
        var controlBatch = controlTrace.ReadAvailable();
        Assert.AreEqual(0UL, observedBatch.DroppedCount);
        Assert.AreEqual(0UL, controlBatch.DroppedCount);
        CollectionAssert.AreEqual(controlBatch.Records.ToArray(), observedBatch.Records.ToArray());
        byte[] readButtons = observed.InspectPhysicalMemory(MemoryRegion.Wram, 2, 4).Bytes.Select(value => (byte)(value & 1)).ToArray();
        CollectionAssert.AreEqual(new byte[] { 1, 0, 0, 1 }, readButtons);
        Assert.AreEqual(0x3FU, observed.GetSnapshot(pad1ShiftRegister).Signals[pad1ShiftRegister].Value);
        Assert.AreEqual(0x3FU, observed.GetSnapshot(pad2ShiftRegister).Signals[pad2ShiftRegister].Value);
    }

    [TestMethod]
    [DataRow(NametableMirroring.Horizontal, 0x12B)]
    [DataRow(NametableMirroring.Vertical, 0x52B)]
    public void PpuMemoryTraceShowsThePhysicalLatchAddressAndCartridgeSelects(
        NametableMirroring mirroring, int expectedCiramAddress)
    {
        byte[] program =
        [
            0x2C, 0x02, 0x20, 0x10, 0xFB,       // BIT $2002 / BPL, first vblank.
            0x2C, 0x02, 0x20, 0x10, 0xFB,       // Wait for vblank after register warmup.
            0xA9, 0x25, 0x8D, 0x06, 0x20,
            0xA9, 0x2B, 0x8D, 0x06, 0x20,       // Select nametable address $252B.
            0xA9, 0x5A, 0x8D, 0x07, 0x20,
            0xA9, 0x01, 0x8D, 0x06, 0x20,
            0xA9, 0x2B, 0x8D, 0x06, 0x20,       // Select pattern address $012B.
            0xAD, 0x07, 0x20,
            0x4C, 0x26, 0x80
        ];
        using var machine = StartMachine(program, mirroring);
        const string upperAddress = "Rp2C02G.A8ToA13";
        const string addressData = "Rp2C02G.AddressData";
        const string latchedLowAddress = "Board.LatchedPpuLowAddress";
        const string ciramAddress = "Board.CiramAddress";
        const string ciramSelectN = "Board.CiramChipEnableN";
        const string chrSelectN = "Nrom.ChrChipEnableN";
        string[] signals = [upperAddress, addressData, latchedLowAddress, ciramAddress, ciramSelectN, chrSelectN];
        using TraceCapture ciramWrite = machine.CreateTraceCapture(signals, 64,
            new TraceTrigger("Rp2C02G.WriteN", TraceTriggerKind.Falling, 1));

        machine.StepEdges(1_340_000);
        using TraceCapture chrRead = machine.CreateTraceCapture(signals, 64,
            new TraceTrigger(chrSelectN, TraceTriggerKind.Falling, 1));
        Assert.AreEqual(MachinePowerState.Paused, machine.StepEdges(60_000).PowerState);

        ObservationBatch<TraceRecord> writes = ciramWrite.ReadAvailable();
        Assert.AreEqual(0UL, writes.DroppedCount);
        Dictionary<string, SignalReading> writePins = writes.Records
            .Where(record => record.Kind == TraceRecordKind.Trigger)
            .ToDictionary(record => record.SignalId, record => record.Reading);
        Assert.AreEqual(new SignalReading(0x25, 0x3F, 0x3F, 0), writePins[upperAddress]);
        Assert.AreEqual(new SignalReading(0x2B, 0xFF, 0xFF, 0), writePins[latchedLowAddress]);
        Assert.AreEqual(new SignalReading(0x5A, 0xFF, 0xFF, 0), writePins[addressData]);
        Assert.AreEqual(new SignalReading((uint)expectedCiramAddress, 0x7FF, 0x7FF, 0), writePins[ciramAddress]);
        Assert.AreEqual(new SignalReading(0, 1, 1, 0), writePins[ciramSelectN]);
        Assert.AreEqual(new SignalReading(1, 1, 1, 0), writePins[chrSelectN]);
        Assert.AreEqual((byte)0x5A, machine.InspectPhysicalMemory(MemoryRegion.Ciram, expectedCiramAddress, 1).Bytes[0]);

        ObservationBatch<TraceRecord> reads = chrRead.ReadAvailable();
        Assert.AreEqual(0UL, reads.DroppedCount);
        Dictionary<string, SignalReading> readPins = reads.Records
            .Where(record => record.Kind == TraceRecordKind.Trigger)
            .ToDictionary(record => record.SignalId, record => record.Reading);
        Assert.AreEqual(new SignalReading(1, 0x3F, 0x3F, 0), readPins[upperAddress]);
        Assert.AreEqual(new SignalReading(1, 1, 1, 0), readPins[ciramSelectN]);
        Assert.AreEqual(new SignalReading(0, 1, 1, 0), readPins[chrSelectN]);
    }

    [TestMethod]
    public void PpuTraceSeparatesTheCpuIoLatchFromTheVramReadBuffer()
    {
        byte[] program =
        [
            0x2C, 0x02, 0x20, 0x10, 0xFB,       // Wait for the first vblank.
            0x2C, 0x02, 0x20, 0x10, 0xFB,       // Wait for vblank after register warmup.
            0xA9, 0x20, 0x8D, 0x06, 0x20,       // Set the high VRAM address byte.
            0xA9, 0x00, 0x8D, 0x06, 0x20,       // Commit $2000.
            0xA9, 0x5A, 0x8D, 0x07, 0x20,       // Write CIRAM $2000.
            0xA9, 0x20, 0x8D, 0x06, 0x20,
            0xA9, 0x00, 0x8D, 0x06, 0x20,       // Address $2000 again.
            0xAD, 0x07, 0x20, 0x85, 0x02,       // Save the old read buffer to WRAM.
            0xAD, 0x07, 0x20, 0x85, 0x03,       // Save the refilled byte to WRAM.
            0x4C, 0x2D, 0x80                    // JMP $802D
        ];
        using var machine = StartMachine(program);
        const string ioLatch = "Rp2C02G.CpuIoLatchValue";
        const string readBuffer = "Rp2C02G.VramReadBuffer";
        const string secondWrite = "Rp2C02G.SecondScrollWrite";
        const string warmup = "Rp2C02G.RegisterWarmupComplete";
        Assert.AreEqual(0U, machine.GetSnapshot(warmup).Signals[warmup].Value);
        machine.StepEdges(1_340_000);
        Assert.AreEqual(1U, machine.GetSnapshot(warmup).Signals[warmup].Value);
        using TraceCapture trace = machine.CreateTraceCapture([ioLatch, readBuffer, secondWrite], 64);
        machine.StepEdges(60_000);

        var batch = trace.ReadAvailable();
        Assert.AreEqual(0UL, batch.DroppedCount);
        TraceRecord refill = batch.Records.Single(record => record.SignalId == readBuffer && record.Reading.Value == 0x5A);
        TraceRecord cpuRead = batch.Records.Last(record => record.SignalId == ioLatch && record.Reading.Value == 0x5A);
        Assert.IsGreaterThan(refill.Edge, cpuRead.Edge);
        CollectionAssert.AreEqual(new uint[] { 0, 1, 0, 1, 0 }, batch.Records
            .Where(record => record.SignalId == secondWrite).Select(record => record.Reading.Value).ToArray());
        CollectionAssert.AreEqual(new byte[] { 0, 0x5A }, machine.InspectPhysicalMemory(MemoryRegion.Wram, 2, 2).Bytes.ToArray());

        MachineSnapshot snapshot = machine.GetSnapshot(ioLatch, readBuffer);
        Assert.AreEqual(0x5AU, snapshot.Signals[ioLatch].Value);
        Assert.AreEqual(0U, snapshot.Signals[readBuffer].Value);
        machine.StepEdges(2_858_944); // Deterministic PPU I/O retention interval in master transitions.
        Assert.AreEqual(0U, machine.GetSnapshot(ioLatch).Signals[ioLatch].Value);
        Assert.AreEqual(0x5AU, snapshot.Signals[ioLatch].Value);
    }

    [TestMethod]
    public void BackgroundObservationTracesOneTileFromTheMemoryPortThroughPixelOutput()
    {
        var chr = new byte[8_192];
        chr[0x10] = 0x80; // Tile 1, row 0, low plane.
        chr[0x18] = 0x01; // High plane makes the rightmost pixel distinct.
        using var machine = StartMachine(
        [
            0x2C, 0x02, 0x20, 0x10, 0xFB,     // Wait for vblank twice to clear register warmup.
            0x2C, 0x02, 0x20, 0x10, 0xFB,
            0xA9, 0x20, 0x8D, 0x06, 0x20,     // Nametable $2000 = tile 1.
            0xA9, 0x00, 0x8D, 0x06, 0x20,
            0xA9, 0x01, 0x8D, 0x07, 0x20,
            0xA9, 0x23, 0x8D, 0x06, 0x20,     // Attribute $23C0 = palette 2 in the first quadrant.
            0xA9, 0xC0, 0x8D, 0x06, 0x20,
            0xA9, 0x06, 0x8D, 0x07, 0x20,
            0xA9, 0x3F, 0x8D, 0x06, 0x20,     // Palette entry $3F09 = color $25.
            0xA9, 0x09, 0x8D, 0x06, 0x20,
            0xA9, 0x25, 0x8D, 0x07, 0x20,
            0xA9, 0x00, 0x8D, 0x00, 0x20,     // Pattern table 0, scroll origin (0, 0).
            0x8D, 0x05, 0x20, 0x8D, 0x05, 0x20,
            0xA9, 0x0A, 0x8D, 0x01, 0x20,     // Enable background including the leftmost pixels.
            0x4C, 0x47, 0x80
        ], chrRom: chr);

        MachineState raster = machine.StepEdges(1_426_000);
        for (int dot = 0; dot < 700 && (raster.Scanline, raster.Dot) != (261, 321); dot++)
            raster = machine.StepPpuDot();
        Assert.AreEqual((261, 321), (raster.Scanline, raster.Dot));

        const string address = "Rp2C02G.MemoryAddress";
        const string data = "Rp2C02G.AddressData";
        const string readN = "Rp2C02G.ReadN";
        const string tile = "Rp2C02G.FetchedTileIndex";
        const string attributes = "Rp2C02G.FetchedAttributePalette";
        const string low = "Rp2C02G.FetchedPatternLow";
        const string high = "Rp2C02G.FetchedPatternHigh";
        (uint Address, uint Data, string Destination, uint LatchedValue, uint KnownMask)[] fetches =
        [
            (0x2000, 0x01, tile, 0x01, 0xFF),
            (0x23C0, 0x06, attributes, 0x02, 0x03),
            (0x0010, 0x80, low, 0x80, 0xFF),
            (0x0018, 0x01, high, 0x01, 0xFF)
        ];
        foreach (var fetch in fetches)
        {
            Assert.AreEqual(fetch.Address, machine.GetSnapshot(address).Signals[address].Value);
            machine.StepPpuDot();
            var pins = machine.GetSnapshot(data, readN).Signals;
            Assert.AreEqual(0U, pins[readN].Value);
            Assert.AreEqual(new SignalReading(fetch.Data, 0xFF, 0xFF, 0), pins[data]);
            machine.StepPpuDot();
            Assert.AreEqual(new SignalReading(fetch.LatchedValue, 0, fetch.KnownMask, 0),
                machine.GetSnapshot(fetch.Destination).Signals[fetch.Destination]);
        }

        const string attributeLow = "Rp2C02G.BackgroundAttributeLow";
        const string attributeHigh = "Rp2C02G.BackgroundAttributeHigh";
        const string patternLow = "Rp2C02G.BackgroundPatternLow";
        const string patternHigh = "Rp2C02G.BackgroundPatternHigh";
        const string quadrant = "Rp2C02G.FetchedAttributeQuadrantShift";
        Assert.AreEqual(329, machine.GetState().Dot);
        var shifters = machine.GetSnapshot(attributeLow, attributeHigh, patternLow, patternHigh, quadrant).Signals;
        Assert.AreEqual(new SignalReading(0, 0, 7, 0), shifters[quadrant]);
        Assert.AreEqual(0U, shifters[attributeLow].Value & 0xFF);
        Assert.AreEqual(0xFFU, shifters[attributeHigh].Value & 0xFF);
        Assert.AreEqual(0x80U, shifters[patternLow].Value & 0xFF);
        Assert.AreEqual(1U, shifters[patternHigh].Value & 0xFF);

        using ObservationReader<VideoEvent> video = machine.OpenVideoReader(16);
        machine.StepEdges(15 * 8);
        ObservationBatch<VideoEvent> pixels = video.ReadAvailable();
        Assert.AreEqual(0UL, pixels.DroppedCount);
        VideoEvent firstPixel = pixels.Records.First(record => record.Kind == VideoEventKind.Pixel);
        Assert.AreEqual((byte)0, firstPixel.X);
        Assert.AreEqual((byte)0, firstPixel.Y);
        Assert.AreEqual((byte)0x25, firstPixel.PaletteCode);

        MachineState nextQuadrant = machine.GetState();
        while (nextQuadrant.Scanline == 0 && nextQuadrant.Dot < 5)
            nextQuadrant = machine.StepPpuDot();
        Assert.AreEqual((0, 5), (nextQuadrant.Scanline, nextQuadrant.Dot));
        var nextAttributes = machine.GetSnapshot(quadrant, attributes).Signals;
        Assert.AreEqual(new SignalReading(2, 0, 7, 0), nextAttributes[quadrant]);
        Assert.AreEqual(new SignalReading(1, 0, 3, 0), nextAttributes[attributes]);
    }

    [TestMethod]
    public void SpriteObservationFollowsEvaluationAndFetchIntoTheNextScanline()
    {
        var chr = new byte[8_192];
        chr[0x10] = 0x80; // Tile 1, row 0, leftmost pixel opaque.
        chr[0x18] = 0x40; // High plane is opaque one pixel later.
        using var machine = StartMachine(
        [
            0x2C, 0x02, 0x20, 0x10, 0xFB,
            0x2C, 0x02, 0x20, 0x10, 0xFB,
            0xA9, 0x00, 0x8D, 0x03, 0x20,     // Select sprite 0.
            0xA9, 0x03, 0x8D, 0x04, 0x20,     // Y=3, tile 1, palette 1, X=6.
            0xA9, 0x01, 0x8D, 0x04, 0x20,
            0xA9, 0x01, 0x8D, 0x04, 0x20,
            0xA9, 0x06, 0x8D, 0x04, 0x20,
            0xA9, 0x3F, 0x8D, 0x06, 0x20,     // Sprite palette entry $3F15 = color $29.
            0xA9, 0x15, 0x8D, 0x06, 0x20,
            0xA9, 0x29, 0x8D, 0x07, 0x20,
            0xA9, 0x14, 0x8D, 0x01, 0x20,     // Enable sprites including the leftmost pixels.
            0x4C, 0x37, 0x80
        ], chrRom: chr);

        machine.StepEdges(1_437_000);
        AdvanceTo(3, 66);
        const string copyRemaining = "Rp2C02G.SpriteCopyBytesRemaining";
        const string secondaryIndex = "Rp2C02G.SecondaryOamEvaluationWriteIndex";
        const string evaluationStart = "Rp2C02G.SpriteEvaluationStartAddress";
        var acceptedY = machine.GetSnapshot(copyRemaining, secondaryIndex, evaluationStart).Signals;
        Assert.AreEqual(new SignalReading(3, 0, 3, 0), acceptedY[copyRemaining]);
        Assert.AreEqual(1U, acceptedY[secondaryIndex].Value);
        Assert.AreEqual(0U, acceptedY[evaluationStart].Value);
        AdvanceTo(3, 72);
        Assert.AreEqual(0U, machine.GetSnapshot(copyRemaining).Signals[copyRemaining].Value);
        CollectionAssert.AreEqual(new byte[] { 3, 1, 1, 6 },
            machine.InspectPhysicalMemory(MemoryRegion.SecondaryOam, 0, 4).Bytes.ToArray());

        AdvanceTo(3, 130);
        const string overflow = "Rp2C02G.SpriteOverflowCandidateFound";
        const string overflowCopy = "Rp2C02G.SpriteOverflowCopyBytesRemaining";
        var fullOam = machine.GetSnapshot(secondaryIndex, overflow, overflowCopy).Signals;
        Assert.AreEqual(32U, fullOam[secondaryIndex].Value);
        Assert.AreEqual(1U, fullOam[overflow].Value);
        Assert.AreEqual(3U, fullOam[overflowCopy].Value);
        AdvanceTo(3, 256);
        const string wrapped = "Rp2C02G.PrimaryOamScanWrapped";
        Assert.AreEqual(1U, machine.GetSnapshot(wrapped).Signals[wrapped].Value);

        const string outputActive = "Rp2C02G.SpriteOutput0.Active";
        const string outputSpriteZero = "Rp2C02G.SpriteOutput0.SpriteZero";
        const string xCounter = "Rp2C02G.SpriteOutput0.XCounter";
        const string attributes = "Rp2C02G.SpriteOutput0.Attributes";
        const string patternLow = "Rp2C02G.SpriteOutput0.PatternLow";
        const string patternHigh = "Rp2C02G.SpriteOutput0.PatternHigh";
        const string otherSpriteZero = "Rp2C02G.SpriteOutput1.SpriteZero";
        const string otherPatternLow = "Rp2C02G.SpriteOutput1.PatternLow";
        using TraceCapture spriteOutput = machine.CreateTraceCapture(
            [outputActive, outputSpriteZero, xCounter, attributes, patternLow, patternHigh], 64);

        AdvanceTo(3, 261);
        const string slot = "Rp2C02G.SpriteFetchSlot";
        const string fetchY = "Rp2C02G.SpriteFetchY";
        const string fetchTile = "Rp2C02G.SpriteFetchTile";
        const string address = "Rp2C02G.MemoryAddress";
        var fetch = machine.GetSnapshot(slot, fetchY, fetchTile, address).Signals;
        Assert.AreEqual(0U, fetch[slot].Value);
        Assert.AreEqual(3U, fetch[fetchY].Value);
        Assert.AreEqual(1U, fetch[fetchTile].Value);
        Assert.AreEqual(0x10U, fetch[address].Value);
        Assert.AreEqual(0U, machine.GetSnapshot(patternLow).Signals[patternLow].Value);
        AdvanceTo(3, 265);
        Assert.AreEqual(new SignalReading(1, 0, 7, 0), machine.GetSnapshot(slot).Signals[slot]);
        var loadedOutput = machine.GetSnapshot(outputActive, outputSpriteZero, xCounter, attributes,
            patternLow, patternHigh, otherSpriteZero, otherPatternLow).Signals;
        Assert.AreEqual(new SignalReading(1, 0, 1, 0), loadedOutput[outputActive]);
        Assert.AreEqual(new SignalReading(1, 0, 1, 0), loadedOutput[outputSpriteZero]);
        Assert.AreEqual(new SignalReading(1, 0, 0xFF, 0), loadedOutput[attributes]);
        Assert.AreEqual(new SignalReading(6, 0, 0xFF, 0), loadedOutput[xCounter]);
        Assert.AreEqual(new SignalReading(0x80, 0, 0xFF, 0), loadedOutput[patternLow]);
        Assert.AreEqual(new SignalReading(0x40, 0, 0xFF, 0), loadedOutput[patternHigh]);
        Assert.AreEqual(0U, loadedOutput[otherSpriteZero].Value);
        Assert.AreEqual(0U, loadedOutput[otherPatternLow].Value);

        using ObservationReader<VideoEvent> video = machine.OpenVideoReader(16);
        AdvanceTo(4, 6);
        var readyToShift = machine.GetSnapshot(xCounter, patternLow, patternHigh).Signals;
        Assert.AreEqual(0U, readyToShift[xCounter].Value);
        Assert.AreEqual(0x80U, readyToShift[patternLow].Value);
        Assert.AreEqual(0x40U, readyToShift[patternHigh].Value);
        AdvanceTo(4, 7);
        ObservationBatch<VideoEvent> pixels = video.ReadAvailable();
        Assert.AreEqual(0UL, pixels.DroppedCount);
        VideoEvent spritePixel = pixels.Records.Single(record => record.Kind == VideoEventKind.Pixel && record.X == 6);
        Assert.AreEqual((byte)4, spritePixel.Y);
        Assert.AreEqual((byte)0x29, spritePixel.PaletteCode);
        ObservationBatch<TraceRecord> outputChanges = spriteOutput.ReadAvailable();
        Assert.AreEqual(0UL, outputChanges.DroppedCount);
        Assert.AreEqual(0U, outputChanges.Records.Single(record => record.SignalId == patternLow
            && record.Edge == spritePixel.Edge).Reading.Value);
        Assert.AreEqual(0x80U, outputChanges.Records.Single(record => record.SignalId == patternHigh
            && record.Edge == spritePixel.Edge).Reading.Value);

        // The new pattern bytes remain visible through every sub-dot transition after the shift.
        for (int transition = 1; transition < 8; transition++)
        {
            machine.StepEdges(1);
            MachineSnapshot heldOutput = machine.GetSnapshot(patternLow, patternHigh);
            Assert.AreEqual(spritePixel.Edge + (ulong)transition, heldOutput.State.Edge);
            Assert.AreEqual((4, 7), (heldOutput.State.Scanline, heldOutput.State.Dot));
            Assert.AreEqual(new SignalReading(0, 0, 0xFF, 0), heldOutput.Signals[patternLow]);
            Assert.AreEqual(new SignalReading(0x80, 0, 0xFF, 0), heldOutput.Signals[patternHigh]);
        }

        void AdvanceTo(int scanline, int dot)
        {
            MachineState raster = machine.GetState();
            for (int waited = 0; waited < 700 && (raster.Scanline, raster.Dot) != (scanline, dot); waited++)
                raster = machine.StepPpuDot();
            Assert.AreEqual((scanline, dot), (raster.Scanline, raster.Dot));
        }
    }

    [TestMethod]
    [DataRow(true, 0xFFFA, 0x8100)]
    [DataRow(false, 0xFFFE, 0x8004)]
    public void CpuInterruptObservationDistinguishesTheRequestPollAndVectorReads(bool nmi, int expectedVector,
        int expectedHandler)
    {
        // The IRQ fixture executes CLI, loops, and keeps I set on arrival at its handler.
        using var machine = nmi ? FixtureObservations.CreateMachine()
            : StartMachine([0x58, 0x4C, 1, 0x80, 0x4C, 4, 0x80], irqVector: (ushort)expectedHandler);
        if (nmi)
        {
            machine.InsertCartridge(ReferenceBoardTests.CreateProgramCartridge());
            machine.PowerOn();
        }

        const string vector = "Rp2A03G.SelectedInterruptVector";
        const string cpuAddress = "Board.CpuAddress";
        const string pc = "Rp2A03G.PC";
        string sampled = nmi ? "Rp2A03G.NmiEdgePending" : "Rp2A03G.IrqLevelSampled";
        string accepted = nmi ? "Rp2A03G.NmiAccepted" : "Rp2A03G.IrqAccepted";
        string source = nmi ? "Rp2A03G.NmiN" : "Apu.FrameIrqRequested";
        // The NMI fixture enables NMI after reading and clearing the second vblank flag.
        // Its first request therefore comes at the third vblank.
        machine.StepEdges(nmi ? 2_080_000 : 710_000);
        using var trace = machine.CreateTraceCapture([source, sampled, accepted, vector, cpuAddress, pc], 4_096);
        machine.StepEdges(25_000);

        ObservationBatch<TraceRecord> batch = trace.ReadAvailable();
        Assert.AreEqual(0UL, batch.DroppedCount);
        TraceRecord requested = batch.Records.First(record => record.SignalId == source && record.Reading.Value == (nmi ? 0U : 1U));
        TraceRecord captured = batch.Records.First(record => record.SignalId == sampled && record.Reading.Value == 1);
        TraceRecord polled = batch.Records.First(record => record.SignalId == accepted && record.Reading.Value == 1);
        Assert.AreEqual(default(SignalReading), batch.Records.First(record => record.SignalId == vector).Reading);
        TraceRecord selected = batch.Records.Single(record => record.SignalId == vector && record.Reading.KnownMask != 0);
        Assert.AreEqual(new SignalReading((uint)expectedVector, 0, 0xFFFF, 0), selected.Reading);
        Assert.IsTrue(requested.Edge <= captured.Edge && captured.Edge <= polled.Edge && polled.Edge < selected.Edge);
        Assert.IsTrue(batch.Records.Any(record => record.SignalId == accepted && record.Edge > polled.Edge
            && record.Edge < selected.Edge && record.Reading.Value == 0));

        TraceRecord lowRead = batch.Records.First(record => record.SignalId == cpuAddress && record.Reading.Value == (uint)expectedVector);
        TraceRecord highRead = batch.Records.First(record => record.SignalId == cpuAddress && record.Reading.Value == (uint)(expectedVector + 1));
        TraceRecord handler = batch.Records.First(record => record.SignalId == pc && record.Reading.Value == (uint)expectedHandler);
        Assert.IsTrue(selected.Edge < lowRead.Edge && lowRead.Edge < highRead.Edge && highRead.Edge < handler.Edge);
        Assert.IsTrue(batch.Records.Any(record => record.SignalId == vector && record.Edge == handler.Edge && record.Reading == default));
    }

    [TestMethod]
    public void OamTraceSeparatesHeldCoreAddressFromExternalReadAndWritePins()
    {
        using var machine = StartMachine([0xA9, 0x02, 0x8D, 0x14, 0x40, 0x4C, 0x05, 0x80]);
        const string externalAddress = "Board.CpuAddress";
        const string coreAddress = "Rp2A03G.CoreBusAddress";
        const string coreHeld = "Rp2A03G.CoreReadHeld";
        const string oamRead = "Rp2A03G.OamDmaReading";
        const string oamWrite = "Rp2A03G.OamDmaWriting";
        string[] signals = [externalAddress, coreAddress, coreHeld, oamRead, oamWrite];
        using var trace = machine.CreateTraceCapture(signals, 64, new TraceTrigger(oamRead, TraceTriggerKind.Rising, 1));
        machine.StepEdges(400);
        ObservationBatch<TraceRecord> batch = trace.ReadAvailable();
        TraceRecord read = batch.Records.Single(record => record.Kind == TraceRecordKind.Trigger
            && record.SignalId == externalAddress);
        Assert.AreEqual(0x0200U, read.Reading.Value);
        Assert.IsTrue(batch.Records.Any(record => record.Edge == read.Edge && record.SignalId == coreAddress
            && record.Reading.Value == 0x8005));
        Assert.IsTrue(batch.Records.Any(record => record.Edge == read.Edge && record.SignalId == coreHeld
            && record.Reading.Value == 1));
        Assert.IsTrue(batch.Records.Any(record => record.Edge == read.Edge + 24 && record.SignalId == externalAddress
            && record.Reading.Value == 0x2004));
        Assert.IsTrue(batch.Records.Any(record => record.Edge == read.Edge + 24 && record.SignalId == oamWrite
            && record.Reading.Value == 1));
        Assert.IsFalse(batch.Records.Any(record => record.Edge > read.Edge && record.SignalId == coreAddress));
    }

    [TestMethod]
    public void DmaObservationShowsTheOamOffsetHeldAcrossADmcGet()
    {
        using var machine = StartMachine(
        [
            0xA9, 0x5A, 0x8D, 0x00, 0x02,  // Put a distinguishable byte at the OAM source.
            0xA9, 0x0F, 0x8D, 0x10, 0x40,  // Fastest DMC rate.
            0xA9, 0x01, 0x8D, 0x13, 0x40,  // 17-byte DMC sample.
            0xA9, 0x10, 0x8D, 0x15, 0x40,  // Start DMC playback.
            0xA2, 0x60, 0xCA, 0xD0, 0xFD,  // Delay OAM DMA until the next DMC fetch will overlap it.
            0xA9, 0x02, 0x8D, 0x14, 0x40,
            0x4C, 0x1E, 0x80
        ]);
        const string address = "Board.CpuAddress";
        const string page = "Rp2A03G.OamDmaSourcePage";
        const string offset = "Rp2A03G.OamDmaSourceOffset";
        const string buffer = "Rp2A03G.OamDmaBufferedByte";
        const string read = "Rp2A03G.OamDmaReading";
        const string write = "Rp2A03G.OamDmaWriting";
        const string dmcRead = "Rp2A03G.DmcDmaReading";
        const string dmcGetPending = "Rp2A03G.DmcSampleGetPending";
        machine.StepEdges(11_000);
        using var trace = machine.CreateTraceCapture([address, page, offset, buffer, read, write, dmcRead, dmcGetPending], 4_096);
        machine.StepEdges(16_000);

        ObservationBatch<TraceRecord> traceBatch = trace.ReadAvailable();
        Assert.AreEqual(0UL, traceBatch.DroppedCount);
        IReadOnlyList<TraceRecord> samples = traceBatch.Records;
        Assert.AreEqual(default(SignalReading), samples.First(record => record.SignalId == offset).Reading);
        TraceRecord firstOamRead = samples.First(record => record.SignalId == read && record.Reading.Value == 1);
        Assert.AreEqual(2U, ReadingAt(page, firstOamRead.Edge).Value);
        Assert.AreEqual(new SignalReading(0, 0, 0xFF, 0), ReadingAt(offset, firstOamRead.Edge));
        TraceRecord firstOamPut = samples.First(record => record.SignalId == write && record.Reading.Value == 1);
        Assert.AreEqual(new SignalReading(0x5A, 0, 0xFF, 0), ReadingAt(buffer, firstOamPut.Edge));
        Assert.AreEqual(0x2004U, ReadingAt(address, firstOamPut.Edge).Value);

        TraceRecord overlappingGet = samples.First(record => record.Edge > firstOamPut.Edge
            && record.SignalId == dmcRead && record.Reading.Value == 1 && ReadingAt(offset, record.Edge).KnownMask == 0xFF);
        SignalReading retryOffset = ReadingAt(offset, overlappingGet.Edge);
        Assert.AreEqual(1U, ReadingAt(dmcGetPending, overlappingGet.Edge).Value);
        Assert.AreEqual(0xC001U, ReadingAt(address, overlappingGet.Edge).Value);
        Assert.AreEqual(default(SignalReading), ReadingAt(buffer, overlappingGet.Edge));
        TraceRecord resumedOamRead = samples.First(record => record.Edge > overlappingGet.Edge
            && record.SignalId == read && record.Reading.Value == 1);
        Assert.AreEqual(retryOffset, ReadingAt(offset, resumedOamRead.Edge));
        Assert.IsFalse(samples.Any(record => record.SignalId == offset
            && record.Edge > overlappingGet.Edge && record.Edge <= resumedOamRead.Edge));
        Assert.AreEqual(0x0200U + retryOffset.Value, ReadingAt(address, resumedOamRead.Edge).Value);
        Assert.AreEqual(0U, ReadingAt(dmcGetPending, resumedOamRead.Edge).Value);
        Assert.AreEqual(default(SignalReading), samples.Last(record => record.SignalId == offset).Reading);

        SignalReading ReadingAt(string id, ulong edge) => samples.Last(record => record.SignalId == id && record.Edge <= edge).Reading;
    }

    [TestMethod]
    public void PulseObservationTracesTheProgrammedPeriodThroughDividerAndDutyToOutput()
    {
        using var machine = StartMachine(
        [
            0xA9, 0x01, 0x8D, 0x15, 0x40,        // Enable pulse 1 only.
            0xA9, 0xDF, 0x8D, 0x00, 0x40,        // Duty 3, constant volume 15.
            0xA9, 0x10, 0x8D, 0x02, 0x40,        // Program pulse 1 timer period 16.
            0xA9, 0x18, 0x8D, 0x03, 0x40,        // Reset duty and load length 2.
            0xA9, 0x21, 0x8D, 0x06, 0x40,        // Program pulse 2 without enabling it.
            0x4C, 0x19, 0x80                     // JMP $8019
        ]);
        const string pulse1Divider = "Apu.Pulse1.TimerDivider";
        const string pulse1Duty = "Apu.Pulse1.DutyIndex";
        const string pulse1Level = "Apu.Pulse1Level";
        using var trace = machine.CreateTraceCapture([pulse1Divider, pulse1Duty, pulse1Level], 128);
        machine.StepEdges(2_500);

        var batch = trace.ReadAvailable();
        Assert.AreEqual(0UL, batch.DroppedCount);
        TraceRecord enabledOutput = batch.Records.First(record => record.SignalId == pulse1Level && record.Reading.Value == 15);
        TraceRecord dutyWrap = batch.Records.First(record => record.Edge > enabledOutput.Edge
            && record.SignalId == pulse1Duty && record.Reading.Value == 7);
        Assert.IsTrue(batch.Records.Any(record => record.Edge == dutyWrap.Edge
            && record.SignalId == pulse1Divider && record.Reading.Value == 16));
        Assert.IsTrue(batch.Records.Any(record => record.Edge == dutyWrap.Edge
            && record.SignalId == pulse1Level && record.Reading.Value == 0));

        var registers = machine.GetSnapshot("Apu.Pulse1.TimerPeriod", "Apu.Pulse1.LengthCounter",
            "Apu.Pulse2.TimerPeriod", "Apu.Pulse2.LengthCounter", "Apu.Pulse2Level").Signals;
        Assert.AreEqual(new SignalReading(16, 0, 0x07FF, 0), registers["Apu.Pulse1.TimerPeriod"]);
        Assert.AreEqual(2U, registers["Apu.Pulse1.LengthCounter"].Value);
        Assert.AreEqual(33U, registers["Apu.Pulse2.TimerPeriod"].Value);
        Assert.AreEqual(0U, registers["Apu.Pulse2.LengthCounter"].Value);
        Assert.AreEqual(0U, registers["Apu.Pulse2Level"].Value);
    }

    [TestMethod]
    public void PulseObservationDistinguishesEnvelopeDecayFromSweepMuting()
    {
        using var machine = StartMachine(
        [
            0xA9, 0x03, 0x8D, 0x15, 0x40,                    // Enable both pulse length counters.
            0xA9, 0xA0, 0x8D, 0x00, 0x40, 0x8D, 0x04, 0x40,  // Duty 2, looping envelope, period 0.
            0xA9, 0xB9, 0x8D, 0x01, 0x40, 0x8D, 0x05, 0x40,  // Sweep enabled, negate, shift 1.
            0xA9, 0x10, 0x8D, 0x02, 0x40, 0x8D, 0x06, 0x40,  // Timer period 16 on both channels.
            0xA9, 0x18, 0x8D, 0x03, 0x40, 0x8D, 0x07, 0x40,
            0x4C, 0x25, 0x80
        ]);
        const string pulse1Target = "Apu.Pulse1.SweepTarget";
        const string pulse2Target = "Apu.Pulse2.SweepTarget";
        const string pulse1Period = "Apu.Pulse1.TimerPeriod";
        const string pulse2Period = "Apu.Pulse2.TimerPeriod";
        const string pulse1Mute = "Apu.Pulse1.SweepMutes";
        const string pulse2Mute = "Apu.Pulse2.SweepMutes";
        const string pulse1Duty = "Apu.Pulse1.DutyHigh";
        const string pulse1Level = "Apu.Pulse1Level";
        const string pulse2Level = "Apu.Pulse2Level";
        const string envelopeDecay = "Apu.Pulse1.EnvelopeDecayLevel";
        const string envelopeRestart = "Apu.Pulse1.EnvelopeRestartPending";
        const string sweepReload = "Apu.Pulse1.SweepReloadPending";
        const string sweepDivider = "Apu.Pulse1.SweepDivider";
        machine.StepEdges(1_200);
        var before = machine.GetSnapshot(pulse1Target, pulse2Target, envelopeRestart, sweepReload).Signals;
        Assert.AreEqual(new SignalReading(7, 0, 0xFFF, 0), before[pulse1Target]);
        Assert.AreEqual(new SignalReading(8, 0, 0xFFF, 0), before[pulse2Target]);
        Assert.AreEqual(1U, before[envelopeRestart].Value);
        Assert.AreEqual(1U, before[sweepReload].Value);

        using var trace = machine.CreateTraceCapture([pulse1Period, pulse2Period, pulse1Mute, pulse2Mute, pulse1Duty,
            pulse1Level, pulse2Level, envelopeDecay, envelopeRestart, sweepReload, sweepDivider], 2_048);
        machine.StepEdges(360_000);
        ObservationBatch<TraceRecord> batch = trace.ReadAvailable();
        Assert.AreEqual(0UL, batch.DroppedCount);
        TraceRecord envelopeLoaded = batch.Records.Single(record => record.SignalId == envelopeDecay && record.Reading.Value == 15);
        Assert.IsTrue(batch.Records.Any(record => record.Edge == envelopeLoaded.Edge
            && record.SignalId == envelopeRestart && record.Reading.Value == 0));
        TraceRecord muted = batch.Records.Single(record => record.SignalId == pulse1Mute && record.Reading.Value == 1);
        Assert.IsTrue(muted.Edge > envelopeLoaded.Edge);
        Assert.IsTrue(batch.Records.Any(record => record.Edge == muted.Edge
            && record.SignalId == pulse1Period && record.Reading.Value == 7));
        Assert.IsTrue(batch.Records.Any(record => record.Edge == muted.Edge
            && record.SignalId == pulse2Period && record.Reading.Value == 8));
        Assert.IsTrue(batch.Records.Any(record => record.Edge == muted.Edge
            && record.SignalId == sweepDivider && record.Reading.Value == 3));
        Assert.IsTrue(batch.Records.Any(record => record.Edge == muted.Edge
            && record.SignalId == sweepReload && record.Reading.Value == 0));
        Assert.AreEqual(0U, batch.Records.Single(record => record.SignalId == pulse2Mute).Reading.Value);
        TraceRecord highWhileMuted = batch.Records.First(record => record.Edge > muted.Edge
            && record.SignalId == pulse1Duty && record.Reading.Value == 1);
        Assert.AreEqual(0U, batch.Records.Last(record => record.Edge <= highWhileMuted.Edge
            && record.SignalId == pulse1Level).Reading.Value);
        Assert.IsTrue(batch.Records.Any(record => record.Edge > muted.Edge && record.SignalId == pulse2Level && record.Reading.Value == 14));
    }

    [TestMethod]
    public void ApuProgrammedControlsExplainTheLiveChannelCounters()
    {
        using var machine = StartMachine(
        [
            0xA9, 0x0D, 0x8D, 0x15, 0x40,        // Enable pulse 1, triangle and noise length reloads.
            0xA9, 0xBB, 0x8D, 0x00, 0x40,        // Pulse 1 duty 2, halt, constant volume 11.
            0xA9, 0xB9, 0x8D, 0x01, 0x40,        // Enable sweep with reload 3, negate and shift 1.
            0xA9, 0x43, 0x8D, 0x04, 0x40,        // Pulse 2 duty 1, envelope period 3.
            0xA9, 0x22, 0x8D, 0x05, 0x40,        // Disabled sweep with reload 2 and shift 2.
            0xA9, 0x82, 0x8D, 0x08, 0x40,        // Hold the triangle's linear reload flag.
            0xA9, 0x2A, 0x8D, 0x0C, 0x40,        // Loop noise envelope with period 10.
            0xA9, 0x18, 0x8D, 0x0F, 0x40,        // Noise length 2 and envelope restart.
            0xA9, 0xCF, 0x8D, 0x10, 0x40,        // DMC IRQ enable, loop and rate index 15.
            0x4C, 0x2D, 0x80
        ]);
        machine.StepEdges(3_000);
        IReadOnlyDictionary<string, SignalReading> controls = machine.GetSnapshot().Signals;
        ExpectPulse("Pulse1", duty: 2, lengthEnabled: 1, lengthHalted: 1, constantVolume: 1,
            envelopeValue: 11, sweepEnabled: 1, sweepReload: 3, sweepNegate: 1, sweepShift: 1);
        ExpectPulse("Pulse2", duty: 1, lengthEnabled: 0, lengthHalted: 0, constantVolume: 0,
            envelopeValue: 3, sweepEnabled: 0, sweepReload: 2, sweepNegate: 0, sweepShift: 2);
        Expect("Triangle.LengthEnabled", 1, 1);
        Expect("Triangle.LengthHalted", 1, 1);
        Expect("Noise.LengthEnabled", 1, 1);
        Expect("Noise.LengthHalted", 1, 1);
        Expect("Noise.EnvelopePeriodOrConstantVolume", 10, 0xF);
        Expect("Noise.EnvelopeConstantVolumeSelected", 0, 1);
        Expect("Noise.EnvelopeRestartPending", 1, 1);
        Expect("Dmc.RateIndex", 15, 0xF);
        Expect("Dmc.InterruptEnabled", 1, 1);
        Expect("Dmc.LoopSample", 1, 1);

        machine.StepEdges(180_000);
        controls = machine.GetSnapshot().Signals;
        Expect("Noise.EnvelopeRestartPending", 0, 1);
        Expect("Noise.EnvelopeDivider", 10, 0xF);
        Expect("Noise.EnvelopeDecayLevel", 15, 0xF);
        Expect("Noise.EnvelopeLevel", 15, 0xF);

        void Expect(string name, uint value, uint knownMask) =>
            Assert.AreEqual(new SignalReading(value, 0, knownMask, 0), controls[$"Apu.{name}"], name);

        void ExpectPulse(string pulse, uint duty, uint lengthEnabled, uint lengthHalted, uint constantVolume,
            uint envelopeValue, uint sweepEnabled, uint sweepReload, uint sweepNegate, uint sweepShift)
        {
            Expect($"{pulse}.DutySelection", duty, 3);
            Expect($"{pulse}.LengthEnabled", lengthEnabled, 1);
            Expect($"{pulse}.LengthHalted", lengthHalted, 1);
            Expect($"{pulse}.EnvelopeConstantVolumeSelected", constantVolume, 1);
            Expect($"{pulse}.EnvelopePeriodOrConstantVolume", envelopeValue, 0xF);
            Expect($"{pulse}.SweepEnabled", sweepEnabled, 1);
            Expect($"{pulse}.SweepDividerReload", sweepReload, 7);
            Expect($"{pulse}.SweepNegate", sweepNegate, 1);
            Expect($"{pulse}.SweepShift", sweepShift, 7);
        }
    }

    [TestMethod]
    public void TriangleObservationFollowsQuarterFrameReloadToTheFirstDacStep()
    {
        using var machine = StartMachine(
        [
            0xA9, 0x04, 0x8D, 0x15, 0x40,        // Enable the triangle length counter.
            0xA9, 0x02, 0x8D, 0x08, 0x40,        // Linear reload value 2, halt clear.
            0xA9, 0x03, 0x8D, 0x0A, 0x40,        // Timer period 3.
            0xA9, 0x18, 0x8D, 0x0B, 0x40,        // Length 2, request linear reload.
            0x4C, 0x14, 0x80
        ]);
        const string divider = "Apu.Triangle.TimerDivider";
        const string reload = "Apu.Triangle.LinearReloadPending";
        const string linear = "Apu.Triangle.LinearCounter";
        const string sequence = "Apu.Triangle.SequenceIndex";
        const string level = "Apu.TriangleLevel";
        machine.StepEdges(178_000);
        var start = machine.GetSnapshot("Apu.Triangle.TimerPeriod", "Apu.Triangle.LinearReloadValue",
            "Apu.Triangle.LengthCounter", reload, linear, sequence, level).Signals;
        Assert.AreEqual(new SignalReading(3, 0, 0x7FF, 0), start["Apu.Triangle.TimerPeriod"]);
        Assert.AreEqual(2U, start["Apu.Triangle.LinearReloadValue"].Value);
        Assert.AreEqual(2U, start["Apu.Triangle.LengthCounter"].Value);
        Assert.AreEqual(1U, start[reload].Value);
        Assert.AreEqual(0U, start[linear].Value);
        Assert.AreEqual(0U, start[sequence].Value);
        Assert.AreEqual(15U, start[level].Value);

        using var trace = machine.CreateTraceCapture([divider, reload, linear, sequence, level], 256);
        machine.StepEdges(3_200);
        ObservationBatch<TraceRecord> batch = trace.ReadAvailable();
        Assert.AreEqual(0UL, batch.DroppedCount);
        TraceRecord loaded = batch.Records.Single(record => record.SignalId == linear && record.Reading.Value == 2);
        TraceRecord advanced = batch.Records.First(record => record.SignalId == sequence && record.Reading.Value == 1);
        Assert.IsTrue(batch.Records.Any(record => record.Edge == loaded.Edge && record.SignalId == reload && record.Reading.Value == 0));
        Assert.IsTrue(advanced.Edge >= loaded.Edge);
        Assert.IsTrue(batch.Records.Any(record => record.Edge == advanced.Edge && record.SignalId == divider && record.Reading.Value == 3));
        Assert.IsTrue(batch.Records.Any(record => record.Edge == advanced.Edge && record.SignalId == level && record.Reading.Value == 14));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void NoiseObservationLinksTheSelectedFeedbackTapToTheOutputGate(bool shortMode)
    {
        using var machine = StartMachine(
        [
            0xA9, 0x08, 0x8D, 0x15, 0x40,        // Enable the noise length counter.
            0xA9, 0x1A, 0x8D, 0x0C, 0x40,        // Constant volume 10.
            0xA9, shortMode ? (byte)0x82 : (byte)0x02, 0x8D, 0x0E, 0x40,
            0xA9, 0x18, 0x8D, 0x0F, 0x40,        // Load length 2.
            0x4C, 0x14, 0x80
        ]);
        const string shiftRegister = "Apu.Noise.ShiftRegister";
        const string divider = "Apu.Noise.TimerDivider";
        const string level = "Apu.NoiseLevel";
        machine.StepEdges(1_000);
        var start = machine.GetSnapshot("Apu.Noise.PeriodIndex", "Apu.Noise.ShortMode",
            "Apu.Noise.EnvelopeLevel", "Apu.Noise.LengthCounter").Signals;
        Assert.AreEqual(2U, start["Apu.Noise.PeriodIndex"].Value);
        Assert.AreEqual(shortMode ? 1U : 0U, start["Apu.Noise.ShortMode"].Value);
        Assert.AreEqual(10U, start["Apu.Noise.EnvelopeLevel"].Value);
        Assert.AreEqual(2U, start["Apu.Noise.LengthCounter"].Value);

        using var trace = machine.CreateTraceCapture([shiftRegister, divider, level], 512);
        machine.StepEdges(8_000);
        ObservationBatch<TraceRecord> batch = trace.ReadAvailable();
        Assert.AreEqual(0UL, batch.DroppedCount);
        TraceRecord[] shifts = batch.Records.Where(record => record.SignalId == shiftRegister).ToArray();
        bool reachedDifferentFeedbackTaps = false;
        foreach ((TraceRecord before, TraceRecord after) in shifts.Zip(shifts.Skip(1)))
        {
            uint previous = before.Reading.Value;
            uint feedback = (previous ^ (previous >> (shortMode ? 6 : 1))) & 1;
            Assert.AreEqual(new SignalReading((previous >> 1) | (feedback << 14), 0, 0x7FFF, 0), after.Reading);
            Assert.IsTrue(batch.Records.Any(record => record.Edge == after.Edge && record.SignalId == divider && record.Reading.Value == 7));
            uint expectedLevel = (after.Reading.Value & 1) == 0 ? 10U : 0U;
            Assert.AreEqual(expectedLevel, batch.Records.Last(record => record.SignalId == level && record.Edge <= after.Edge).Reading.Value);
            reachedDifferentFeedbackTaps |= ((previous >> 1) & 1) != ((previous >> 6) & 1);
        }
        Assert.IsTrue(reachedDifferentFeedbackTaps);
    }

    [TestMethod]
    [DataRow(0x40, false)]
    [DataRow(0xC0, true)]
    public void FrameIrqObservationDistinguishesAnInhibitedStatusFromACpuRequest(int frameControl, bool fiveStep)
    {
        using var machine = StartMachine([0xA9, (byte)frameControl, 0x8D, 0x17, 0x40, 0x4C, 0x05, 0x80]);
        const string status = "Apu.FrameIrqStatus";
        const string request = "Apu.FrameIrqRequested";
        const string inhibit = "Apu.FrameIrqInhibited";
        const string mode = "Apu.FrameFiveStepMode";
        const string programmedMode = "Apu.FrameProgrammedFiveStepMode";
        const string restartDelay = "Apu.FrameRestartCyclesRemaining";
        using var trace = machine.CreateTraceCapture([status, request, inhibit, mode, programmedMode, restartDelay], 32);
        machine.StepEdges(730_000);
        var batch = trace.ReadAvailable();

        Assert.AreEqual(0UL, batch.DroppedCount);
        uint[] expectedStatus = fiveStep ? [0] : [0, 1, 0];
        uint[] expectedMode = fiveStep ? [0, 1] : [0];
        CollectionAssert.AreEqual(expectedStatus, batch.Records
            .Where(record => record.SignalId == status).Select(record => record.Reading.Value).ToArray());
        Assert.AreEqual(0U, batch.Records.Single(record => record.SignalId == request).Reading.Value);
        CollectionAssert.AreEqual(expectedMode, batch.Records
            .Where(record => record.SignalId == mode).Select(record => record.Reading.Value).ToArray());
        Assert.AreEqual(1U, batch.Records.Last(record => record.SignalId == inhibit).Reading.Value);
        TraceRecord inhibitWrite = batch.Records.Single(record => record.SignalId == inhibit && record.Reading.Value == 1);
        TraceRecord delayStart = batch.Records.First(record => record.SignalId == restartDelay && record.Reading.Value != 0);
        TraceRecord delayEnd = batch.Records.Last(record => record.SignalId == restartDelay);
        Assert.AreEqual(inhibitWrite.Edge, delayStart.Edge);
        Assert.IsTrue(delayStart.Reading.Value is 3 or 4);
        Assert.AreEqual(0U, delayEnd.Reading.Value);
        Assert.AreEqual(24UL * delayStart.Reading.Value, delayEnd.Edge - delayStart.Edge);
        if (fiveStep)
        {
            Assert.AreEqual(delayStart.Edge, batch.Records.Single(record => record.SignalId == programmedMode && record.Reading.Value == 1).Edge);
            Assert.AreEqual(delayEnd.Edge, batch.Records.Single(record => record.SignalId == mode && record.Reading.Value == 1).Edge);
        }
    }

    [TestMethod]
    public void DmcObservationFollowsTheTerminalFetchThroughTheBufferToTheDac()
    {
        var program = new byte[0x41];
        byte[] initialWrites =
        [
            0xA9, 0x8F, 0x8D, 0x10, 0x40,        // Enable IRQ and select the fastest DMC rate.
            0xA9, 0x20, 0x8D, 0x11, 0x40,        // Seed the DAC at $20.
            0xA9, 0x01, 0x8D, 0x12, 0x40,        // Sample begins at $C040.
            0xA9, 0x10, 0x8D, 0x15, 0x40,        // Enable the default one-byte sample.
            0x4C, 0x14, 0x80
        ];
        initialWrites.CopyTo(program, 0);
        program[0x40] = 1;
        using var machine = StartMachine(program);
        const string buffer = "Apu.Dmc.SampleBuffer";
        const string shiftRegister = "Apu.Dmc.OutputShiftRegister";
        const string silent = "Apu.Dmc.OutputSilent";
        const string readerAddress = "Apu.Dmc.ReaderAddress";
        const string remaining = "Apu.Dmc.BytesRemaining";
        const string irq = "Apu.DmcIrqRequested";
        const string level = "Apu.DmcLevel";
        using var trace = machine.CreateTraceCapture([buffer, shiftRegister, silent, readerAddress, remaining, irq, level], 64);
        machine.StepEdges(24_000);

        ObservationBatch<TraceRecord> batch = trace.ReadAvailable();
        Assert.AreEqual(0UL, batch.DroppedCount);
        Assert.AreEqual(default(SignalReading), batch.Records.First(record => record.SignalId == buffer).Reading);
        TraceRecord fetched = batch.Records.Single(record => record.SignalId == buffer && record.Reading.KnownMask == 0xFF);
        Assert.AreEqual(new SignalReading(1, 0, 0xFF, 0), fetched.Reading);
        Assert.IsTrue(batch.Records.Any(record => record.Edge == fetched.Edge && record.SignalId == readerAddress && record.Reading.Value == 0xC041));
        Assert.IsTrue(batch.Records.Any(record => record.Edge == fetched.Edge && record.SignalId == remaining && record.Reading.Value == 0));
        Assert.IsTrue(batch.Records.Any(record => record.Edge == fetched.Edge && record.SignalId == irq && record.Reading.Value == 1));

        TraceRecord reloaded = batch.Records.Single(record => record.SignalId == shiftRegister && record.Reading.Value == 1);
        Assert.IsTrue(reloaded.Edge > fetched.Edge);
        Assert.IsTrue(batch.Records.Any(record => record.Edge == reloaded.Edge && record.SignalId == buffer && record.Reading == default));
        Assert.IsTrue(batch.Records.Any(record => record.Edge == reloaded.Edge && record.SignalId == silent && record.Reading.Value == 0));
        TraceRecord firstDelta = batch.Records.First(record => record.SignalId == level && record.Edge > reloaded.Edge);
        Assert.AreEqual(0x22U, firstDelta.Reading.Value);
        Assert.IsTrue(batch.Records.Any(record => record.Edge == firstDelta.Edge && record.SignalId == shiftRegister && record.Reading.Value == 0));

        var programmed = machine.GetSnapshot("Apu.Dmc.SampleStartAddress", "Apu.Dmc.SampleLength").Signals;
        Assert.AreEqual(0xC040U, programmed["Apu.Dmc.SampleStartAddress"].Value);
        Assert.AreEqual(new SignalReading(1, 0, 0xFFF, 0), programmed["Apu.Dmc.SampleLength"]);
    }

    [TestMethod]
    public void DmcTimerTraceDistinguishesTheProgrammedRateFromTheLiveDivider()
    {
        using var machine = StartMachine([0xA9, 0x0F, 0x8D, 0x10, 0x40, 0x4C, 0x05, 0x80]);
        const string reloadPeriod = "Apu.DmcReloadPeriodCpuCycles";
        const string timerRemaining = "Apu.DmcTimerCyclesRemaining";
        const string bitsRemaining = "Apu.DmcBitsRemaining";
        using var trace = machine.CreateTraceCapture([reloadPeriod, timerRemaining, bitsRemaining], 512);
        machine.StepEdges(11_000);

        ObservationBatch<TraceRecord> batch = trace.ReadAvailable();
        Assert.AreEqual(0UL, batch.DroppedCount);
        TraceRecord rateWrite = batch.Records.Single(record => record.SignalId == reloadPeriod && record.Kind == TraceRecordKind.Change);
        Assert.AreEqual(54U, rateWrite.Reading.Value);
        TraceRecord dividerOnWrite = batch.Records.Single(record => record.SignalId == timerRemaining && record.Edge == rateWrite.Edge);
        Assert.IsGreaterThan(54U, dividerOnWrite.Reading.Value);

        TraceRecord bitClock = batch.Records.First(record => record.SignalId == bitsRemaining && record.Kind == TraceRecordKind.Change);
        Assert.AreEqual(7U, bitClock.Reading.Value);
        Assert.IsGreaterThan(rateWrite.Edge, bitClock.Edge);
        TraceRecord dividerAtExpiry = batch.Records.Single(record => record.SignalId == timerRemaining && record.Edge == bitClock.Edge);
        Assert.AreEqual(0U, dividerAtExpiry.Reading.Value);
        TraceRecord firstCountAfterReload = batch.Records.Single(record => record.SignalId == timerRemaining && record.Edge == bitClock.Edge + 24);
        Assert.AreEqual(53U, firstCountAfterReload.Reading.Value);
    }

    [TestMethod]
    [DataRow(206, true, 0, 54)]
    [DataRow(208, false, 1, 54)]
    [DataRow(207, true, 2, 428)]
    public void DmcTimerUsesTheRateWrittenThroughTheExpiryCycle(
        int twoCycleNops, bool addThreeCycleRead, int writeCloseCyclesAfterExpiry, int expectedIntervalCpuCycles)
    {
        List<byte> program = [0xA9, 0x0F]; // LDA #$0F selects the shortest period for the $4010 write.
        for (int nop = 0; nop < twoCycleNops; nop++)
            program.Add(0xEA);
        if (addThreeCycleRead)
            program.AddRange([0x24, 0x00]); // BIT $00 moves the write by three CPU cycles.
        program.AddRange([0x8D, 0x10, 0x40]); // STA $4010
        ushort loopAddress = (ushort)(0x8000 + program.Count);
        program.AddRange([0x4C, (byte)loopAddress, (byte)(loopAddress >> 8)]);

        using var machine = StartMachine(program.ToArray());
        const string reloadPeriod = "Apu.DmcReloadPeriodCpuCycles";
        const string bitsRemaining = "Apu.DmcBitsRemaining";
        using var trace = machine.CreateTraceCapture([reloadPeriod, bitsRemaining], 32);
        machine.StepEdges(21_000);

        IReadOnlyList<TraceRecord> records = trace.ReadAvailable().Records;
        TraceRecord rateWrite = records.Single(record => record.SignalId == reloadPeriod && record.Kind == TraceRecordKind.Change);
        TraceRecord[] bitClocks = records.Where(record => record.SignalId == bitsRemaining && record.Kind == TraceRecordKind.Change).ToArray();
        Assert.AreEqual((ulong)(writeCloseCyclesAfterExpiry * 24), rateWrite.Edge - bitClocks[0].Edge);
        Assert.AreEqual((ulong)(expectedIntervalCpuCycles * 24), bitClocks[1].Edge - bitClocks[0].Edge);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(2)]
    [DataRow(4)]
    [DataRow(6)]
    public void ShortenedFramePublishesItsMarkerOnTheFinalFetchAndItsFirstPixelOneDotLater(int startupOffset)
    {
        const int resetHoldEdges = 24;
        const int masterEdgesPerDot = 8;
        const int fullFrameDots = 262 * 341;
        int frameBoundary = resetHoldEdges + startupOffset + (2 * fullFrameDots - 1) * masterEdgesPerDot;
        using var machine = FixtureObservations.CreateMachine(ppuStartupOffset: startupOffset);
        machine.InsertCartridge(ReferenceBoardTests.CreateProgramCartridge());
        machine.PowerOn();
        const string ale = "Rp2C02G.ALE";
        const string memoryReadN = "Rp2C02G.ReadN";

        machine.StepEdges(frameBoundary - masterEdgesPerDot);
        using ObservationReader<VideoEvent> video = machine.OpenVideoReader(4);
        MachineSnapshot before = machine.GetSnapshot(ale, memoryReadN);
        Assert.AreEqual(261, before.State.Scanline);
        Assert.AreEqual(339, before.State.Dot);
        Assert.AreEqual(1U, before.Signals[ale].Value);

        machine.StepEdges(masterEdgesPerDot);
        MachineSnapshot atBoundary = machine.GetSnapshot(ale, memoryReadN);
        Assert.AreEqual(0, atBoundary.State.Scanline);
        Assert.AreEqual(0, atBoundary.State.Dot);
        Assert.AreEqual(0U, atBoundary.Signals[ale].Value);
        Assert.AreEqual(0U, atBoundary.Signals[memoryReadN].Value);
        VideoEvent marker = video.ReadAvailable().Records.Single();
        Assert.AreEqual(VideoEventKind.FrameStart, marker.Kind);
        Assert.AreEqual((ulong)frameBoundary, marker.Edge);
        Assert.AreEqual(3UL, marker.Frame);

        machine.StepEdges(masterEdgesPerDot);
        VideoEvent pixel = video.ReadAvailable().Records.Single();
        Assert.AreEqual(VideoEventKind.Pixel, pixel.Kind);
        Assert.AreEqual(marker.SessionId, pixel.SessionId);
        Assert.AreEqual(marker.Frame, pixel.Frame);
        Assert.AreEqual(marker.Edge + masterEdgesPerDot, pixel.Edge);
        Assert.AreEqual(1, pixel.Dot);
        Assert.AreEqual((byte)0, pixel.X);
        Assert.AreEqual((byte)0, pixel.Y);
    }

    [TestMethod]
    public void CompleteFramePreservesEveryTimedPixelAndItsBoundaries()
    {
        using var machine = StartMachine([0x4C, 0x00, 0x80]);
        using var events = machine.OpenVideoReader(VideoFrame.Width * VideoFrame.Height + 1);
        using var frames = machine.OpenVideoFrameReader(1);

        Assert.IsNull(machine.StepEdges(700_000).Fault);
        ObservationBatch<VideoEvent> timed = events.ReadAvailable();
        ObservationBatch<VideoFrame> complete = frames.ReadAvailable();
        Assert.AreEqual(0UL, timed.DroppedCount);
        Assert.AreEqual(0UL, complete.DroppedCount);
        VideoFrame frame = complete.Records.Single();
        VideoEvent first = timed.Records[0];
        Assert.AreEqual(VideoEventKind.FrameStart, first.Kind);
        Assert.AreEqual(first.SessionId, frame.SessionId);
        Assert.AreEqual(first.Frame, frame.Number);
        Assert.AreEqual(first.Edge, frame.FirstEdge);
        Assert.AreEqual(timed.Records[^1].Edge, frame.LastEdge);
        CollectionAssert.AreEqual(timed.Records.Skip(1)
            .Select(pixel => new VideoPixel(pixel.PaletteCode, pixel.Emphasis)).ToArray(), frame.Pixels.ToArray());
    }

    [TestMethod]
    public void FirstAudioReaderStartsAtCurrentDacLevelsAfterUnobservedExecution()
    {
        using var machine = StartMachine([
            0xA9, 0x10, 0x8D, 0x11, 0x40, // LDA #$10, STA $4011
            0xA9, 0x20, 0x8D, 0x11, 0x40,
            0xA9, 0x30, 0x8D, 0x11, 0x40,
            0x4C, 0x0F, 0x80]);

        machine.StepEdges(440);
        using ObservationReader<AudioEvent> reader = machine.OpenAudioReader(8);
        AudioEvent initial = reader.ReadAvailable().Records.Single();
        Assert.AreEqual(440UL, initial.Edge);
        Assert.AreEqual((byte)0x10, initial.Dmc);

        machine.StepEdges(360);
        CollectionAssert.AreEqual(new byte[] { 0x20, 0x30 },
            reader.ReadAvailable().Records.Select(change => change.Dmc).ToArray());
    }

    [TestMethod]
    public void DigitalAudioAndVideoUseIndependentBoundedStreamsOfSettledEdges()
    {
        using var machine = StartMachine([0xA9, 0x37, 0x8D, 0x11, 0x40, 0x4C, 5, 0x80]);
        using ObservationReader<AudioEvent> audio = machine.OpenAudioReader(8);
        using ObservationReader<AudioEvent> closedAudio = machine.OpenAudioReader(8);
        using ObservationReader<VideoEvent> video = machine.OpenVideoReader(128);
        using ObservationReader<VideoEvent> smallVideo = machine.OpenVideoReader(2);
        closedAudio.Dispose();
        machine.StepEdges(440);
        smallVideo.Dispose();
        machine.StepEdges(32);

        ObservationBatch<AudioEvent> audioBatch = audio.ReadAvailable();
        Assert.AreEqual(2, audioBatch.Records.Count);
        Assert.AreEqual(0UL, audioBatch.Records[0].Edge);
        Assert.AreEqual((byte)15, audioBatch.Records[0].Triangle);
        Assert.AreEqual((byte)0x37, audioBatch.Records[1].Dmc);
        Assert.AreEqual(0UL, audioBatch.Records[1].Edge % 24);
        Assert.AreEqual(0UL, audio.ReadAvailable().DroppedCount);

        using ObservationReader<AudioEvent> lateAudio = machine.OpenAudioReader(8);
        machine.StepEdges(3);
        machine.CloseAudioReader(lateAudio);
        ObservationBatch<AudioEvent> lateAudioBatch = lateAudio.ReadAvailable();
        Assert.AreEqual(472UL, lateAudioBatch.Records.Single().Edge);
        Assert.AreEqual((byte)0x37, lateAudioBatch.Records[0].Dmc);
        Assert.AreEqual(475UL, lateAudioBatch.FinalEdge);

        ObservationBatch<AudioEvent> retiredAudio = closedAudio.ReadAvailable();
        Assert.IsTrue(retiredAudio.Closed);
        Assert.AreEqual(0UL, retiredAudio.Records.Single().Edge);
        ObservationBatch<VideoEvent> videoBatch = video.ReadAvailable();
        ulong frameEdge = videoBatch.Records[0].Edge;
        Assert.AreEqual(24UL, frameEdge);
        Assert.AreEqual(VideoEventKind.FrameStart, videoBatch.Records[0].Kind);
        Assert.AreEqual(frameEdge + 8, videoBatch.Records[1].Edge);
        Assert.AreEqual((byte)0, videoBatch.Records[1].X);
        Assert.AreEqual(0UL, videoBatch.DroppedCount);
        Assert.IsTrue(videoBatch.Records[^1].Edge > 440);
        ObservationBatch<VideoEvent> retiredVideo = smallVideo.ReadAvailable();
        Assert.IsTrue(retiredVideo.Closed);
        Assert.IsTrue(retiredVideo.DroppedCount > 0);
        Assert.IsTrue(retiredVideo.Records.All(record => record.Edge <= 440));
    }

    private static NesMachine StartMachine(byte[] program, NametableMirroring mirroring = NametableMirroring.Horizontal,
        byte[]? chrRom = null, ushort irqVector = 0)
    {
        byte[] prg = new byte[16_384];
        program.CopyTo(prg, 0);
        prg[0x3FFD] = 0x80;
        prg[0x3FFE] = unchecked((byte)irqVector);
        prg[0x3FFF] = (byte)(irqVector >> 8);
        var machine = FixtureObservations.CreateMachine();
        machine.InsertCartridge(NromCartridge.Create(
            NromVariant.Nrom128, mirroring, prg, chrRom ?? new byte[8_192]));
        machine.PowerOn();
        return machine;
    }
}
