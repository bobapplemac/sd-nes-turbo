namespace SDNES.Hardware;

internal sealed class DataBus8
{
    public const byte ControllerDriveMask = 0x1F;
    private const int Released = -1;
    private int chipDrive = Released;
    private int externalDrive = Released;
    private int controllerDrive = Released;
    private DataBusDriver[] maskedDrivers = [];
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

    public void SetChipDrive(byte? value) => SetDrive(ref chipDrive, value is byte data ? data : Released);

    public void SetExternalDrive(byte? value) => SetDrive(ref externalDrive, value is byte data ? data : Released);

    public void SetControllerDrive(bool? serialBit) => SetDrive(ref controllerDrive, serialBit switch
    {
        true => 1,
        false => 0,
        null => Released
    });

    private void SetDrive(ref int drive, int nextDrive)
    {
        if (drive == nextDrive)
            return;
        drive = nextDrive;
        resolutionPending = true;
    }

    public DataBusDriver ConnectDriver()
    {
        var driver = new DataBusDriver(this);
        maskedDrivers = [.. maskedDrivers, driver];
        return driver;
    }

    public void Resolve(byte lowDominantConflictMask = 0)
    {
        // Driver changes leave the closing sample intact until this settle point.
        if (!resolutionPending && resolvedLowDominantConflictMask == lowDominantConflictMask)
            return;

        // The PPU address/data bus normally has just one active source.
        if (!retainsUndrivenBits && maskedDrivers.Length == 0 && controllerDrive == Released
            && (chipDrive == Released || externalDrive == Released))
        {
            int data = Math.Max(chipDrive, externalDrive);
            DrivenMask = KnownMask = data == Released ? (byte)0 : byte.MaxValue;
            Value = (byte)Math.Max(data, 0);
            ConflictMask = 0;
            resolvedLowDominantConflictMask = lowDominantConflictMask;
            resolutionPending = false;
            return;
        }

        int drivenHigh = Math.Max(chipDrive, 0) | Math.Max(externalDrive, 0);
        int drivenLow = (chipDrive == Released ? 0 : chipDrive ^ 0xFF)
            | (externalDrive == Released ? 0 : externalDrive ^ 0xFF);
        if (controllerDrive != Released)
        {
            drivenHigh |= controllerDrive;
            drivenLow |= ControllerDriveMask ^ controllerDrive;
        }
        int undefinedDrive = 0;

        foreach (DataBusDriver driver in maskedDrivers)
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

    public void RetainCompletedTransfer(bool retainControllerBits = false)
    {
        if (!retainsUndrivenBits)
            throw new InvalidOperationException("This bus has no retained data.");

        // A cycle may refresh individual bits even when another bit is indeterminate.
        int refreshMask = DrivenMask & KnownMask;
        int controllerRefreshMask = retainControllerBits && controllerDrive != Released ? refreshMask & ControllerDriveMask : 0;
        byte nextRetainedValue = (byte)((retainedValue & ~refreshMask) | (Value & refreshMask & ~controllerRefreshMask)
            | (controllerDrive & controllerRefreshMask));
        if (nextRetainedValue != retainedValue)
        {
            retainedValue = nextRetainedValue;
            resolutionPending = true;
        }
    }
}
