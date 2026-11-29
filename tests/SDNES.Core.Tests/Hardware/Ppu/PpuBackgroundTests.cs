using Microsoft.VisualStudio.TestTools.UnitTesting;
using SDNES.Hardware.Ppu;

namespace SDNES.Tests.Hardware.Ppu;

public sealed partial class PpuRegisterAndTimingTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void TerminalYIncrementSamplesRenderingFromBeforeTheMaskTransition(bool wasRendering)
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341 + 1);
        fixture.SetVramAddress(0x2000);
        fixture.WriteRegister(1, wasRendering ? (byte)0x08 : (byte)0);
        fixture.AdvanceDots(341 - fixture.Ppu.Dot + 255);
        int oldFineY = fixture.Ppu.CurrentVramAddress & 0x7000;
        fixture.WriteRegister(1, wasRendering ? (byte)0 : (byte)0x08);
        fixture.AdvanceDots(1);

        Assert.AreEqual((0, 256), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        Assert.AreEqual((oldFineY + (wasRendering ? 0x1000 : 0)) & 0x7000,
            fixture.Ppu.CurrentVramAddress & 0x7000);
    }

    [TestMethod]
    public void FirstSpriteDummyFetchUsesTheAddressBeforeHorizontalScrollReload()
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341 + 1);
        WritePpuByte(fixture, 0x2403, 0xA5);
        WritePpuByte(fixture, 0x2000, 0x5A);
        fixture.SetVramAddress(0x2005);
        fixture.WriteRegister(5, 0);
        fixture.WriteRegister(1, 0x08);
        fixture.AdvanceDots(256 - fixture.Ppu.Dot);
        ushort oldNametableAddress = (ushort)(0x2000 | (fixture.Ppu.CurrentVramAddress & 0x0FFF));
        Assert.AreEqual((ushort)0x2403, oldNametableAddress);

        fixture.AdvanceDots(1);
        Assert.AreEqual(0, fixture.Ppu.CurrentVramAddress & 0x001F);
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.LatchAddress);
        Assert.AreEqual(oldNametableAddress, fixture.Board.PpuMemoryAddress);
        fixture.AdvanceDots(1);
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.Read);
        Assert.AreEqual(oldNametableAddress, fixture.Board.PpuMemoryAddress);
        Assert.AreEqual((byte)0xA5, fixture.Board.PpuAddressData.Value);

        fixture.AdvanceDots(1);
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.LatchAddress);
        Assert.AreEqual((ushort)(0x2000 | (fixture.Ppu.CurrentVramAddress & 0x0FFF)),
            fixture.Board.PpuMemoryAddress);
        fixture.AdvanceDots(1);
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.Read);
        Assert.AreEqual((byte)0x5A, fixture.Board.PpuAddressData.Value);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void FinalDummyNametableFetchCompletesAcrossTheFrameBoundary(bool oddFrame)
    {
        const ushort thirdNametableEntry = 0x2002;
        const byte nametableData = 0xA5;
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341 + 1);
        WritePpuByte(fixture, thirdNametableEntry, nametableData);
        fixture.SetVramAddress(0x2000);
        fixture.WriteRegister(1, 0x08);
        fixture.AdvanceDots(339 - fixture.Ppu.Dot);
        if (oddFrame)
            fixture.AdvanceDots(262 * 341);

        Assert.AreEqual(oddFrame, fixture.Ppu.OddFrame);
        Assert.AreEqual(261, fixture.Ppu.Scanline);
        Assert.AreEqual(339, fixture.Ppu.Dot);
        Assert.AreEqual(thirdNametableEntry, fixture.Board.PpuMemoryAddress);
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.LatchAddress && !fixture.Ppu.MemoryStrobes.Read);
        Assert.AreEqual((byte)0x02, fixture.Board.PpuAddressData.Value);
        ulong addressEdge = fixture.Board.MasterTransition;

        fixture.AdvanceDots(1);
        Assert.AreEqual(oddFrame ? 0 : 261, fixture.Ppu.Scanline);
        Assert.AreEqual(oddFrame ? 0 : 340, fixture.Ppu.Dot);
        Assert.AreEqual(addressEdge + 8, fixture.Board.MasterTransition);
        Assert.IsFalse(fixture.Ppu.MemoryStrobes.LatchAddress || !fixture.Ppu.MemoryStrobes.Read || !fixture.Board.CiramSelected);
        Assert.AreEqual(thirdNametableEntry, fixture.Board.PpuMemoryAddress);
        Assert.AreEqual(nametableData, fixture.Board.PpuAddressData.Value);
        Assert.AreEqual(byte.MaxValue, fixture.Board.PpuAddressData.KnownMask);

        if (!oddFrame)
        {
            fixture.AdvanceDots(1);
            Assert.AreEqual(0, fixture.Ppu.Scanline);
            Assert.AreEqual(0, fixture.Ppu.Dot);
            Assert.IsFalse(fixture.Ppu.MemoryStrobes.LatchAddress);
            Assert.IsFalse(fixture.Ppu.MemoryStrobes.Read);
            Assert.AreEqual((byte)0, fixture.Board.PpuAddressData.DrivenMask);
        }

        Assert.IsNull(fixture.Ppu.PixelAtThisEdge);
        fixture.AdvanceDots(1);
        Assert.AreEqual(0, fixture.Ppu.Scanline);
        Assert.AreEqual(1, fixture.Ppu.Dot);
        Assert.AreEqual(addressEdge + (oddFrame ? 16UL : 24UL), fixture.Board.MasterTransition);
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.LatchAddress && !fixture.Ppu.MemoryStrobes.Read);
        Assert.AreEqual(thirdNametableEntry, fixture.Board.PpuMemoryAddress);
        Assert.AreEqual((byte)0, fixture.Ppu.PixelAtThisEdge!.Value.X);
    }

    [TestMethod]
    public void BackgroundFetchesDriveFourAddressesAndFeedTheVisiblePaletteSelector()
    {
        byte[] chr = new byte[8192];
        chr[0x10] = 0x80; // Tile 1, row 0, low bitplane.
        chr[0x28] = 0x80; // Tile 2, row 0, high bitplane.
        var fixture = new PpuFixture(chrRom: chr);
        fixture.AdvanceDots(261 * 341 + 1);
        WritePpuByte(fixture, 0x2000, 1);
        WritePpuByte(fixture, 0x2001, 2);
        WritePpuByte(fixture, 0x23C0, 1);
        WritePpuByte(fixture, 0x3F00, 0x0D);
        WritePpuByte(fixture, 0x3F05, 0x11);
        WritePpuByte(fixture, 0x3F06, 0x22);
        fixture.WriteRegister(0, 0);
        fixture.WriteRegister(5, 0);
        fixture.WriteRegister(5, 0);
        fixture.WriteRegister(1, 0x0A); // Background and its leftmost eight pixels.

        fixture.AdvanceDots(321 - fixture.Ppu.Dot);
        ushort[] expectedAddresses = [0x2000, 0x23C0, 0x0010, 0x0018];
        byte[] expectedData = [1, 1, 0x80, 0];
        for (int fetch = 0; fetch < expectedAddresses.Length; fetch++)
        {
            Assert.IsTrue(fixture.Ppu.MemoryStrobes.LatchAddress);
            Assert.IsFalse(fixture.Ppu.MemoryStrobes.Read);
            Assert.AreEqual(expectedAddresses[fetch], fixture.Board.PpuMemoryAddress);
            fixture.AdvanceDots(1);
            Assert.IsFalse(fixture.Ppu.MemoryStrobes.LatchAddress);
            Assert.IsTrue(fixture.Ppu.MemoryStrobes.Read);
            Assert.AreEqual(expectedData[fetch], fixture.Board.PpuAddressData.Value);
            fixture.AdvanceDots(1);
        }

        fixture.AdvanceDots(342 - fixture.Ppu.Dot);
        Assert.AreEqual(new DigitalPixel(0, 0, 0x11, 0), fixture.Ppu.PixelAtThisEdge);
        fixture.AdvanceDots(1);
        Assert.AreEqual(new DigitalPixel(1, 0, 0x0D, 0), fixture.Ppu.PixelAtThisEdge);
        fixture.AdvanceDots(7);
        Assert.AreEqual(new DigitalPixel(8, 0, 0x22, 0), fixture.Ppu.PixelAtThisEdge);
    }

    [TestMethod]
    public void BackgroundPatternShiftersClockDifferentSerialInputsBetweenTileReloads()
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341 + 1);
        fixture.WriteRegister(1, 0x08);

        fixture.AdvanceDots(1);
        Assert.AreEqual((ushort)0, fixture.Ppu.BackgroundPatternHigh);
        fixture.AdvanceDots(1);
        Assert.AreEqual((ushort)0, fixture.Ppu.BackgroundPatternLow);
        Assert.AreEqual((ushort)1, fixture.Ppu.BackgroundPatternHigh);
        fixture.AdvanceDots(1);
        Assert.AreEqual((ushort)0, fixture.Ppu.BackgroundPatternLow);
        Assert.AreEqual((ushort)3, fixture.Ppu.BackgroundPatternHigh);

        fixture.AdvanceDots(5);
        Assert.AreEqual(9, fixture.Ppu.Dot);
        Assert.AreEqual((ushort)0, fixture.Ppu.BackgroundPatternHigh);
    }
    [TestMethod]
    [DataRow(7)]
    [DataRow(8)]
    public void SkippedBackgroundReloadExposesSevenHighPlaneSerialPixels(int blankedDot)
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341 + 1);
        WritePpuByte(fixture, 0x3F00, 0x0F);
        WritePpuByte(fixture, 0x3F02, 0x22);
        fixture.SetVramAddress(0);
        fixture.AdvanceDots(341 - fixture.Ppu.Dot);
        Assert.AreEqual((0, 0), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        fixture.WriteRegister(1, 0x0A);
        fixture.AdvanceDots(blankedDot - 2);
        fixture.WriteRegister(1, 0);
        fixture.AdvanceDots(1);
        fixture.WriteRegister(1, 0x0A);

        List<byte> exposedSerialPixels = [];
        for (int dot = blankedDot; dot <= 26; dot++)
        {
            fixture.AdvanceDots(1);
            if (fixture.Ppu.PixelAtThisEdge is { Color: 0x22 } pixel)
                exposedSerialPixels.Add(pixel.X);
        }
        CollectionAssert.AreEqual(
            blankedDot == 8 ? new byte[] { 17, 18, 19, 20, 21, 22, 23 } : Array.Empty<byte>(),
            exposedSerialPixels);
    }
    [TestMethod]
    [DataRow(6, 0x0000)]
    [DataRow(7, 0x007F)]
    [DataRow(8, 0x007F)]
    public void ReloadNeedsAnActivePipelineAtThePrecedingDot(int disableAfterDot, int expectedHighPlaneAtReloadDot)
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341 + 1);
        fixture.AdvanceDots(341 - fixture.Ppu.Dot);
        fixture.WriteRegister(1, 0x08);
        fixture.AdvanceDots(disableAfterDot - 1);

        // Dot 7 blanking leaves dot 8 active, unlike the later two cases.
        fixture.WriteRegister(1, 0);
        fixture.AdvanceDots(1);
        fixture.WriteRegister(1, 0x08);
        fixture.AdvanceDots(9 - fixture.Ppu.Dot);
        Assert.AreEqual(9, fixture.Ppu.Dot);
        Assert.AreEqual((ushort)0, fixture.Ppu.BackgroundPatternLow);
        Assert.AreEqual((ushort)expectedHighPlaneAtReloadDot, fixture.Ppu.BackgroundPatternHigh);

        fixture.AdvanceDots(1);
        Assert.AreEqual((ushort)((expectedHighPlaneAtReloadDot << 1) | 1), fixture.Ppu.BackgroundPatternHigh);
    }

    [TestMethod]
    [DataRow(225)]
    [DataRow(226)]
    public void PpuDataReadUsesOnePhysicalPortAcrossTheRendererOverlap(int closeDot)
    {
        byte[] chr = new byte[8192];
        chr[0x00] = 0xA5; // Ordinary pattern-low byte.
        chr[0xFF] = 0x80; // The different byte at the hybrid address.
        var fixture = new PpuFixture(chrRom: chr);
        fixture.AdvanceDots(261 * 341 + 1);
        WritePpuByte(fixture, 0x23C7, 0xFF);
        WritePpuByte(fixture, 0x23FF, 0x5A); // An overlap that must stop after one capture.
        fixture.WriteRegister(5, 0);
        fixture.WriteRegister(5, 0);
        fixture.WriteRegister(1, 0x0A);
        fixture.AdvanceDots(341 - fixture.Ppu.Dot + closeDot - 2);
        Assert.AreEqual((0, closeDot - 2), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        Assert.AreEqual((byte)0, fixture.ReadRegisterAcrossDots(7, 2));

        fixture.AdvanceDots(228 - fixture.Ppu.Dot);
        Assert.AreEqual(228, fixture.Ppu.Dot);
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.Read);
        Assert.AreEqual((ushort)(closeDot == 225 ? 0x23C7 : 0x23FF), fixture.Board.PpuMemoryAddress);
        Assert.AreEqual((byte)(closeDot == 225 ? 0xFF : 0x5A), fixture.Board.PpuAddressData.Value);

        fixture.AdvanceDots(1);
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.LatchAddress);
        Assert.AreEqual(closeDot == 225, fixture.Ppu.MemoryStrobes.Read);
        Assert.AreEqual((ushort)(closeDot == 225 ? 0x00FF : 0x0000), fixture.Board.PpuMemoryAddress);
        fixture.Board.SettlePpuMemoryPins();
        Assert.AreEqual((ushort)(closeDot == 225 ? 0x00FF : 0x0000), fixture.Board.PpuMemoryAddress);
        fixture.AdvanceDots(1);
        Assert.IsFalse(fixture.Ppu.MemoryStrobes.LatchAddress);
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.Read);
        Assert.AreEqual((byte)(closeDot == 225 ? 0x80 : 0xA5), fixture.Board.PpuAddressData.Value);
        fixture.AdvanceDots(1);
        Assert.AreEqual((byte)(closeDot == 225 ? 0x80 : 0xA5), fixture.Ppu.VramReadBuffer);
    }
    [TestMethod]
    public void RenderingPpuDataWriteUsesTheLowAddressInsteadOfTheCpuByte()
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341 + 1);
        fixture.SetVramAddress(0x21A5);
        fixture.AdvanceDots(8 - fixture.Ppu.Dot);
        fixture.WriteRegister(1, 0x08);
        fixture.AdvanceDots(1);
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.LatchAddress);
        Assert.AreEqual((ushort)0x21A5, fixture.Board.PpuMemoryAddress);

        fixture.WriteRegister(7, 0xC7);
        fixture.AdvanceDots(1);
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.Write);
        Assert.AreEqual((byte)0xA5, fixture.Board.PpuAddressData.Value);
        fixture.AdvanceDots(1);

        Assert.AreEqual((byte)0xA5, fixture.Board.Ciram.ReadPhysicalByte(0x01A5));
    }

    [TestMethod]
    [DataRow(253, 0x2206)]
    [DataRow(254, 0x240F)]
    public void DelayedAddressCopyMergesWithTheCoincidentRenderingScrollClock(
        int cpuWriteDot, int expectedAddress)
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341 + 1);
        fixture.SetVramAddress(0x21A5);
        fixture.AdvanceDots(252 - fixture.Ppu.Dot);
        fixture.WriteRegister(1, 0x08);
        fixture.AdvanceDots(cpuWriteDot - 252);
        fixture.WriteRegister(6, 0x26);
        fixture.WriteRegister(6, 0x0F);
        fixture.AdvanceDots(3);

        Assert.AreEqual((ushort)expectedAddress, fixture.Ppu.CurrentVramAddress);
        Assert.AreEqual((ushort)expectedAddress, fixture.Ppu.TemporaryVramAddress);
    }

    [TestMethod]
    public void DisabledRenderingUsesSelectedPaletteAndCarriesGrayscaleAndEmphasis()
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341 + 1);
        WritePpuByte(fixture, 0x3F05, 0x2D);
        fixture.SetVramAddress(0x3F05);
        fixture.WriteRegister(1, 0xA1);
        fixture.AdvanceDots(342 - fixture.Ppu.Dot);

        Assert.AreEqual(new DigitalPixel(0, 0, 0x20, 5), fixture.Ppu.PixelAtThisEdge);
    }

    private static void WritePpuByte(PpuFixture fixture, ushort address, byte value)
    {
        fixture.SetVramAddress(address);
        fixture.WriteRegister(7, value);
        fixture.AdvanceDots(3);
    }
}
