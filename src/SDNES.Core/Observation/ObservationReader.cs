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
    private TaskCompletionSource<bool>? pendingRead;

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

    internal bool Publish(T record)
    {
        lock (bufferLock)
        {
            if (closed)
                return false;
            Enqueue(record);
            CompletePendingRead(canRead: true);
            return true;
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
            if (!settledRecords.IsEmpty)
                CompletePendingRead(canRead: true);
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

    /// <summary>Waits until a record can be read, or returns false after the reader closes and drains.</summary>
    public Task<bool> WaitToReadAsync()
    {
        lock (bufferLock)
        {
            if (records.Count != 0)
                return Task.FromResult(true);
            if (closed)
                return Task.FromResult(false);
            return (pendingRead ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
        }
    }

    private void CompletePendingRead(bool canRead)
    {
        if (pendingRead is not TaskCompletionSource<bool> waiting)
            return;
        pendingRead = null;
        waiting.SetResult(canRead);
    }

    public void Dispose()
    {
        lock (bufferLock)
        {
            closed = true;
            CompletePendingRead(canRead: false);
        }
    }

    internal void CloseAtEdge(ulong edge)
    {
        lock (bufferLock)
        {
            if (!closed)
            {
                finalEdge = edge;
                closed = true;
                CompletePendingRead(canRead: false);
            }
        }
    }
}
