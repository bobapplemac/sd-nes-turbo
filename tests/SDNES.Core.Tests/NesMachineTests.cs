using System.Diagnostics;
using System.Reflection;
using SDNES.Cartridges;
using SDNES.Hardware;
using SDNES.Observation;

namespace SDNES.Core.Tests;

[TestClass]
public sealed class NesMachineTests
{
    [TestMethod]
    public void PowerAndStepRespectThePublishedSessionAndResetBoundaries()
    {
        using var machine = new NesMachine(ppuStartupOffset: 4);
        Assert.AreEqual(MachinePowerState.Off, machine.GetState().PowerState);
        Assert.ThrowsExactly<InvalidOperationException>(machine.PowerOn);
        machine.InsertCartridge(CreateCartridge());
        machine.PowerOn();
        MachineState initial = machine.GetState();
        Assert.AreNotEqual(Guid.Empty, initial.SessionId);
        Assert.AreEqual(0UL, initial.Edge);
        Assert.IsTrue(initial.ResetAsserted);
        Assert.ThrowsExactly<InvalidOperationException>(() => machine.InsertCartridge(CreateCartridge()));
        Assert.ThrowsExactly<InvalidOperationException>(machine.EjectCartridge);
        Assert.AreEqual(24UL, machine.StepCpuCycle().Edge);
        Assert.IsFalse(machine.GetState().ResetAsserted);
        Assert.AreEqual(28UL, machine.StepPpuDot().Edge);
        Assert.AreEqual(36UL, machine.StepPpuDot().Edge);

        Assert.AreEqual(37UL, machine.QueueReset().TargetEdge);
        Assert.AreEqual(36UL, machine.GetState().Edge);
        Assert.IsTrue(machine.StepCpuCycle().ResetAsserted);
        machine.QueueReset();
        Assert.IsFalse(machine.StepCpuCycle().ResetAsserted);
        Assert.AreEqual(72UL, machine.GetState().Edge);

        machine.PowerOff();
        Assert.AreEqual(MachinePowerState.Off, machine.GetState().PowerState);
        machine.PowerOn();
        Assert.AreNotEqual(initial.SessionId, machine.GetState().SessionId);
        Assert.AreEqual(0UL, machine.GetState().Edge);
        Assert.AreEqual(0, machine.GetInputSchedule().Count);
        Assert.IsTrue(initial.ResetAsserted);
    }

    [TestMethod]
    public async Task SameEdgeInputsApplyInAdmissionOrderAndReplayThroughPacedExecution()
    {
        using var manual = new NesMachine();
        using var paced = new NesMachine();
        foreach (NesMachine machine in new[] { manual, paced })
        {
            machine.InsertCartridge(CreateCartridge());
            machine.PowerOn();
            Assert.AreEqual(0UL, machine.QueueControllerButtons(2, ControllerButtons.A, 40).AdmissionOrder);
            Assert.AreEqual(1UL, machine.QueueControllerButtons(2, ControllerButtons.Right, 40).AdmissionOrder);
            Assert.AreEqual(2UL, machine.QueueReset(60).AdmissionOrder);
        }

        paced.SetPacing(10_000);
        paced.Start();
        Assert.ThrowsExactly<InvalidOperationException>(() => paced.StepEdges(1));
        await PacedExecutionTest.WaitForSettledEdgeAsync(paced, 96);
        paced.Pause();
        MachineState afterPause = paced.GetState();
        paced.Pause();
        Assert.AreEqual(afterPause, paced.GetState());
        MachineState synchronous = manual.StepEdges(checked((int)afterPause.Edge));
        Assert.AreEqual(synchronous with { SessionId = afterPause.SessionId }, afterPause);
        Assert.AreEqual(ControllerButtons.Right, ReadFixtureBoard(paced).Controller2!.PressedButtons);
        Assert.AreEqual(ControllerButtons.Right, ReadFixtureBoard(manual).Controller2!.PressedButtons);
        CollectionAssert.AreEqual(manual.GetInputSchedule().ToArray(), paced.GetInputSchedule().ToArray());
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => paced.QueueReset(afterPause.Edge));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => paced.QueueControllerButtons(0, ControllerButtons.None));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => paced.SetPacing(double.NaN));
        Assert.AreEqual(3, paced.GetInputSchedule().Count);
    }

    [TestMethod]
    public async Task ControlSnapshotsReportSharedPacingAndCartridgeStateAtTheAdmittedBoundary()
    {
        using var machine = new NesMachine();
        MachineControlSnapshot empty = machine.GetControlSnapshot();
        Assert.AreEqual(MachinePowerState.Off, empty.State.PowerState);
        Assert.IsFalse(empty.CartridgeInserted);
        Assert.IsNull(empty.TargetMasterEdgesPerSecond);

        machine.InsertCartridge(CreateCartridge());
        machine.SetPacing(0.001);
        MachineControlSnapshot loaded = machine.GetControlSnapshot();
        Assert.AreEqual(MachinePowerState.Off, loaded.State.PowerState);
        Assert.IsTrue(loaded.CartridgeInserted);
        Assert.AreEqual(0.001, loaded.TargetMasterEdgesPerSecond);

        machine.PowerOn();
        Assert.AreEqual(1UL, machine.StepEdges(1).Edge);
        machine.Start();
        MachineControlSnapshot slow = machine.GetControlSnapshot();
        Assert.AreEqual(MachinePowerState.Running, slow.State.PowerState);
        Assert.AreEqual(1UL, slow.State.Edge);
        Assert.AreEqual(0.001, slow.TargetMasterEdgesPerSecond);
        Assert.ThrowsExactly<InvalidOperationException>(() => machine.StepEdges(1));

        machine.SetPacing(20_000);
        await PacedExecutionTest.WaitForSettledEdgeAsync(machine, 24);
        machine.Pause();
        MachineControlSnapshot paused = machine.GetControlSnapshot();
        Assert.AreEqual(machine.GetState(), paused.State);
        Assert.AreEqual(MachinePowerState.Paused, paused.State.PowerState);
        Assert.AreEqual(20_000d, paused.TargetMasterEdgesPerSecond);
        Assert.AreEqual(slow.State.SessionId, paused.State.SessionId);
        Assert.AreEqual(0.001, slow.TargetMasterEdgesPerSecond);

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => machine.SetPacing(double.PositiveInfinity));
        Assert.AreEqual(paused, machine.GetControlSnapshot());
        machine.SetPacing(null);
        Assert.AreEqual(paused with { TargetMasterEdgesPerSecond = null }, machine.GetControlSnapshot());
        machine.PowerOff();
        Assert.IsTrue(machine.GetControlSnapshot().CartridgeInserted);
        machine.EjectCartridge();
        Assert.IsFalse(machine.GetControlSnapshot().CartridgeInserted);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task UndefinedCpuReadStopsWithAcquiredEvidenceAndSeparateLiveInspection(bool paced)
    {
        using var machine = new NesMachine();
        machine.InsertCartridge(CreateCartridge());
        machine.PowerOn();
        machine.StepEdges(46);
        const string staleLane = "Rp2A03G.A";
        const string unobservedLane = "Rp2A03G.X";
        const string traceOnlyLane = "Board.ResetN";
        MachineSnapshot earlierSnapshot = machine.GetSnapshot(staleLane);
        machine.StepEdges(1);
        string[] observedSignals = ["Board.CpuData", "Board.CpuAddress", "Board.MasterClock", "Rp2A03G.M2"];
        MachineSnapshot lastSettled = machine.GetSnapshot(observedSignals);
        using TraceCapture trace = machine.CreateTraceCapture(observedSignals, 16);
        using TraceCapture traceOnly = machine.CreateTraceCapture([traceOnlyLane], 16);
        using ObservationReader<VideoEvent> video = machine.OpenVideoReader(16);
        using ObservationReader<AudioEvent> audio = machine.OpenAudioReader(16);

        Motherboard board = ReadFixtureBoard(machine);
        ushort expectedAddress = board.CpuAddress.Value;
        DataBusDriver undefinedReadFixture = board.CpuData.ConnectDriver();
        undefinedReadFixture.DriveWithKnownMask(0, byte.MaxValue, 0);
        board.CpuData.Resolve();
        MachineState faulted;
        if (paced)
        {
            machine.SetPacing(10_000);
            machine.Start();
            Stopwatch elapsed = Stopwatch.StartNew();
            faulted = machine.GetState();
            while (faulted.PowerState == MachinePowerState.Running && elapsed.Elapsed < TimeSpan.FromSeconds(5))
            {
                await Task.Delay(10);
                faulted = machine.GetState();
            }
        }
        else
        {
            faulted = machine.StepEdges(1);
        }

        Assert.AreEqual(47UL, faulted.Edge);
        Assert.AreEqual(MachinePowerState.Faulted, faulted.PowerState);
        var failedSample = new HardwareFaultSample("Board.CpuData", 0, 0xFF, 0, 0);
        Assert.AreEqual(new MachineFault(faulted.SessionId, 48, 47, "CPU read", expectedAddress, failedSample), faulted.Fault);
        Assert.AreEqual((byte)0xFF, faulted.Fault!.Sample.UndefinedMask);
        Assert.AreEqual(lastSettled.State with { PowerState = MachinePowerState.Faulted, Fault = faulted.Fault }, faulted);
        MachineSnapshot faultSnapshot = machine.GetSnapshot(observedSignals);
        Assert.AreEqual(faulted, faultSnapshot.State);
        Assert.AreEqual(lastSettled.Configuration, faultSnapshot.Configuration);
        CollectionAssert.AreEqual(lastSettled.Signals.ToArray(), faultSnapshot.Signals.ToArray());
        MachineSnapshot partial = machine.GetSnapshot(traceOnlyLane, unobservedLane, staleLane);
        CollectionAssert.AreEqual(new[] { unobservedLane, staleLane }, partial.UnavailableSignalIds.ToArray());
        Assert.AreEqual(traceOnly.ReadAvailable().Records.Single().Reading, partial.Signals[traceOnlyLane]);
        Assert.AreEqual(46UL, earlierSnapshot.State.Edge);

        FaultedHardwareSnapshot live = machine.InspectFaultedHardware("Board.MasterClock", unobservedLane);
        Assert.AreEqual(faulted.Fault, live.Fault);
        Assert.AreNotEqual(lastSettled.Signals["Board.MasterClock"], live.Signals["Board.MasterClock"]);
        Assert.HasCount(2, machine.GetSnapshot(unobservedLane, staleLane).UnavailableSignalIds);
        PhysicalMemoryRead liveMemory = machine.InspectFaultedPhysicalMemory(MemoryRegion.Wram, 0, 1);
        Assert.IsTrue(liveMemory.IsPartiallySettled);
        Assert.AreEqual(48UL, liveMemory.Edge);
        Assert.AreEqual(faulted.Fault, liveMemory.Fault);
        Assert.AreEqual(faulted, live.LastCompletedState);

        ObservationBatch<TraceRecord> finalTrace = trace.ReadAvailable();
        Assert.IsTrue(finalTrace.Closed);
        Assert.AreEqual(47UL, finalTrace.FinalEdge);
        Assert.AreEqual(0UL, finalTrace.DroppedCount);
        Assert.HasCount(observedSignals.Length, finalTrace.Records);
        foreach (TraceRecord record in finalTrace.Records)
        {
            Assert.AreEqual(47UL, record.Edge);
            Assert.AreEqual(TraceRecordKind.Initial, record.Kind);
            Assert.AreEqual(lastSettled.Signals[record.SignalId], record.Reading);
        }
        ObservationBatch<VideoEvent> finalVideo = video.ReadAvailable();
        Assert.IsTrue(finalVideo.Closed);
        Assert.AreEqual(47UL, finalVideo.FinalEdge);
        Assert.HasCount(0, finalVideo.Records);
        ObservationBatch<AudioEvent> finalAudio = audio.ReadAvailable();
        Assert.IsTrue(finalAudio.Closed);
        Assert.AreEqual(47UL, finalAudio.FinalEdge);
        AudioEvent lastAudio = finalAudio.Records.Single();
        Assert.AreEqual(47UL, lastAudio.Edge);
        Assert.AreEqual(lastSettled.State.SessionId, lastAudio.SessionId);

        Assert.ThrowsExactly<InvalidOperationException>(() => machine.StepEdges(1));
        Assert.ThrowsExactly<InvalidOperationException>(machine.Start);
        Assert.ThrowsExactly<InvalidOperationException>(() => machine.QueueReset());
        Assert.ThrowsExactly<InvalidOperationException>(() => machine.InspectPhysicalMemory(MemoryRegion.Wram, 0, 1));
        Assert.AreEqual(faulted, machine.GetState());
        machine.PowerOff();
        Assert.ThrowsExactly<InvalidOperationException>(() => machine.InspectFaultedHardware());
        machine.PowerOn();
        MachineState restarted = machine.GetState();
        Assert.IsNull(restarted.Fault);
        Assert.AreEqual(0UL, restarted.Edge);
        Assert.AreNotEqual(faulted.SessionId, restarted.SessionId);
        Assert.IsNull(machine.StepEdges(48).Fault);
        Assert.HasCount(0, trace.ReadAvailable().Records);
        Assert.HasCount(0, video.ReadAvailable().Records);
        Assert.HasCount(0, audio.ReadAvailable().Records);
    }

    [TestMethod]
    public void ScheduledFaultReportsTheLastQuietTransitionBeforeTheCpuStrobe()
    {
        using var machine = new NesMachine();
        machine.InsertCartridge(CreateCartridge());
        machine.PowerOn();
        MachineState before = machine.StepEdges(41);
        Motherboard board = ReadFixtureBoard(machine);
        board.CpuData.ConnectDriver().DriveWithKnownMask(0, byte.MaxValue, 0);
        board.CpuData.Resolve();

        MachineState failed = machine.StepEdges(7);
        Assert.AreEqual(before with
        {
            Edge = 47,
            CpuCyclePhase = 23,
            PowerState = MachinePowerState.Faulted,
            Fault = failed.Fault
        }, failed);
        Assert.AreEqual(48UL, failed.Fault!.AttemptedEdge);
        Assert.AreEqual(47UL, failed.Fault.LastCompletedEdge);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(2)]
    [DataRow(4)]
    [DataRow(6)]
    public void FaultDuringHeldPpuAddressPhaseReportsUnavailableHistoryWithoutObservers(int offset)
    {
        using var machine = new NesMachine(ppuStartupOffset: offset);
        var prg = new byte[16_384];
        byte[] program =
        [
            0xA9, 0x37, 0x8D, 0x11, 0x40, // Set the DMC DAC before the address phase.
            0xA9, 0x00, 0x8D, 0x07, 0x20, // Store through PPUDATA.
            0x4C, 0x0A, 0x80
        ];
        program.CopyTo(prg, 0);
        prg[0x3FFD] = 0x80;
        machine.InsertCartridge(NromCartridge.Create(NromVariant.Nrom128, NametableMirroring.Horizontal, prg, new byte[8_192]));
        machine.PowerOn();

        Motherboard board = ReadFixtureBoard(machine);
        MachineState settled = machine.StepEdges(1);
        while (settled.Edge < 1_000 && (!board.PpuAle.Value || !board.PpuReadN.Value || board.Ppu.DotPhase != 0
            || board.Cpu.CpuCyclePhase >= 22))
            settled = machine.StepEdges(1);
        Assert.IsTrue(settled.Edge < 1_000);
        Assert.AreEqual((byte)0x37, board.Cpu.Apu.Dmc.DigitalLevel);

        ushort heldAddress = board.PpuMemoryAddress.Value;
        HardwareFaultSample heldAddressData = board.PpuAddressData.ReadFaultSample();
        MachineState nextSubDot = machine.StepEdges(1);
        Assert.AreEqual(settled.Edge + 1, nextSubDot.Edge);
        Assert.IsFalse(board.Ppu.DotBoundary);
        Assert.IsFalse(board.Cpu.CpuCycleBoundary);
        Assert.IsTrue(board.PpuAle.Value);
        Assert.AreEqual(heldAddress, board.PpuMemoryAddress.Value);
        Assert.AreEqual(heldAddressData, board.PpuAddressData.ReadFaultSample());

        settled = nextSubDot;
        DataBusDriver unknownDrive = board.PpuAddressData.ConnectDriver();
        unknownDrive.DriveWithKnownMask(0, byte.MaxValue, 0);

        MachineState failed = machine.StepEdges(1);
        Assert.AreEqual(settled.Edge, failed.Edge);
        var sample = new HardwareFaultSample("Rp2C02G.AddressData", 0, 0xFF, 0, 0);
        Assert.AreEqual(new MachineFault(settled.SessionId, settled.Edge + 1, settled.Edge, "U2 PPU low address", null, sample), failed.Fault);
        Assert.AreNotEqual(settled.MasterClock, board.Oscillator.Clock.Value);
        MachineSnapshot faultSnapshot = machine.GetSnapshot();
        Assert.HasCount(0, faultSnapshot.Signals);
        CollectionAssert.AreEqual(machine.GetSignalDescriptions().Select(signal => signal.Id).ToArray(),
            faultSnapshot.UnavailableSignalIds.ToArray());
    }

    [TestMethod]
    public void RetainedMachineStatesKeepTheirSettledValuesAcrossPowerCycles()
    {
        using var machine = new NesMachine(ppuStartupOffset: 2);
        machine.InsertCartridge(CreateCartridge());
        MachineState off = machine.GetState();
        machine.PowerOn();
        MachineState cold = machine.GetControlSnapshot().State;
        MachineState establishedRaster = machine.StepEdges(26);
        MachineSnapshot observed = machine.GetSnapshot("Board.MasterClock");
        Assert.AreEqual(establishedRaster, observed.State);
        Assert.AreEqual(2, establishedRaster.CpuCyclePhase);
        Assert.AreEqual(0, establishedRaster.Dot);
        Assert.IsFalse(establishedRaster.ResetAsserted);

        machine.QueueReset();
        MachineState warm = machine.StepEdges(22);
        Assert.IsTrue(warm.ResetAsserted);
        machine.PowerOff();
        MachineState poweredOff = machine.GetState();
        Assert.AreEqual(warm with { PowerState = MachinePowerState.Off, ResetAsserted = false, MasterClock = false }, poweredOff);
        machine.PowerOn();

        Assert.AreEqual(MachinePowerState.Off, off.PowerState);
        Assert.AreEqual(Guid.Empty, off.SessionId);
        Assert.AreEqual(0UL, cold.Edge);
        Assert.IsTrue(cold.ResetAsserted);
        Assert.AreEqual(cold.SessionId, observed.State.SessionId);
        Assert.AreEqual(26UL, observed.State.Edge);
        Assert.IsFalse(observed.State.ResetAsserted);
        Assert.AreNotEqual(cold.SessionId, machine.GetState().SessionId);
    }

    [TestMethod]
    public void DisposedMachineRejectsNewCommands()
    {
        var machine = new NesMachine();
        machine.Dispose();
        machine.Dispose();
        Assert.ThrowsExactly<ObjectDisposedException>(machine.GetState);
        Assert.ThrowsExactly<ObjectDisposedException>(machine.PowerOn);
    }

    private static Motherboard ReadFixtureBoard(NesMachine machine) => (Motherboard)
        typeof(NesMachine).GetField("motherboard", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(machine)!;

    private static NromCartridge CreateCartridge()
    {
        byte[] prg = new byte[16_384];
        prg[0] = 0x4C; // JMP $8000
        prg[2] = 0x80;
        prg[0x3FFD] = 0x80;
        return NromCartridge.Create(NromVariant.Nrom128, NametableMirroring.Horizontal, prg, new byte[8_192]);
    }
}
