using Microsoft.VisualStudio.TestTools.UnitTesting;
using SDNES.Hardware;

namespace SDNES.Tests.Hardware;

[TestClass]
public sealed class DataBus8Tests
{
    private const byte TestedLine = 0x20;

    [TestMethod]
    public void ResolutionMatchesAllTwoDriverCombinationsForOneLine()
    {
        foreach (LineDrive first in Enum.GetValues<LineDrive>())
        {
            foreach (LineDrive second in Enum.GetValues<LineDrive>())
            {
                var bus = new DataBus8();
                DataBusDriver firstDriver = bus.ConnectDriver();
                DataBusDriver secondDriver = bus.ConnectDriver();
                SetLineDrive(firstDriver, first);
                SetLineDrive(secondDriver, second);

                bus.Resolve();

                bool hasDriver = first != LineDrive.Released || second != LineDrive.Released;
                bool conflicts = (first, second) is (LineDrive.High, LineDrive.Low)
                    or (LineDrive.Low, LineDrive.High);
                bool known = hasDriver && !conflicts
                    && first != LineDrive.Unknown && second != LineDrive.Unknown;
                bool high = known && (first == LineDrive.High || second == LineDrive.High);
                string scenario = $"{first} with {second}";

                Assert.AreEqual(hasDriver ? TestedLine : (byte)0, bus.DrivenMask, scenario);
                Assert.AreEqual(conflicts ? TestedLine : (byte)0, bus.ConflictMask, scenario);
                Assert.AreEqual(known ? TestedLine : (byte)0, bus.KnownMask, scenario);
                Assert.AreEqual(high ? TestedLine : (byte)0, bus.Value, scenario);
            }
        }
    }

    [TestMethod]
    public void AttachingOrChangingADriverLeavesPreviousSampleUntilResolution()
    {
        var bus = new DataBus8();
        DataBusDriver driver = bus.ConnectDriver();
        driver.Drive(0x96);
        bus.Resolve();

        driver.Drive(0xC7);
        Assert.AreEqual((byte)0x96, bus.Value);
        Assert.AreEqual(byte.MaxValue, bus.KnownMask);

        bus.Resolve();
        Assert.AreEqual((byte)0xC7, bus.Value);

        DataBusDriver addedDriver = bus.ConnectDriver();
        addedDriver.Drive(0x08, 0x08);
        Assert.AreEqual((byte)0, bus.ConflictMask);
        bus.Resolve();
        Assert.AreEqual((byte)0x08, bus.ConflictMask);
        Assert.AreEqual((byte)0xF7, bus.KnownMask);
    }

    [TestMethod]
    [DataRow(true, 0x55)]
    [DataRow(false, 0xE5)]
    public void MixedKnownAndConflictingDriveRefreshesOnlyQualifiedKnownBits(
        bool externalTransferCompleted, int expectedRetainedByte)
    {
        var bus = new DataBus8(initialRetainedValue: 0xE5);
        DataBusDriver device = bus.ConnectDriver();
        DataBusDriver otherDevice = bus.ConnectDriver();
        device.Drive(0x50, 0xF0);
        otherDevice.Drive(0, 0x40);
        bus.Resolve();

        Assert.AreEqual((byte)0x40, bus.ConflictMask);
        Assert.AreEqual((byte)0xBF, bus.KnownMask);
        Assert.AreEqual((byte)0xF0, bus.DrivenMask);
        if (externalTransferCompleted)
            bus.RetainCompletedTransfer();

        device.Release();
        otherDevice.Release();
        bus.Resolve();

        Assert.AreEqual((byte)expectedRetainedByte, bus.Value);
        Assert.AreEqual(byte.MaxValue, bus.KnownMask);
        Assert.AreEqual((byte)0, bus.DrivenMask);
    }

    [TestMethod]
    public void SelectedDriverRetentionCannotRefreshAnUnresolvedBit()
    {
        var bus = new DataBus8(initialRetainedValue: 0xA0);
        DataBusDriver rom = bus.ConnectDriver();
        DataBusDriver controller = bus.ConnectDriver();
        rom.Drive(0, 3);
        controller.Drive(3, 3);
        bus.Resolve(lowDominantConflictMask: 1);
        Assert.AreEqual((byte)3, bus.ConflictMask);
        Assert.AreEqual((byte)0xFD, bus.KnownMask);

        bus.RetainCompletedTransfer(controller.DrivenValue, controller.KnownMask);
        rom.Release();
        controller.Release();
        bus.Resolve();
        Assert.AreEqual((byte)0xA1, bus.Value);
    }

    [TestMethod]
    public void QualifiedLowDominancePreservesConflictForInspection()
    {
        var bus = new DataBus8(initialRetainedValue: 0);
        bus.ConnectDriver().Drive(0xA5);
        bus.ConnectDriver().Drive(0x3C);

        bus.Resolve(lowDominantConflictMask: byte.MaxValue);

        Assert.AreEqual((byte)0x24, bus.Value);
        Assert.AreEqual((byte)0x99, bus.ConflictMask);
        Assert.AreEqual(byte.MaxValue, bus.KnownMask);

        // The same drives can resolve differently when the circuit's qualification changes.
        bus.Resolve();
        Assert.AreEqual((byte)0x24, bus.Value);
        Assert.AreEqual((byte)0x99, bus.ConflictMask);
        Assert.AreEqual((byte)0x66, bus.KnownMask);
    }

    [TestMethod]
    public void FullByteDrivesAndMaskedSourcesShareOneSettledSample()
    {
        var bus = new DataBus8(initialRetainedValue: 0x04);
        bus.SetChipDrive(0xA5);
        bus.SetExternalDrive(0x3C);
        bus.ConnectDriver().DriveWithKnownMask(0, driveMask: 0x04, knownMask: 0);

        Assert.AreEqual((byte)0x04, bus.Value);
        bus.Resolve(lowDominantConflictMask: byte.MaxValue);
        Assert.AreEqual((byte)0x20, bus.Value);
        Assert.AreEqual((byte)0x99, bus.ConflictMask);
        Assert.AreEqual((byte)0xFB, bus.KnownMask);

        bus.RetainCompletedTransfer();
        bus.SetChipDrive(null);
        bus.SetExternalDrive(null);
        bus.Resolve();

        Assert.AreEqual((byte)0x20, bus.Value);
        Assert.AreEqual((byte)0x04, bus.DrivenMask);
        Assert.AreEqual((byte)0xFB, bus.KnownMask);
    }

    [TestMethod]
    public void LowDominanceOnlyResolvesKnownOpposingDriversOnQualifiedLines()
    {
        var bus = new DataBus8();
        bus.ConnectDriver().Drive(0x07, 0x07);
        bus.ConnectDriver().DriveWithKnownMask(0, 0x07, 0x03);

        bus.Resolve(lowDominantConflictMask: 0x05);

        Assert.AreEqual((byte)0x07, bus.DrivenMask);
        Assert.AreEqual((byte)0x03, bus.ConflictMask);
        Assert.AreEqual((byte)0x01, bus.KnownMask);
        Assert.AreEqual((byte)0, bus.Value);
    }

    private enum LineDrive
    {
        Released,
        Low,
        High,
        Unknown
    }

    private static void SetLineDrive(DataBusDriver driver, LineDrive lineDrive)
    {
        switch (lineDrive)
        {
            case LineDrive.Released:
                driver.Release();
                break;
            case LineDrive.Low:
                driver.Drive(0, TestedLine);
                break;
            case LineDrive.High:
                driver.Drive(TestedLine, TestedLine);
                break;
            case LineDrive.Unknown:
                driver.DriveWithKnownMask(0, TestedLine, knownMask: 0);
                break;
        }
    }
}
