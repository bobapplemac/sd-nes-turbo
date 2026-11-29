using Microsoft.VisualStudio.TestTools.UnitTesting;
using SDNES.Hardware;

namespace SDNES.Tests.Hardware;

[TestClass]
public sealed class MemoryAccessTests
{
    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public void ClosingWriteUsesPreviousAddressAndSettledDataExactlyOnce(bool deselectWram, bool switchToRead)
    {
        var fixture = new SramFixture();
        fixture.OpenWrite(0x0010, 0x3C);
        fixture.CpuDriver.Drive(0x96);
        fixture.Bus.Resolve();
        Assert.AreEqual((byte)0, fixture.Sram.ReadPhysicalByte(0x0010));

        fixture.Board.CpuAddress.Value = 0x0011;
        fixture.CpuDriver.Drive(0xC7);
        fixture.Board.M2.Value = !deselectWram;
        fixture.Board.CpuRead.Value = switchToRead;
        fixture.Board.SettleCpuMemoryPins();
        Assert.AreEqual((byte)0x96, fixture.Sram.ReadPhysicalByte(0x0010));
        Assert.AreEqual((byte)0, fixture.Sram.ReadPhysicalByte(0x0011));

        // Re-evaluate with the new bus state to expose an accidental second write.
        fixture.Board.SettleCpuMemoryPins();
        Assert.AreEqual((byte)0x96, fixture.Sram.ReadPhysicalByte(0x0010));
        Assert.AreEqual((byte)0, fixture.Sram.ReadPhysicalByte(0x0011));
    }

    [TestMethod]
    public void HeldWriteUsesTheMostRecentAddressAndSettledByte()
    {
        var fixture = new SramFixture();
        fixture.OpenWrite(0x0810, 0x3C);
        fixture.Board.CpuAddress.Value = 0x1811;
        fixture.CpuDriver.Drive(0xA5);
        fixture.Board.SettleCpuMemoryPins();
        Assert.AreEqual((byte)0, fixture.Sram.ReadPhysicalByte(0x0010));
        Assert.AreEqual((byte)0, fixture.Sram.ReadPhysicalByte(0x0011));

        fixture.Board.M2.Value = false;
        fixture.Board.SettleCpuMemoryPins();
        Assert.AreEqual((byte)0, fixture.Sram.ReadPhysicalByte(0x0010));
        Assert.AreEqual((byte)0xA5, fixture.Sram.ReadPhysicalByte(0x0011));
    }

    [TestMethod]
    public void WramReadFollowsMirroredAddressAndReleasesWhenDeselected()
    {
        var fixture = new SramFixture();
        fixture.OpenWrite(0x1810, 0xA5);
        fixture.Board.M2.Value = false;
        fixture.Board.SettleCpuMemoryPins();
        fixture.CpuDriver.Release();

        fixture.Board.CpuRead.Value = true;
        fixture.Board.M2.Value = true;
        fixture.Board.CpuAddress.Value = 0x0810;
        fixture.Board.SettleCpuMemoryPins();
        fixture.Bus.Resolve();
        Assert.AreEqual((byte)0xA5, fixture.Bus.Value);
        Assert.AreEqual(byte.MaxValue, fixture.Bus.DrivenMask);

        fixture.Board.CpuAddress.Value = 0x0011;
        fixture.Board.SettleCpuMemoryPins();
        fixture.Bus.Resolve();
        Assert.AreEqual((byte)0, fixture.Bus.Value);
        Assert.AreEqual(byte.MaxValue, fixture.Bus.DrivenMask);

        fixture.Board.M2.Value = false;
        fixture.Board.SettleCpuMemoryPins();
        fixture.Bus.Resolve();
        Assert.AreEqual((byte)0, fixture.Bus.DrivenMask);
    }

    [TestMethod]
    public void CiramReadReleasesUnderEitherDisable()
    {
        var board = new Motherboard();
        board.CiramChipEnableN.Value = false;
        board.PpuReadN.Value = false;
        board.SettlePpuMemoryPins();
        Assert.AreEqual(byte.MaxValue, board.PpuAddressData.DrivenMask);

        board.PpuReadN.Value = true;
        board.SettlePpuMemoryPins();
        Assert.AreEqual((byte)0, board.PpuAddressData.DrivenMask);

        board.PpuReadN.Value = false;
        board.SettlePpuMemoryPins();
        Assert.AreEqual(byte.MaxValue, board.PpuAddressData.DrivenMask);
        board.CiramChipEnableN.Value = true;
        board.SettlePpuMemoryPins();
        Assert.AreEqual((byte)0, board.PpuAddressData.DrivenMask);
    }

    [TestMethod]
    public void UnknownClosingDataLeavesStorageUnchanged()
    {
        var fixture = new SramFixture();
        fixture.OpenWrite(0x0010, 0x70);
        fixture.CpuDriver.DriveWithKnownMask(0x96, byte.MaxValue, 0xFE);
        fixture.Bus.ConnectDriver().Drive(0, 0x80);
        fixture.Bus.Resolve();
        fixture.CpuDriver.Drive(0xC7);
        fixture.Board.M2.Value = false;

        UndefinedSramWriteException fault =
            Assert.ThrowsExactly<UndefinedSramWriteException>(fixture.Board.SettleCpuMemoryPins);

        Assert.AreEqual(0x0010, fault.PhysicalAddress);
        Assert.AreEqual((byte)0x7E, fault.KnownMask);
        Assert.AreEqual((byte)0x16, fault.Sample.Value);
        Assert.AreEqual(byte.MaxValue, fault.Sample.DrivenMask);
        Assert.AreEqual((byte)0x80, fault.Sample.ConflictMask);
        Assert.AreEqual((byte)0x81, fault.Sample.UndefinedMask);
        Assert.AreEqual((byte)0, fixture.Sram.ReadPhysicalByte(0x0010));
    }

    [TestMethod]
    public void CancelledWindowDoesNotStoreAtForcedPinRelease()
    {
        var fixture = new SramFixture();
        fixture.OpenWrite(0x0010, 0xA5);
        fixture.Sram.CancelWriteWindow();
        fixture.Board.M2.Value = false;
        fixture.Board.SettleCpuMemoryPins();

        Assert.AreEqual((byte)0, fixture.Sram.ReadPhysicalByte(0x0010));
    }

    private sealed class SramFixture
    {
        public Motherboard Board { get; } = new();
        public DataBus8 Bus => Board.CpuData;
        public Ram Sram => Board.Wram;
        public DataBusDriver CpuDriver { get; }

        public SramFixture()
        {
            Board.CpuBusValid.Value = true;
            Board.M2Driven.Value = true;
            CpuDriver = Bus.ConnectDriver();
        }

        public void OpenWrite(ushort address, byte data)
        {
            Board.CpuAddress.Value = address;
            Board.M2.Value = true;
            Board.CpuRead.Value = false;
            CpuDriver.Drive(data);
            Board.SettleCpuMemoryPins();
        }
    }
}
