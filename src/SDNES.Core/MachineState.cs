namespace SDNES;

public enum MachinePowerState
{
    Off,
    Paused,
    Running,
    Faulted
}

public readonly record struct HardwareFaultSample(string? SignalId, byte Value, byte DrivenMask, byte KnownMask, byte ConflictMask)
{
    public byte UndefinedMask => (byte)~KnownMask;
}

public sealed record MachineFault(Guid SessionId, ulong AttemptedEdge, ulong LastCompletedEdge, string Access,
    int? Address, HardwareFaultSample Sample)
{
    public byte KnownMask => Sample.KnownMask;
}

public sealed record MachineState(
    Guid SessionId,
    ulong Edge,
    MachinePowerState PowerState,
    bool ResetAsserted,
    int CpuCyclePhase,
    int Scanline,
    int Dot,
    MachineFault? Fault);

public sealed record MachineControlSnapshot(
    MachineState State,
    bool CartridgeInserted,
    double? TargetMasterEdgesPerSecond);

public readonly record struct MachinePerformanceSnapshot(Guid SessionId, MachinePowerState PowerState,
    ulong MasterTransitions, ulong CpuCycles, ulong PpuDots, ulong GeneratedFrames,
    TimeSpan ActiveWallTime, double? TargetMasterEdgesPerSecond);

public enum MachineInputKind
{
    ControllerButtons,
    WarmReset
}

public sealed record ScheduledInput(
    ulong TargetEdge,
    ulong AdmissionOrder,
    MachineInputKind Kind,
    int? ControllerPort,
    ControllerButtons Buttons);
