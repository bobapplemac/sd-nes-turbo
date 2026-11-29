namespace SDNES.Hardware;

internal sealed class DataBus8
{
    private DataBusDriver[] drivers = [];
    private readonly bool retainsUndrivenBits;
    private byte retainedValue;
    private bool resolutionPending = true;
    private byte resolvedLowDominantConflictMask;

    public DataBus8()
    {
    }

    public DataBus8(byte initialRetainedValue)
    {
        retainsUndrivenBits = true;
        retainedValue = initialRetainedValue;
        Value = initialRetainedValue;
        KnownMask = byte.MaxValue;
    }

    public byte Value { get; private set; }
    public byte DrivenMask { get; private set; }
    public byte KnownMask { get; private set; }
    public byte ConflictMask { get; private set; }
    public bool ResolutionPending => resolutionPending;
    public string? SignalId { get; init; }

    public HardwareFaultSample ReadFaultSample() => new(SignalId, Value, DrivenMask, KnownMask, ConflictMask);

    public DataBusDriver ConnectDriver()
    {
        var driver = new DataBusDriver(this);
        drivers = [.. drivers, driver];
        return driver;
    }

    public void Resolve(byte lowDominantConflictMask = 0)
    {
        // Driver changes leave the closing sample intact until this settle point.
        if (!resolutionPending && resolvedLowDominantConflictMask == lowDominantConflictMask)
            return;

        // The PPU address/data bus normally has just one active source.
        if (!retainsUndrivenBits && drivers.Length == 2)
        {
            DataBusDriver first = drivers[0];
            DataBusDriver second = drivers[1];
            if (first.DriveMask == 0 || second.DriveMask == 0)
            {
                DataBusDriver source = first.DriveMask == 0 ? second : first;
                DrivenMask = source.DriveMask;
                KnownMask = source.KnownMask;
                Value = (byte)(source.DrivenValue & KnownMask);
                ConflictMask = 0;
                resolvedLowDominantConflictMask = lowDominantConflictMask;
                resolutionPending = false;
                return;
            }
        }

        int drivenHigh = 0;
        int drivenLow = 0;
        int undefinedDrive = 0;

        foreach (DataBusDriver driver in drivers)
        {
            drivenHigh |= driver.KnownMask & driver.DrivenValue;
            drivenLow |= driver.KnownMask & ~driver.DrivenValue;
            undefinedDrive |= driver.DriveMask & ~driver.KnownMask;
        }

        DrivenMask = (byte)(drivenHigh | drivenLow | undefinedDrive);
        ConflictMask = (byte)(drivenHigh & drivenLow);

        // Only the circuit that selects the actual drivers can qualify low dominance.
        int unresolvedConflict = ConflictMask & ~lowDominantConflictMask;
        int knownDriven = DrivenMask & ~(unresolvedConflict | undefinedDrive);
        int knownUndriven = retainsUndrivenBits ? ~DrivenMask & byte.MaxValue : 0;

        KnownMask = (byte)(knownDriven | knownUndriven);
        Value = (byte)((drivenHigh & ~drivenLow & knownDriven) | (retainedValue & knownUndriven));
        resolvedLowDominantConflictMask = lowDominantConflictMask;
        resolutionPending = false;
    }

    internal void MarkDriveChanged() => resolutionPending = true;

    public void RetainCompletedTransfer(byte selectedDriverValue = 0, byte selectedDriverKnownMask = 0)
    {
        if (!retainsUndrivenBits)
            throw new InvalidOperationException("This bus has no retained data.");

        // A cycle may refresh individual bits even when another bit is indeterminate.
        int refreshMask = DrivenMask & KnownMask;
        int selectedDriverRefreshMask = refreshMask & selectedDriverKnownMask;
        byte nextRetainedValue = (byte)((retainedValue & ~refreshMask) | (Value & refreshMask & ~selectedDriverRefreshMask)
            | (selectedDriverValue & selectedDriverRefreshMask));
        if (nextRetainedValue != retainedValue)
        {
            retainedValue = nextRetainedValue;
            resolutionPending = true;
        }
    }
}
