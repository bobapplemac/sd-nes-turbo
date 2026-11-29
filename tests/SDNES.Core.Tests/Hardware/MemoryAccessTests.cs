using Microsoft.VisualStudio.TestTools.UnitTesting;
using SDNES.Cartridges;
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

        fixture.CpuDriver.Drive(0xC7);
        fixture.SettleCpuAccess(!deselectWram, 0x0011, switchToRead);
        Assert.AreEqual((byte)0x96, fixture.Sram.ReadPhysicalByte(0x0010));
        Assert.AreEqual((byte)0, fixture.Sram.ReadPhysicalByte(0x0011));

        // Re-evaluate with the new bus state to expose an accidental second write.
        fixture.SettleCpuAccess(!deselectWram, 0x0011, switchToRead);
        Assert.AreEqual((byte)0x96, fixture.Sram.ReadPhysicalByte(0x0010));
        Assert.AreEqual((byte)0, fixture.Sram.ReadPhysicalByte(0x0011));
    }

    [TestMethod]
    public void HeldWriteUsesTheMostRecentAddressAndSettledByte()
    {
        var fixture = new SramFixture();
        fixture.OpenWrite(0x0810, 0x3C);
        fixture.CpuDriver.Drive(0xA5);
        fixture.SettleCpuAccess(true, 0x1811);
        Assert.AreEqual((byte)0, fixture.Sram.ReadPhysicalByte(0x0010));
        Assert.AreEqual((byte)0, fixture.Sram.ReadPhysicalByte(0x0011));

        fixture.SettleCpuAccess(false);
        Assert.AreEqual((byte)0, fixture.Sram.ReadPhysicalByte(0x0010));
        Assert.AreEqual((byte)0xA5, fixture.Sram.ReadPhysicalByte(0x0011));
    }

    [TestMethod]
    public void WramReadFollowsMirroredAddressAndReleasesWhenDeselected()
    {
        var fixture = new SramFixture();
        fixture.OpenWrite(0x1810, 0xA5);
        fixture.SettleCpuAccess(false);
        fixture.CpuDriver.Release();

        fixture.SettleCpuAccess(true, 0x0810, read: true);
        fixture.Bus.Resolve();
        Assert.AreEqual((byte)0xA5, fixture.Bus.Value);
        Assert.AreEqual(byte.MaxValue, fixture.Bus.DrivenMask);

        fixture.SettleCpuAccess(true, 0x0011, read: true);
        fixture.Bus.Resolve();
        Assert.AreEqual((byte)0, fixture.Bus.Value);
        Assert.AreEqual(byte.MaxValue, fixture.Bus.DrivenMask);

        fixture.SettleCpuAccess(false);
        fixture.Bus.Resolve();
        Assert.AreEqual((byte)0, fixture.Bus.DrivenMask);
    }

    [TestMethod]
    public void CiramReadReleasesUnderEitherDisable()
    {
        byte[] chr = new byte[8192];
        chr[0] = 0x7E;
        var board = new Motherboard(NromCartridge.Create(
            NromVariant.Nrom128, NametableMirroring.Horizontal, new byte[16384], chr));
        board.SettlePpuMemoryPins(0x2000, new(Read: true));
        Assert.AreEqual(byte.MaxValue, board.PpuAddressData.DrivenMask);
        Assert.AreEqual((byte)0, board.PpuAddressData.Value);

        board.SettlePpuMemoryPins(0x2000, default);
        Assert.AreEqual((byte)0, board.PpuAddressData.DrivenMask);

        board.SettlePpuMemoryPins(0x2000, new(Read: true));
        Assert.AreEqual(byte.MaxValue, board.PpuAddressData.DrivenMask);
        board.SettlePpuMemoryPins(0, new(Read: true));
        Assert.AreEqual(byte.MaxValue, board.PpuAddressData.KnownMask);
        Assert.AreEqual((byte)0x7E, board.PpuAddressData.Value);
    }

    [TestMethod]
    public void UnknownClosingDataConsumesTheWindowWithoutWriting()
    {
        var fixture = new SramFixture();
        fixture.OpenWrite(0x0010, 0x70);
        fixture.CpuDriver.DriveWithKnownMask(0x96, byte.MaxValue, 0xFE);
        var conflictingDriver = fixture.Bus.ConnectDriver();
        conflictingDriver.Drive(0, 0x80);
        fixture.Bus.Resolve();
        fixture.CpuDriver.Drive(0xC7);
        UndefinedSramWriteException fault =
            Assert.ThrowsExactly<UndefinedSramWriteException>(() => fixture.SettleCpuAccess(false));

        Assert.AreEqual(0x0010, fault.PhysicalAddress);
        Assert.AreEqual((byte)0x7E, fault.KnownMask);
        Assert.AreEqual((byte)0x16, fault.Sample.Value);
        Assert.AreEqual(byte.MaxValue, fault.Sample.DrivenMask);
        Assert.AreEqual((byte)0x80, fault.Sample.ConflictMask);
        Assert.AreEqual((byte)0x81, fault.Sample.UndefinedMask);
        Assert.AreEqual((byte)0, fixture.Sram.ReadPhysicalByte(0x0010));

        conflictingDriver.Release();
        fixture.Bus.Resolve();
        fixture.SettleCpuAccess(false);
        Assert.AreEqual((byte)0, fixture.Sram.ReadPhysicalByte(0x0010));
    }

    [TestMethod]
    public void CancelledWindowDoesNotStoreAtForcedPinRelease()
    {
        var fixture = new SramFixture();
        fixture.OpenWrite(0x0010, 0xA5);
        fixture.Sram.CancelWriteWindow();
        fixture.SettleCpuAccess(false);

        Assert.AreEqual((byte)0, fixture.Sram.ReadPhysicalByte(0x0010));
    }

    private sealed class SramFixture
    {
        public Motherboard Board { get; } = new();
        public DataBus8 Bus => Board.CpuData;
        public Ram Sram => Board.Wram;
        public DataBusDriver CpuDriver { get; }

        public SramFixture() => CpuDriver = Bus.ConnectDriver();

        public void SettleCpuAccess(bool selected, ushort address = 0, bool read = false) =>
            Board.SettleCpuMemoryPins(address, read, accessSelected: selected, controllerLoad: false);

        public void OpenWrite(ushort address, byte data)
        {
            CpuDriver.Drive(data);
            SettleCpuAccess(true, address);
        }
    }
}
