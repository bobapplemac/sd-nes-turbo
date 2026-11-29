using SDNES.Hardware.Apu;

namespace SDNES.Core.Tests.Hardware.Apu;

[TestClass]
public sealed class AudioProcessingUnitTests
{
    [TestMethod]
    [DataRow(true, 4)]
    [DataRow(false, 3)]
    public void FiveStepWriteRestartsOnSecondGetAndClocksLength(bool writeOnGet, int delay)
    {
        AudioProcessingUnit apu = new();
        apu.ReleaseReset(firstCycleGet: true);
        apu.LatchRegisterWrite(0x4015, 1, writeOnGet);
        apu.LatchRegisterWrite(0x4003, 0, writeOnGet);
        apu.LatchRegisterWrite(0x4017, 0x80, writeOnGet);

        for (int elapsed = 1; elapsed < delay; elapsed++)
        {
            apu.ClockCpuBoundary(writeOnGet == (elapsed % 2 == 0));
            Assert.IsFalse(apu.ActiveFiveStepMode);
            Assert.AreEqual((byte)10, apu.Pulse1.Length.Value);
        }

        apu.ClockCpuBoundary(enteringGet: true);
        Assert.IsTrue(apu.ActiveFiveStepMode);
        Assert.AreEqual(0, apu.FrameSequenceAge);
        Assert.AreEqual((byte)9, apu.Pulse1.Length.Value);
    }

    [TestMethod]
    [DataRow(false, 29829)]
    [DataRow(true, 37281)]
    public void FrameSequenceClocksLengthAndLinearCountersAtTheirNtscBoundaries(bool fiveStep, int finalHalfFrame)
    {
        AudioProcessingUnit apu = new();
        apu.LatchRegisterWrite(0x4017, fiveStep ? (byte)0xC0 : (byte)0x40, writeOnGet: false);
        apu.AssertReset();
        apu.ReleaseReset(firstCycleGet: true);
        apu.LatchRegisterWrite(0x4015, 0x04, writeOnGet: true);
        apu.LatchRegisterWrite(0x4008, 5, writeOnGet: true);
        apu.LatchRegisterWrite(0x400B, 0x18, writeOnGet: true);

        int elapsedCpuCycles = 0;
        ExpectCountersAt(7456, length: 2, linear: 0);
        ExpectCountersAt(7457, length: 2, linear: 5);
        ExpectCountersAt(14912, length: 2, linear: 5);
        ExpectCountersAt(14913, length: 1, linear: 4);
        ExpectCountersAt(22370, length: 1, linear: 4);
        ExpectCountersAt(22371, length: 1, linear: 3);
        ExpectCountersAt(finalHalfFrame - 1, length: 1, linear: 3);
        ExpectCountersAt(finalHalfFrame, length: 0, linear: 2);
        ExpectCountersAt(finalHalfFrame + 1, length: 0, linear: 2);
        Assert.AreEqual(0, apu.FrameSequenceAge);
        ExpectCountersAt(finalHalfFrame + 1 + 7456, length: 0, linear: 2);
        ExpectCountersAt(finalHalfFrame + 1 + 7457, length: 0, linear: 1);

        void ExpectCountersAt(int expectedCpuCycles, byte length, byte linear)
        {
            while (elapsedCpuCycles < expectedCpuCycles)
            {
                elapsedCpuCycles++;
                apu.ClockCpuBoundary(enteringGet: elapsedCpuCycles % 2 == 0);
            }

            Assert.AreEqual(length, apu.Triangle.Length.Value, $"Length counter at CPU cycle {elapsedCpuCycles}");
            Assert.AreEqual(linear, apu.Triangle.LinearCounter, $"Linear counter at CPU cycle {elapsedCpuCycles}");
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void FourStepIrqSeparatesReadableStatusFromRequest(bool inhibit)
    {
        AudioProcessingUnit apu = new();
        if (inhibit)
            apu.LatchRegisterWrite(0x4017, 0x40, writeOnGet: false);
        apu.AssertReset();
        apu.ReleaseReset(firstCycleGet: true);
        for (int age = 1; age <= 29827; age++)
            apu.ClockCpuBoundary(enteringGet: age % 2 == 0);

        Assert.AreEqual(0, apu.SampleStatusAndAcknowledgeFrameInterrupt(0) & 0x40);
        apu.ClockCpuBoundary(enteringGet: true);
        Assert.AreEqual(!inhibit, apu.Status.FrameInterruptRequested);
        Assert.AreEqual(0x40, apu.SampleStatusAndAcknowledgeFrameInterrupt(0x20) & 0x40);
        Assert.IsFalse(apu.Status.FrameInterruptRequested);
        Assert.AreEqual(0x60, apu.SampleStatusAndAcknowledgeFrameInterrupt(0x20) & 0x60);
        apu.ClockCpuBoundary(enteringGet: false);
        apu.ClockCpuBoundary(enteringGet: true);
        Assert.AreEqual(0, apu.FrameSequenceAge);
        Assert.AreEqual(inhibit ? 0 : 0x40, apu.SampleStatusAndAcknowledgeFrameInterrupt(0) & 0x40);
    }

    [TestMethod]
    [DataRow(29831)]
    [DataRow(29832)]
    public void FrameStatusAcknowledgedOutsideTheAssertionWindowClearsOnTheFollowingGet(int readCycle)
    {
        AudioProcessingUnit apu = new();
        apu.ReleaseReset(firstCycleGet: true);
        for (int cycle = 1; cycle <= readCycle; cycle++)
            apu.ClockCpuBoundary(enteringGet: cycle % 2 == 0);

        Assert.IsTrue(apu.Status.FrameInterruptRequested);
        Assert.AreEqual(0x40, apu.SampleStatusAndAcknowledgeFrameInterrupt(0) & 0x40);
        Assert.IsFalse(apu.Status.FrameInterruptRequested);
        Assert.IsTrue(apu.Status.FrameInterruptStatus);

        if (readCycle % 2 == 0)
        {
            apu.ClockCpuBoundary(enteringGet: false);
            Assert.IsTrue(apu.Status.FrameInterruptStatus);
        }

        apu.ClockCpuBoundary(enteringGet: true);
        Assert.AreEqual(0, apu.SampleStatusAndAcknowledgeFrameInterrupt(0) & 0x40);
    }

    [TestMethod]
    public void FiveStepModeWriteWithoutInhibitKeepsPreviouslyAssertedFrameStatus()
    {
        AudioProcessingUnit apu = new();
        apu.ReleaseReset(firstCycleGet: true);
        for (int cycle = 1; cycle <= 29832; cycle++)
            apu.ClockCpuBoundary(enteringGet: cycle % 2 == 0);

        apu.LatchRegisterWrite(0x4017, 0x80, writeOnGet: true);
        Assert.IsTrue(apu.Status.FrameInterruptStatus);

        for (int elapsed = 1; elapsed <= 4; elapsed++)
            apu.ClockCpuBoundary(enteringGet: elapsed % 2 == 0);

        Assert.IsTrue(apu.ActiveFiveStepMode);
        Assert.AreEqual(0x40, apu.SampleStatusAndAcknowledgeFrameInterrupt(0) & 0x40);
    }

    [TestMethod]
    [DataRow(29827, false)]
    [DataRow(29828, true)]
    [DataRow(29829, true)]
    [DataRow(29830, false)]
    public void InhibitedFrameIrqStatusIsReadableOnlyInsideItsAssertionWindow(int sampledAge, bool statusSet)
    {
        AudioProcessingUnit apu = new();
        apu.LatchRegisterWrite(0x4017, 0x40, writeOnGet: true);
        apu.AssertReset();
        apu.ReleaseReset(firstCycleGet: true);

        for (int age = 1; age <= sampledAge; age++)
        {
            apu.ClockCpuBoundary(enteringGet: age % 2 == 0);
            Assert.IsFalse(apu.Status.FrameInterruptRequested, $"Frame IRQ request at age {age}");
        }

        Assert.AreEqual(statusSet ? 0x40 : 0, apu.SampleStatusAndAcknowledgeFrameInterrupt(0) & 0x40);
    }

    [TestMethod]
    [DataRow(14910, true)]
    [DataRow(14911, false)]
    public void FiveStepRestartSharesThePreviousHalfFrameClockWindow(int writeAge, bool writeOnGet)
    {
        AudioProcessingUnit apu = new();
        apu.ReleaseReset(firstCycleGet: true);
        apu.LatchRegisterWrite(0x4015, 0x05, writeOnGet: true);
        apu.LatchRegisterWrite(0x4003, 0x00, writeOnGet: true);
        apu.LatchRegisterWrite(0x4008, 0x05, writeOnGet: true);
        apu.LatchRegisterWrite(0x400B, 0x00, writeOnGet: true);

        for (int age = 1; age <= 14913; age++)
        {
            apu.ClockCpuBoundary(enteringGet: age % 2 == 0);
            if (age == writeAge)
                apu.LatchRegisterWrite(0x4017, 0x80, writeOnGet);
        }

        Assert.IsFalse(apu.ActiveFiveStepMode);
        Assert.AreEqual((byte)9, apu.Pulse1.Length.Value);
        Assert.AreEqual((byte)4, apu.Triangle.LinearCounter);

        apu.ClockCpuBoundary(enteringGet: true);
        Assert.IsTrue(apu.ActiveFiveStepMode);
        Assert.AreEqual(0, apu.FrameSequenceAge);
        Assert.AreEqual((byte)9, apu.Pulse1.Length.Value);
        Assert.AreEqual((byte)4, apu.Triangle.LinearCounter);
    }

    [TestMethod]
    public void PulseTimerReloadAdvancesTheDutySequenceWithoutResettingItsDividerOnWrite()
    {
        PulseChannel pulse = new(pulseOne: true);
        pulse.Length.SetEnabled(true);
        pulse.LatchDutyAndEnvelope(0x1C);
        pulse.LatchTimerLow(16);
        pulse.LatchTimerHighAndLength(0);
        pulse.Length.ApplyLengthRegisterWrites();
        Assert.AreEqual((byte)0, pulse.DigitalLevel);

        pulse.ClockTimer();
        Assert.AreEqual((byte)7, pulse.DutyIndex);
        Assert.AreEqual((byte)12, pulse.DigitalLevel);
        Assert.AreEqual((ushort)16, pulse.TimerDivider);
        pulse.LatchTimerHighAndLength(0);
        Assert.AreEqual((byte)0, pulse.DutyIndex);
        Assert.AreEqual((ushort)16, pulse.TimerDivider);
        for (int elapsed = 0; elapsed < 16; elapsed++)
            pulse.ClockTimer();
        Assert.AreEqual((byte)0, pulse.DutyIndex);
        pulse.ClockTimer();
        Assert.AreEqual((byte)7, pulse.DutyIndex);
    }

    [TestMethod]
    [DataRow(true, 9)]
    [DataRow(false, 10)]
    public void NegatingSweepUsesEachPulseUnitsHardwareCarry(bool pulseOne, int targetPeriod)
    {
        PulseChannel pulse = new(pulseOne);
        pulse.LatchTimerLow(20);
        pulse.LatchSweep(0x89);
        pulse.ClockHalfFrame();
        Assert.AreEqual((ushort)targetPeriod, pulse.TimerPeriod);
    }

    [TestMethod]
    [DataRow(7, 10, false)]
    [DataRow(8, 12, true)]
    [DataRow(0x0555, 0x07FF, true)]
    [DataRow(0x0556, 0x0801, false)]
    public void PulseOutputObservesSweepMuteThresholdsEvenWhenSweepIsDisabled(
        int timerPeriod, int expectedSweepTarget, bool expectNonzeroLevel)
    {
        PulseChannel pulse = new(pulseOne: true);
        pulse.Length.SetEnabled(true);
        pulse.LatchDutyAndEnvelope(0x1C); // Constant volume $C in the first high duty step.
        pulse.LatchSweep(0x01); // Positive target, shift one, sweep update disabled.
        pulse.LatchTimerLow(unchecked((byte)timerPeriod));
        pulse.LatchTimerHighAndLength((byte)(timerPeriod >> 8));
        pulse.Length.ApplyLengthRegisterWrites();

        pulse.ClockTimer();

        Assert.IsTrue(pulse.DutyHigh);
        Assert.AreEqual((byte)10, pulse.Length.Value);
        Assert.AreEqual(expectedSweepTarget, pulse.SweepTarget);
        Assert.AreEqual(expectNonzeroLevel ? (byte)12 : (byte)0, pulse.DigitalLevel);
    }

    [TestMethod]
    public void LengthDecrementConsumesReloadEvenWhenTheNewCountIsZero()
    {
        LengthCounter length = new();
        length.SetEnabled(true);
        length.LatchReloadWrite(index: 3);
        length.ApplyLengthRegisterWrites();
        length.ClockHalfFrame();
        length.ApplyLengthRegisterWrites();

        length.LatchHaltWrite(true);
        length.LatchReloadWrite(index: 0);
        length.ClockHalfFrame();
        length.ApplyLengthRegisterWrites();
        Assert.AreEqual((byte)0, length.Value);
        Assert.IsTrue(length.Halted);

        length.LatchReloadWrite(index: 0);
        length.ClockHalfFrame();
        length.ApplyLengthRegisterWrites();
        Assert.AreEqual((byte)10, length.Value);
        length.SetEnabled(false);
        Assert.AreEqual((byte)0, length.Value);
    }

    [TestMethod]
    public void HalfFrameClocksLengthBeforeApplyingACoincidentHaltWrite()
    {
        LengthCounter length = new();
        length.SetEnabled(true);
        length.LatchReloadWrite(index: 3);
        length.ApplyLengthRegisterWrites();
        Assert.AreEqual((byte)2, length.Value);

        length.LatchHaltWrite(true);
        length.ClockHalfFrame();
        length.ApplyLengthRegisterWrites();
        Assert.AreEqual((byte)1, length.Value);
        Assert.IsTrue(length.Halted);

        length.ClockHalfFrame();
        length.ApplyLengthRegisterWrites();
        Assert.AreEqual((byte)1, length.Value);
    }

    [TestMethod]
    public void TriangleHoldsItsDacWhenTheLinearGateCloses()
    {
        TriangleChannel triangle = new();
        triangle.Length.SetEnabled(true);
        triangle.LatchLinearControl(1);
        triangle.LatchTimerHighAndLength(0);
        triangle.Length.ApplyLengthRegisterWrites();
        triangle.ClockTimer();
        Assert.AreEqual((byte)15, triangle.DigitalLevel);
        triangle.ClockQuarterFrame();
        triangle.ClockTimer();
        Assert.AreEqual((byte)14, triangle.DigitalLevel);
        triangle.ClockQuarterFrame();
        triangle.ClockTimer();
        Assert.AreEqual((byte)14, triangle.DigitalLevel);
    }

    [TestMethod]
    public void TriangleHoldsItsDacUntilLengthReopensAtATimerReload()
    {
        TriangleChannel triangle = new();
        triangle.Length.SetEnabled(true);
        triangle.LatchLinearControl(1);
        triangle.LatchTimerLow(1);
        triangle.LatchTimerHighAndLength(0);
        triangle.Length.ApplyLengthRegisterWrites();
        triangle.ClockQuarterFrame();
        triangle.ClockTimer();
        Assert.AreEqual((byte)14, triangle.DigitalLevel);

        triangle.Length.SetEnabled(false);
        triangle.ClockTimer();
        triangle.ClockTimer();
        Assert.AreEqual((byte)1, triangle.LinearCounter);
        Assert.AreEqual((byte)14, triangle.DigitalLevel);

        triangle.Length.SetEnabled(true);
        triangle.LatchTimerHighAndLength(0);
        triangle.Length.ApplyLengthRegisterWrites();
        triangle.ClockTimer();
        Assert.AreEqual((byte)14, triangle.DigitalLevel);
        triangle.ClockTimer();
        Assert.AreEqual((byte)13, triangle.DigitalLevel);
    }

    [TestMethod]
    public void NoisePeriodAndFeedbackModeProduceDistinctSequences()
    {
        NoiseChannel longNoise = new();
        NoiseChannel shortNoise = new();
        shortNoise.LatchTimerAndMode(0x80);
        longNoise.ClockTimer();
        shortNoise.ClockTimer();
        Assert.AreEqual((ushort)1, longNoise.ShiftRegister);
        for (int clock = 1; clock < 20; clock++)
        {
            longNoise.ClockTimer();
            shortNoise.ClockTimer();
        }
        Assert.AreEqual((ushort)0x0020, longNoise.ShiftRegister);
        Assert.AreEqual((ushort)0x4020, shortNoise.ShiftRegister);
    }
}
