using System.Collections.ObjectModel;

namespace SDNES.Observation;

public sealed record ObservationBatch<T>(IReadOnlyList<T> Records, ulong DroppedCount, bool Closed)
{
    public ulong? FinalEdge { get; init; }

    // Reader batches own a stable array. Caller-supplied lists are copied.
    public ReadOnlySpan<T> AsSpan() =>
        Records is ObservationSnapshot<T> snapshot ? snapshot.AsSpan() : Records.ToArray();
}

internal sealed class ObservationSnapshot<T>(T[] records) : ReadOnlyCollection<T>(records)
{
    public ReadOnlySpan<T> AsSpan() => (T[])Items;
}

public sealed class ObservationReader<T> : IDisposable
{
    private readonly object bufferLock = new();
    private readonly Queue<T> records = new();
    private readonly int capacity;
    private ulong droppedCount;
    private bool closed;
    private ulong? finalEdge;

    internal ObservationReader(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        this.capacity = capacity;
    }

    internal bool Closed
    {
        get
        {
            lock (bufferLock)
                return closed;
        }
    }

    internal void Publish(T record)
    {
        lock (bufferLock)
        {
            if (closed)
                return;
            Enqueue(record);
        }
    }

    internal void Publish(ReadOnlySpan<T> settledRecords)
    {
        lock (bufferLock)
        {
            if (closed)
                return;
            foreach (T record in settledRecords)
                Enqueue(record);
        }
    }

    private void Enqueue(T record)
    {
        if (records.Count == capacity)
        {
            records.Dequeue();
            droppedCount++;
        }
        records.Enqueue(record);
    }

    public ObservationBatch<T> ReadAvailable()
    {
        lock (bufferLock)
        {
            T[] snapshot = records.ToArray();
            records.Clear();
            return new ObservationBatch<T>(new ObservationSnapshot<T>(snapshot), droppedCount, closed) { FinalEdge = finalEdge };
        }
    }

    public void Dispose()
    {
        lock (bufferLock)
            closed = true;
    }

    internal void CloseAtEdge(ulong edge)
    {
        lock (bufferLock)
        {
            if (!closed)
            {
                finalEdge = edge;
                closed = true;
            }
        }
    }
}
