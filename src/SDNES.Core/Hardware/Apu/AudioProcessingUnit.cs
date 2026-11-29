namespace SDNES.Hardware.Apu;

internal sealed class AudioProcessingUnit
{
    private const int FourStepSequenceLength = 29830;
    private const int FiveStepSequenceLength = 37282;

    private byte lastFrameControl;
    private bool fiveStepMode;
    private int frameRestartCyclesRemaining;
    private int frameClockInhibitCycles;
    private bool waitingForInitialGet;

    public ApuStatusPort Status { get; } = new();
    public PulseChannel Pulse1 { get; } = new(pulseOne: true);
    public PulseChannel Pulse2 { get; } = new(pulseOne: false);
    public TriangleChannel Triangle { get; } = new();
    public NoiseChannel Noise { get; } = new();
    public DeltaModulationChannel Dmc { get; } = new();
    public int FrameSequenceAge { get; private set; }
    public bool ActiveFiveStepMode => fiveStepMode;
    public bool ProgrammedFiveStepMode => (lastFrameControl & 0x80) != 0;
    public int FrameRestartCyclesRemaining => frameRestartCyclesRemaining;
    public bool FrameIrqInhibited => (lastFrameControl & 0x40) != 0;
    public AudioLevels ChannelLevels => new(Pulse1.DigitalLevel, Pulse2.DigitalLevel, Triangle.DigitalLevel, Noise.DigitalLevel, Dmc.DigitalLevel);

    public byte SampleStatusAndAcknowledgeFrameInterrupt(byte retainedInternalData)
    {
        byte status = Status.SampleStatusAndAcknowledgeFrameInterrupt(retainedInternalData);
        if (Pulse1.Length.Value != 0)
            status |= 0x01;
        if (Pulse2.Length.Value != 0)
            status |= 0x02;
        if (Triangle.Length.Value != 0)
            status |= 0x04;
        if (Noise.Length.Value != 0)
            status |= 0x08;
        if (Dmc.BytesRemaining != 0)
            status |= 0x10;
        if (Dmc.InterruptRequested)
            status |= 0x80;
        return status;
    }

    public void LatchRegisterWrite(ushort address, byte data, bool writeOnGet)
    {
        if (address is >= 0x4000 and <= 0x4007)
        {
            PulseChannel pulse = address < 0x4004 ? Pulse1 : Pulse2;
            switch (address & 3)
            {
                case 0: pulse.LatchDutyAndEnvelope(data); break;
                case 1: pulse.LatchSweep(data); break;
                case 2: pulse.LatchTimerLow(data); break;
                case 3: pulse.LatchTimerHighAndLength(data); break;
            }
            return;
        }

        switch (address)
        {
            case 0x4008: Triangle.LatchLinearControl(data); break;
            case 0x400A: Triangle.LatchTimerLow(data); break;
            case 0x400B: Triangle.LatchTimerHighAndLength(data); break;
            case 0x400C: Noise.LatchEnvelopeAndLengthHalt(data); break;
            case 0x400E: Noise.LatchTimerAndMode(data); break;
            case 0x400F: Noise.LatchLengthReload(data); break;
            case 0x4010: Dmc.LatchRateControl(data); break;
            case 0x4011: Dmc.LatchDirectLevel(data); break;
            case 0x4012: Dmc.LatchSampleStart(data); break;
            case 0x4013: Dmc.LatchSampleLength(data); break;
            case 0x4015:
                Pulse1.Length.SetEnabled((data & 0x01) != 0);
                Pulse2.Length.SetEnabled((data & 0x02) != 0);
                Triangle.Length.SetEnabled((data & 0x04) != 0);
                Noise.Length.SetEnabled((data & 0x08) != 0);
                Dmc.LatchReaderEnable((data & 0x10) != 0, writeOnGet);
                break;
            case 0x4017:
                lastFrameControl = data;
                if (FrameIrqInhibited)
                    Status.ClearFrameInterrupt();

                // The new mode always starts on the second GET after the write.
                frameRestartCyclesRemaining = writeOnGet ? 4 : 3;
                break;
        }
    }

    public void ClockCpuBoundary(bool enteringGet)
    {
        if (enteringGet)
            Status.ClockGetBoundary();

        if (waitingForInitialGet)
        {
            if (enteringGet)
            {
                waitingForInitialGet = false;
                RestartFrameSequence();
            }
        }
        else
        {
            AdvanceFrameSequencer();
        }

        Pulse1.Length.ApplyLengthRegisterWrites();
        Pulse2.Length.ApplyLengthRegisterWrites();
        Triangle.Length.ApplyLengthRegisterWrites();
        Noise.Length.ApplyLengthRegisterWrites();
        Triangle.ClockTimer();
        Dmc.ClockCpuBoundary();
        if (enteringGet)
        {
            Pulse1.ClockTimer();
            Pulse2.ClockTimer();
            Noise.ClockTimer();
        }
    }

    public void AssertReset()
    {
        Status.ClearFrameInterrupt();
        frameRestartCyclesRemaining = 0;
        frameClockInhibitCycles = 0;
        FrameSequenceAge = 0;
        waitingForInitialGet = true;
        Pulse1.WarmReset();
        Pulse2.WarmReset();
        Triangle.WarmReset();
        Noise.WarmReset();
        Dmc.WarmReset();
    }

    public void ReleaseReset(bool firstCycleGet)
    {
        waitingForInitialGet = !firstCycleGet;
        if (firstCycleGet)
            RestartFrameSequence();
    }

    private void AdvanceFrameSequencer()
    {
        FrameSequenceAge++;
        if (!fiveStepMode && FrameSequenceAge >= 29828)
        {
            if (FrameIrqInhibited && FrameSequenceAge == FourStepSequenceLength)
                Status.ClearFrameInterrupt();
            else
                Status.AssertFrameInterrupt(FrameIrqInhibited);
        }

        int lastHalfFrameClock = fiveStepMode ? 37281 : 29829;
        bool halfFrame = FrameSequenceAge == 14913 || FrameSequenceAge == lastHalfFrameClock;
        if (halfFrame || FrameSequenceAge is 7457 or 22371)
            ClockFrameUnits(halfFrame);

        int sequenceLength = fiveStepMode ? FiveStepSequenceLength : FourStepSequenceLength;
        if (FrameSequenceAge == sequenceLength)
            FrameSequenceAge = 0;

        if (frameRestartCyclesRemaining > 0 && --frameRestartCyclesRemaining == 0)
            RestartFrameSequence();
        if (frameClockInhibitCycles > 0)
            frameClockInhibitCycles--;
    }

    private void RestartFrameSequence()
    {
        FrameSequenceAge = 0;
        fiveStepMode = ProgrammedFiveStepMode;
        if (fiveStepMode)
            ClockFrameUnits(halfFrame: true);
    }

    private void ClockFrameUnits(bool halfFrame)
    {
        // A nearby five-step restart shares the same frame clock output window.
        if (frameClockInhibitCycles != 0)
            return;

        Pulse1.ClockQuarterFrame();
        Pulse2.ClockQuarterFrame();
        Triangle.ClockQuarterFrame();
        Noise.ClockQuarterFrame();
        if (halfFrame)
        {
            Pulse1.ClockHalfFrame();
            Pulse2.ClockHalfFrame();
            Triangle.Length.ClockHalfFrame();
            Noise.Length.ClockHalfFrame();
        }
        frameClockInhibitCycles = 2;
    }
}
