using SDNES.Hardware;

namespace SDNES.Observation;

public enum TraceTriggerKind
{
    Rising,
    Falling,
    MaskedEquals
}

public sealed record TraceTrigger(string SignalId, TraceTriggerKind Kind, uint Mask, uint Value = 0);

public enum TraceRecordKind
{
    Initial,
    Trigger,
    Change
}

public readonly record struct TraceRecord(ulong Edge, string SignalId, TraceRecordKind Kind, SignalReading Reading);

internal sealed class TraceCapture : IDisposable
{
    private readonly FixtureObservations fixture;
    private readonly ObservationReader<TraceRecord> records;
    private readonly int[] signalIndices;
    private readonly SignalReading[] previousReadings;
    private readonly TraceRecord[] recordsAtThisEdge;
    private readonly TraceTrigger? trigger;
    private readonly int triggerSignalIndex;
    private SignalReading previousTriggerReading;
    private bool triggered;

    internal TraceCapture(
        FixtureObservations fixture, Motherboard board, ulong edge,
        int[] signalIndices, int capacity, TraceTrigger? trigger)
    {
        this.fixture = fixture;
        records = new ObservationReader<TraceRecord>(capacity);
        this.signalIndices = signalIndices;
        previousReadings = new SignalReading[signalIndices.Length];
        recordsAtThisEdge = new TraceRecord[signalIndices.Length];
        this.trigger = trigger;

        if (trigger is not null)
        {
            triggerSignalIndex = FixtureReadings.IndexOf(trigger.SignalId);
            int width = FixtureReadings.Descriptions[triggerSignalIndex].Width;
            uint widthMask = (1U << width) - 1;
            if (trigger.Mask == 0 || (trigger.Mask & ~widthMask) != 0 || (trigger.Value & ~trigger.Mask) != 0
                || !Enum.IsDefined(trigger.Kind)
                || (trigger.Kind != TraceTriggerKind.MaskedEquals && !System.Numerics.BitOperations.IsPow2(trigger.Mask)))
                throw new ArgumentException("Use a valid signal mask and one bit for a rising or falling trigger.", nameof(trigger));

            previousTriggerReading = FixtureReadings.ReadSettledSignal(board, triggerSignalIndex);
        }
        else
        {
            triggered = true;
        }

        PublishSelected(edge, board, TraceRecordKind.Initial);
    }

    internal void ObserveEdge(ulong edge, Motherboard board)
    {
        if (!triggered)
        {
            SignalReading triggerReading = FixtureReadings.ReadSettledSignal(board, triggerSignalIndex);
            triggered = TriggerMatches(trigger!, previousTriggerReading, triggerReading);
            previousTriggerReading = triggerReading;
            if (triggered)
                PublishSelected(edge, board, TraceRecordKind.Trigger);
            return;
        }

        PublishSelected(edge, board, TraceRecordKind.Change);
    }

    public ObservationBatch<TraceRecord> ReadAvailable() => records.ReadAvailable();
    public void Dispose()
    {
        if (!records.Closed)
            fixture.Detach(this);
    }

    internal void CloseAtEdge(ulong edge) => records.CloseAtEdge(edge);

    private void PublishSelected(ulong edge, Motherboard board, TraceRecordKind kind)
    {
        int recorded = 0;
        for (int selected = 0; selected < signalIndices.Length; selected++)
        {
            int index = signalIndices[selected];
            SignalReading reading = FixtureReadings.ReadSettledSignal(board, index);
            if (kind != TraceRecordKind.Change || previousReadings[selected] != reading)
                recordsAtThisEdge[recorded++] = new TraceRecord(edge, FixtureReadings.Descriptions[index].Id, kind, reading);
            previousReadings[selected] = reading;
        }

        // A drain or close must see the whole settled edge, even if the buffer later drops records.
        if (recorded != 0)
            records.Publish(recordsAtThisEdge.AsSpan(0, recorded));
    }

    private static bool TriggerMatches(TraceTrigger trigger, SignalReading previous, SignalReading current)
    {
        uint mask = trigger.Mask;
        if ((current.KnownMask & mask) != mask)
            return false;
        if (trigger.Kind == TraceTriggerKind.MaskedEquals)
            return (current.Value & mask) == trigger.Value;
        if ((previous.KnownMask & mask) != mask)
            return false;

        return trigger.Kind == TraceTriggerKind.Rising
            ? (previous.Value & mask) == 0 && (current.Value & mask) != 0
            : (previous.Value & mask) != 0 && (current.Value & mask) == 0;
    }
}
