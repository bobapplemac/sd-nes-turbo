using System.Runtime.CompilerServices;
using SDNES.Hardware;

namespace SDNES.Observation;

// Keeps the directed timing assertions independent of production A/V readers.
internal sealed class FixtureObservations
{
    private static readonly ConditionalWeakTable<NesMachine, FixtureObservations> Fixtures = new();
    private readonly List<TraceCapture> captures = [];
    private ulong edge;

    public static NesMachine CreateMachine(int ppuStartupOffset = 0)
    {
        var fixture = new FixtureObservations();
        var machine = new NesMachine(ppuStartupOffset, fixture.Observe);
        Fixtures.Add(machine, fixture);
        return machine;
    }

    public static TraceCapture CreateTraceCapture(NesMachine machine, string[] ids, int capacity, TraceTrigger? trigger)
    {
        FixtureObservations fixture = Fixtures.GetValue(machine,
            _ => throw new InvalidOperationException("Use a validation machine for timed fixture observations."));
        Motherboard board = machine.GetValidationBoard();
        ulong edge = board.MasterTransition;
        int[] indices = ids.Select(FixtureReadings.IndexOf).Distinct().ToArray();
        var capture = new TraceCapture(fixture, board, edge, indices, capacity, trigger);
        fixture.captures.Add(capture);
        fixture.edge = edge;
        return capture;
    }

    private void Observe(Motherboard board)
    {
        edge = board.MasterTransition;
        foreach (TraceCapture capture in captures)
            capture.ObserveEdge(edge, board);
    }

    public void Detach(TraceCapture capture)
    {
        captures.Remove(capture);
        capture.CloseAtEdge(edge);
    }
}

internal static class FixtureObservationExtensions
{
    public static TraceCapture CreateTraceCapture(this NesMachine machine, string[] ids, int capacity,
        TraceTrigger? trigger = null) => FixtureObservations.CreateTraceCapture(machine, ids, capacity, trigger);

    public static MachineSnapshot GetSnapshot(this NesMachine machine, params string[] ids)
    {
        Motherboard board = machine.GetValidationBoard();
        IEnumerable<string> selected = ids.Length == 0 ? FixtureReadings.Descriptions.Select(signal => signal.Id) : ids;
        return new MachineSnapshot(machine.GetState(), selected.Distinct().ToDictionary(id => id,
            id => FixtureReadings.ReadSettledSignal(board, FixtureReadings.IndexOf(id))));
    }
}

internal sealed record MachineSnapshot(MachineState State, IReadOnlyDictionary<string, SignalReading> Signals);

internal sealed record SignalDescription(string Id, int Width);
public readonly record struct SignalReading(uint Value, uint DrivenMask, uint KnownMask, uint ConflictMask);
