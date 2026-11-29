namespace SDNES.Hardware;

internal static class DataBusFixtureExtensions
{
    public static DataBusDriver ConnectDriver(this DataBus8 bus)
    {
        if (bus.InjectedDrives is not FixtureDrives drives)
        {
            drives = new FixtureDrives();
            bus.InjectedDrives = drives;
        }

        var driver = new DataBusDriver(bus);
        drives.Drivers.Add(driver);
        return driver;
    }

    private sealed class FixtureDrives : DataBus8.IInjectedDrives
    {
        public List<DataBusDriver> Drivers { get; } = [];

        public (byte High, byte Low, byte Undefined) Read()
        {
            int high = 0;
            int low = 0;
            int undefined = 0;
            foreach (DataBusDriver driver in Drivers)
            {
                high |= driver.KnownMask & driver.DrivenValue;
                low |= driver.KnownMask & ~driver.DrivenValue;
                undefined |= driver.DriveMask & ~driver.KnownMask;
            }
            return ((byte)high, (byte)low, (byte)undefined);
        }
    }
}

internal sealed class DataBusDriver(DataBus8 bus)
{
    public byte DrivenValue { get; private set; }
    public byte DriveMask { get; private set; }
    public byte KnownMask { get; private set; }

    public void Drive(byte value, byte driveMask = byte.MaxValue)
    {
        DriveWithKnownMask(value, driveMask, driveMask);
    }

    public void DriveWithKnownMask(byte value, byte driveMask, byte knownMask)
    {
        byte knownDrivenMask = (byte)(knownMask & driveMask);
        if (DrivenValue == value && DriveMask == driveMask && KnownMask == knownDrivenMask)
            return;

        DrivenValue = value;
        DriveMask = driveMask;
        KnownMask = knownDrivenMask;
        bus.MarkDriveChanged();
    }

    public void Release()
    {
        Drive(0, 0);
    }
}
