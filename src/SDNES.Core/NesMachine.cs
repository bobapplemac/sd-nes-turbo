using System.Diagnostics;
using SDNES.Cartridges;
using SDNES.Hardware;
using SDNES.Hardware.Cpu;

namespace SDNES;

public sealed partial class NesMachine : IDisposable
{
    private const int RunnerBatchTransitions = 32 * Rp2A03G.MasterTransitionsPerCpuCycle;
    private const double MaximumPacingLagSeconds = 0.05;
    private readonly object executionLock = new();
    private readonly int ppuStartupOffset;
    private readonly Action<Motherboard>? validationObserver;
    private readonly PriorityQueue<ScheduledInput, (ulong TargetEdge, ulong AdmissionOrder)> pendingInputs = new();
    private readonly List<ScheduledInput> inputSchedule = [];
    private NromCartridge? insertedCartridge;
    private Motherboard? motherboard;
    private Guid sessionId;
    private MachinePowerState powerState = MachinePowerState.Off;
    private MachineFault? fault;
    private SettledClockState settledClock;
    private long requestedAdmission;
    private long nextAdmission = 1;
    private long runnerGeneration;
    private double? masterEdgesPerSecond;
    private long pacingStartTimestamp;
    private ulong pacingStartEdge;
    private long activeExecutionTicks;
    private long? runningSince;
    private bool disposed;

    public NesMachine(int ppuStartupOffset = 0) : this(ppuStartupOffset, null)
    {
    }

    internal NesMachine(int ppuStartupOffset, Action<Motherboard>? validationObserver)
    {
        if (ppuStartupOffset is not (0 or 2 or 4 or 6))
            throw new ArgumentOutOfRangeException(nameof(ppuStartupOffset));
        this.ppuStartupOffset = ppuStartupOffset;
        this.validationObserver = validationObserver;
    }

    internal Motherboard GetValidationBoard() => AdmitControl(RequireOperationalBoard);

    public void InsertCartridge(NromCartridge cartridge) => AdmitControl(() =>
    {
        ArgumentNullException.ThrowIfNull(cartridge);
        RequirePowerState(MachinePowerState.Off);
        insertedCartridge = cartridge;
    });

    public void EjectCartridge() => AdmitControl(() =>
    {
        RequirePowerState(MachinePowerState.Off);
        insertedCartridge = null;
    });

    public void PowerOn() => AdmitControl(() =>
    {
        RequirePowerState(MachinePowerState.Off);
        if (insertedCartridge is null)
            throw new InvalidOperationException("Insert an NROM cartridge before powering on.");

        motherboard = new Motherboard(insertedCartridge, ppuStartupOffset: ppuStartupOffset);
        activeExecutionTicks = 0;
        inputSchedule.Clear();
        pendingInputs.Clear();
        sessionId = Guid.NewGuid();
        powerState = MachinePowerState.Paused;
        fault = null;
        settledClock = ReadSettledClock(motherboard);
        BeginObservationSession();
    });

    public void PowerOff() => AdmitControl(() =>
    {
        if (powerState == MachinePowerState.Off)
            return;

        runnerGeneration++;
        StopMeasuringRun();
        CloseObservationReaders();
        motherboard = null;
        pendingInputs.Clear();
        powerState = MachinePowerState.Off;
        settledClock = settledClock with { ResetAsserted = false };
    });

    public void Start() => AdmitControl(() =>
    {
        RequirePowerState(MachinePowerState.Paused);
        RestartPacingClock();
        runningSince = pacingStartTimestamp;
        powerState = MachinePowerState.Running;
        long generation = ++runnerGeneration;
        _ = Task.Run(() => RunMachine(generation));
    });

    public void Pause() => AdmitControl(() =>
    {
        if (powerState == MachinePowerState.Running)
        {
            runnerGeneration++;
            StopMeasuringRun();
            powerState = MachinePowerState.Paused;
        }
    });

    public void SetPacing(double? edgesPerSecond) => AdmitControl(() =>
    {
        if (edgesPerSecond is double rate && (!double.IsFinite(rate) || rate <= 0))
            throw new ArgumentOutOfRangeException(nameof(edgesPerSecond));

        masterEdgesPerSecond = edgesPerSecond;
        RestartPacingClock();
    });

    public MachineState StepEdges(int count) => AdmitControl(() =>
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        RequirePowerState(MachinePowerState.Paused);
        return MeasureManualStep(() =>
        {
            while (count > 0 && Advance(count, out int advanced))
            {
                count -= advanced;
            }
        });
    });

    public MachineState StepCpuCycle() => AdmitControl(() =>
    {
        RequirePowerState(MachinePowerState.Paused);
        return MeasureManualStep(() =>
        {
            while (Advance(Rp2A03G.MasterTransitionsPerCpuCycle, out _) && !motherboard!.Cpu.CpuCycleBoundary)
            {
            }
        });
    });

    public MachineState StepPpuDot() => AdmitControl(() =>
    {
        RequirePowerState(MachinePowerState.Paused);
        return MeasureManualStep(() =>
        {
            while (Advance(Rp2A03G.MasterTransitionsPerCpuCycle, out _) && !motherboard!.Ppu.DotBoundary)
            {
            }
        });
    });

    public ScheduledInput QueueControllerButtons(int port, ControllerButtons buttons, ulong? targetEdge = null)
        => AdmitControllerButtons(port, buttons, targetEdge, expectedSessionId: null);

    /// <summary>Queues input only if the specified session is still operational.</summary>
    public ScheduledInput QueueControllerButtons(Guid expectedSessionId, int port, ControllerButtons buttons, ulong? targetEdge = null)
        => AdmitControllerButtons(port, buttons, targetEdge, expectedSessionId);

    private ScheduledInput AdmitControllerButtons(int port, ControllerButtons buttons, ulong? targetEdge, Guid? expectedSessionId)
        => AdmitControl(() =>
        {
            if (port is not (1 or 2))
                throw new ArgumentOutOfRangeException(nameof(port));
            if (expectedSessionId is Guid session && session != sessionId)
                throw new InvalidOperationException("The controller input belongs to a different machine session.");
            return ScheduleInput(MachineInputKind.ControllerButtons, port, buttons, targetEdge);
        });

    public ScheduledInput QueueReset(ulong? targetEdge = null) => AdmitControl(() =>
        ScheduleInput(MachineInputKind.WarmReset, null, ControllerButtons.None, targetEdge));

    public MachineState GetState() => AdmitControl(MaterializeMachineState);

    public MachineControlSnapshot GetControlSnapshot() => AdmitControl(() =>
        new MachineControlSnapshot(MaterializeMachineState(), insertedCartridge is not null, masterEdgesPerSecond));

    public MachinePerformanceSnapshot GetPerformanceSnapshot() => AdmitControl(() =>
    {
        long runningTicks = runningSince is long started ? Stopwatch.GetTimestamp() - started : 0;
        // Count equivalent RP2A03G cycles, including reset and DMA.
        return new MachinePerformanceSnapshot(sessionId, powerState, settledClock.Edge,
            settledClock.Edge / Rp2A03G.MasterTransitionsPerCpuCycle, elapsedPpuDots, generatedVideoFrames,
            Stopwatch.GetElapsedTime(0, activeExecutionTicks + runningTicks), masterEdgesPerSecond);
    });

    public IReadOnlyList<ScheduledInput> GetInputSchedule() =>
        AdmitControl(() => Array.AsReadOnly(inputSchedule.ToArray()));

    public void Dispose() => InAdmissionOrder(() =>
    {
        disposed = true;
        runnerGeneration++;
        StopMeasuringRun();
        CloseObservationReaders();
        motherboard = null;
        pendingInputs.Clear();
        return true;
    });

    private ScheduledInput ScheduleInput(
        MachineInputKind kind, int? controllerPort, ControllerButtons buttons, ulong? targetEdge)
    {
        if (powerState is not (MachinePowerState.Paused or MachinePowerState.Running))
            throw new InvalidOperationException("Inputs require a powered, operational machine.");

        ulong edge = targetEdge ?? checked(settledClock.Edge + 1);
        if (edge <= settledClock.Edge)
            throw new ArgumentOutOfRangeException(nameof(targetEdge), "The target edge must be in the future.");

        var input = new ScheduledInput(edge, (ulong)inputSchedule.Count, kind, controllerPort, buttons);
        pendingInputs.Enqueue(input, (input.TargetEdge, input.AdmissionOrder));
        inputSchedule.Add(input);
        return input;
    }

    private bool Advance(int limit, out int advanced)
    {
        Motherboard board = motherboard!;
        advanced = validationObserver is null ? Math.Min(limit, board.TransitionsToNextAction) : 1;
        // Inputs can land between hardware strobes and must be applied before
        // the machine settles that timestamp.
        if (pendingInputs.TryPeek(out _, out var next))
            advanced = (int)Math.Min((ulong)advanced, next.TargetEdge - settledClock.Edge);

        ulong attemptedEdge = checked(settledClock.Edge + (uint)advanced);
        while (pendingInputs.TryPeek(out ScheduledInput? scheduled, out var priority) && priority.TargetEdge == attemptedEdge)
        {
            pendingInputs.Dequeue();
            if (scheduled.Kind == MachineInputKind.WarmReset)
                board.Reset.RequestWarmReset();
            else
            {
                StandardController controller = scheduled.ControllerPort == 1 ? board.Controller1! : board.Controller2!;
                controller.PressedButtons = scheduled.Buttons;
            }
        }

        try
        {
            board.StepClockEdge(advanced);
        }
        catch (UndefinedHardwareSampleException exception)
        {
            int quietTransitions = advanced - 1;
            settledClock = settledClock with
            {
                Edge = attemptedEdge - 1,
                CpuCyclePhase = settledClock.CpuCyclePhase + quietTransitions
            };
            StopMeasuringRun();
            powerState = MachinePowerState.Faulted;
            fault = new MachineFault(sessionId, attemptedEdge, settledClock.Edge, exception.Access,
                exception.SampleAddress, exception.Sample);
            CloseObservationReaders();
            return false;
        }

        settledClock = ReadSettledClock(board);
        validationObserver?.Invoke(board);
        PublishSettledEdge(board);
        return true;
    }

    private MachineState MaterializeMachineState() => new(sessionId, settledClock.Edge, powerState,
        settledClock.ResetAsserted, settledClock.CpuCyclePhase, settledClock.Scanline,
        settledClock.Dot, fault);

    private static SettledClockState ReadSettledClock(Motherboard board) => new(board.MasterTransition,
        !board.Reset.ResetN.Value, board.Cpu.CpuCyclePhase, board.Ppu.Scanline, board.Ppu.Dot);

    private void RunMachine(long generation)
    {
        while (true)
        {
            lock (executionLock)
            {
                if (disposed || runnerGeneration != generation || powerState != MachinePowerState.Running)
                    return;

                // Give an admitted control the boundary before scheduling another edge.
                if (nextAdmission <= Volatile.Read(ref requestedAdmission))
                {
                    Monitor.Wait(executionLock);
                    continue;
                }

                int limit = RunnerBatchTransitions;
                if (masterEdgesPerSecond is double rate)
                {
                    long now = Stopwatch.GetTimestamp();
                    double available = Stopwatch.GetElapsedTime(pacingStartTimestamp, now).TotalSeconds * rate
                        - (settledClock.Edge - pacingStartEdge);
                    // After a host stall, resume from the current emulated edge.
                    // Replaying the full wall-clock debt delivers stale output in a burst.
                    if (available > Math.Max(1, rate * MaximumPacingLagSeconds))
                    {
                        pacingStartTimestamp = now;
                        pacingStartEdge = settledClock.Edge;
                        available = 1;
                    }
                    // Wait for a useful batch. At low rates use the transitions
                    // due in one millisecond, with a minimum of one.
                    int minimumBatch = (int)Math.Clamp(rate / 1_000, 1, RunnerBatchTransitions);
                    if (available < minimumBatch)
                    {
                        double dueInSeconds = (minimumBatch - available) / rate;
                        int waitMilliseconds = (int)Math.Clamp(Math.Ceiling(dueInSeconds * 1_000), 1, 1_000);
                        Monitor.Wait(executionLock, waitMilliseconds);
                        continue;
                    }
                    limit = (int)Math.Min(limit, Math.Floor(available));
                }

                // Check admission at every settled action while sharing one
                // lock acquisition and pacing calculation across the batch.
                do
                {
                    if (!Advance(limit, out int advanced))
                        return;
                    limit -= advanced;
                }
                while (limit > 0 && nextAdmission > Volatile.Read(ref requestedAdmission));
            }
        }
    }

    private void RestartPacingClock()
    {
        pacingStartTimestamp = Stopwatch.GetTimestamp();
        pacingStartEdge = settledClock.Edge;
    }

    private void StopMeasuringRun()
    {
        if (runningSince is long started)
            activeExecutionTicks += Stopwatch.GetTimestamp() - started;
        runningSince = null;
    }

    private MachineState MeasureManualStep(Action step)
    {
        long started = Stopwatch.GetTimestamp();
        try
        {
            step();
            return MaterializeMachineState();
        }
        finally
        {
            activeExecutionTicks += Stopwatch.GetTimestamp() - started;
        }
    }

    private void RequirePowerState(MachinePowerState required)
    {
        if (powerState != required)
            throw new InvalidOperationException($"The machine must be {required} for this operation.");
    }

    private void AdmitControl(Action control) => AdmitControl(() =>
    {
        control();
        return true;
    });

    private T AdmitControl<T>(Func<T> control) => InAdmissionOrder(() =>
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return control();
    });

    private T InAdmissionOrder<T>(Func<T> control)
    {
        long admission = Interlocked.Increment(ref requestedAdmission);
        lock (executionLock)
        {
            while (admission != nextAdmission)
                Monitor.Wait(executionLock);

            try
            {
                return control();
            }
            finally
            {
                nextAdmission++;
                Monitor.PulseAll(executionLock);
            }
        }
    }

    // A failed transition can change live chip fields. Keep the last successful clock boundary by value.
    private readonly record struct SettledClockState(ulong Edge, bool ResetAsserted,
        int CpuCyclePhase, int Scanline, int Dot);
}
