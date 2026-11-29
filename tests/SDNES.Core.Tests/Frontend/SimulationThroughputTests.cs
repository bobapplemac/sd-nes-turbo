using SDNES.Presentation;

namespace SDNES.Core.Tests.Frontend;

[TestClass]
public sealed class SimulationThroughputTests
{
    [TestMethod]
    public void MeasuresCounterDeltasAgainstActiveTimeAndTheNativeClock()
    {
        var first = new MachinePerformanceSnapshot(Guid.NewGuid(), MachinePowerState.Running,
            100, 4, 12, 0, TimeSpan.FromSeconds(3), TargetMasterEdgesPerSecond: 1);
        MachinePerformanceSnapshot last = first with
        {
            MasterTransitions = 472_500_100,
            CpuCycles = 19_687_504,
            PpuDots = 59_062_512,
            GeneratedFrames = 660,
            ActiveWallTime = TimeSpan.FromSeconds(25),
            TargetMasterEdgesPerSecond = null
        };

        SimulationThroughput? measured = SimulationThroughput.Between(first, last);
        Assert.IsTrue(measured.HasValue);
        Assert.AreEqual(472_500_000.0 / 22, measured.Value.MasterTransitionsPerSecond);
        Assert.AreEqual(19_687_500.0 / 22, measured.Value.CpuCyclesPerSecond);
        Assert.AreEqual(59_062_500.0 / 22, measured.Value.PpuDotsPerSecond);
        Assert.AreEqual(30.0, measured.Value.GeneratedFramesPerSecond);
        Assert.AreEqual(0.5, measured.Value.NativeSpeedRatio);
        Assert.AreEqual(TimeSpan.FromSeconds(11), NtscTiming.SimulatedDuration(472_500_000));
        Assert.IsNull(SimulationThroughput.Between(first, first));
        Assert.IsNull(SimulationThroughput.Between(first, last with { SessionId = Guid.NewGuid() }));
        Assert.IsNull(SimulationThroughput.Between(first, last with { PpuDots = 0 }));
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(2)]
    [DataRow(4)]
    [DataRow(6)]
    public void CountsPpuStartupDotAtTheSelectedAlignmentAndCountsCompletedFrames(int offset)
    {
        using NesMachine machine = FrontendFixtureMachine.PowerOnWithProgram([0x4C, 0x00, 0x80], offset);
        machine.StepEdges(23 + offset);
        Assert.AreEqual(0UL, machine.GetPerformanceSnapshot().PpuDots);
        Assert.AreEqual(0, machine.StepEdges(1).Dot);
        MachinePerformanceSnapshot firstDot = machine.GetPerformanceSnapshot();
        Assert.AreEqual(1UL, firstDot.PpuDots);
        Assert.AreEqual(0UL, firstDot.GeneratedFrames);
        Assert.AreEqual(1UL, firstDot.CpuCycles);

        using var reader = machine.OpenVideoReader(1);
        machine.StepEdges(7);
        Assert.AreEqual(1UL, machine.GetPerformanceSnapshot().PpuDots);
        Assert.AreEqual(1, machine.StepEdges(1).Dot);
        Assert.AreEqual(2UL, machine.GetPerformanceSnapshot().PpuDots);
        machine.StepEdges(660_000);
        Assert.AreEqual(1UL, machine.GetPerformanceSnapshot().GeneratedFrames);
        Assert.IsTrue(reader.ReadAvailable().DroppedCount > 0);
    }

    [TestMethod]
    public void CountsCpuCyclesDuringDmaAndAccumulatesOnlyActiveHostTime()
    {
        // LDA #$02, STA $4014, then loop while the OAM transfer holds the CPU core.
        using NesMachine machine = FrontendFixtureMachine.PowerOnWithProgram(
            [0xA9, 0x02, 0x8D, 0x14, 0x40, 0x4C, 0x05, 0x80]);
        Assert.AreEqual(TimeSpan.Zero, machine.GetPerformanceSnapshot().ActiveWallTime);
        machine.StepEdges(600);
        var cpu = machine.GetValidationBoard().Cpu;
        Assert.IsTrue(cpu.OamDmaReading || cpu.OamDmaWriting);
        MachinePerformanceSnapshot before = machine.GetPerformanceSnapshot();
        Assert.IsTrue(before.ActiveWallTime > TimeSpan.Zero);
        Assert.AreEqual(25UL, before.CpuCycles);
        machine.StepCpuCycle();
        MachinePerformanceSnapshot after = machine.GetPerformanceSnapshot();
        Assert.AreEqual(26UL, after.CpuCycles);
        Assert.IsTrue(after.ActiveWallTime >= before.ActiveWallTime);

        machine.SetPacing(1_000);
        machine.Start();
        Assert.IsTrue(SpinWait.SpinUntil(() => machine.GetState().Edge > after.MasterTransitions, TimeSpan.FromSeconds(10)));
        machine.Pause();
        MachinePerformanceSnapshot paused = machine.GetPerformanceSnapshot();
        Assert.AreEqual(MachinePowerState.Paused, paused.PowerState);
        Assert.IsTrue(paused.ActiveWallTime > after.ActiveWallTime);
        Thread.Sleep(15);
        Assert.AreEqual(paused, machine.GetPerformanceSnapshot());

        machine.PowerOff();
        Assert.AreEqual(paused.ActiveWallTime, machine.GetPerformanceSnapshot().ActiveWallTime);
        machine.PowerOn();
        MachinePerformanceSnapshot restarted = machine.GetPerformanceSnapshot();
        Assert.AreNotEqual(paused.SessionId, restarted.SessionId);
        Assert.AreEqual(TimeSpan.Zero, restarted.ActiveWallTime);
        Assert.AreEqual(0UL, restarted.MasterTransitions);
        Assert.AreEqual(0UL, restarted.GeneratedFrames);
    }
}
