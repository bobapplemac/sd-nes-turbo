using Microsoft.VisualStudio.TestTools.UnitTesting;
using SDNES.Cartridges;
using SDNES.Hardware;
using SDNES.Hardware.Ppu;

namespace SDNES.Tests.Hardware.Ppu;

[TestClass]
public sealed partial class PpuRegisterAndTimingTests
{
    [TestMethod]
    [DataRow(0)]
    [DataRow(2)]
    [DataRow(4)]
    [DataRow(6)]
    public void FirstRegularDotUsesTheSelectedMasterPhase(int startupOffset)
    {
        var fixture = new PpuFixture(startupOffset);
        while (fixture.Board.MasterTransition < (ulong)(startupOffset + 7))
            fixture.StepPpuEdge();
        Assert.AreEqual(0, fixture.Ppu.Dot);

        fixture.StepPpuEdge();
        Assert.AreEqual(1, fixture.Ppu.Dot);
        Assert.IsTrue(fixture.Ppu.DotBoundary);
        fixture.Ppu.AdvanceDot();
        Assert.AreEqual(1, fixture.Ppu.Dot);
    }

    [TestMethod]
    public void BlankAndRenderingFrameLengthsFollowTheNtscOddFrameRule()
    {
        var blank = new PpuFixture();
        blank.AdvanceDots(89341);
        Assert.AreEqual(261, blank.Ppu.Scanline);
        Assert.AreEqual(340, blank.Ppu.Dot);
        blank.AdvanceDots(1);
        Assert.IsTrue(blank.Ppu.OddFrame);
        blank.AdvanceDots(89342);
        Assert.AreEqual(0, blank.Ppu.Scanline);
        Assert.AreEqual(0, blank.Ppu.Dot);
        Assert.IsFalse(blank.Ppu.OddFrame);

        var rendered = new PpuFixture();
        rendered.AdvanceDots(261 * 341 + 1);
        rendered.WriteRegister(1, 0x18);
        rendered.AdvanceDots(340);
        Assert.IsTrue(rendered.Ppu.OddFrame);
        rendered.AdvanceDots(89340);
        Assert.AreEqual(339, rendered.Ppu.Dot);
        rendered.AdvanceDots(1);
        Assert.AreEqual(0, rendered.Ppu.Scanline);
        Assert.AreEqual(0, rendered.Ppu.Dot);
        Assert.IsFalse(rendered.Ppu.OddFrame);
    }

    [TestMethod]
    public void WarmupGatesOnlyTheFourProtectedRegisterWrites()
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341);
        fixture.WriteRegister(0, 0x81);
        fixture.WriteRegister(1, 0x18);
        fixture.WriteRegister(5, 0x97);
        fixture.WriteRegister(6, 0x20);
        fixture.WriteRegister(3, 0x10);
        fixture.WriteRegister(4, 0xA5);

        Assert.IsFalse(fixture.Ppu.RegisterWarmupComplete);
        Assert.AreEqual((byte)0, fixture.Ppu.Control);
        Assert.AreEqual((byte)0, fixture.Ppu.Mask);
        Assert.AreEqual((ushort)0, fixture.Ppu.TemporaryVramAddress);
        Assert.IsFalse(fixture.Ppu.SecondScrollWrite);
        Assert.AreEqual((byte)0xA5, fixture.Ppu.ReadPhysicalOam(0x10));

        fixture.AdvanceDots(1);
        fixture.WriteRegister(0, 0x81);
        fixture.WriteRegister(1, 0x18);
        fixture.WriteRegister(5, 0x97);
        Assert.IsTrue(fixture.Ppu.RegisterWarmupComplete);
        Assert.AreEqual((byte)0x81, fixture.Ppu.Control);
        Assert.AreEqual((byte)0x18, fixture.Ppu.Mask);
        Assert.AreEqual((ushort)0x0412, fixture.Ppu.TemporaryVramAddress);
        Assert.AreEqual((byte)7, fixture.Ppu.FineX);
        Assert.IsTrue(fixture.Ppu.SecondScrollWrite);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(2)]
    [DataRow(4)]
    [DataRow(6)]
    public void StatusReadCanSuppressVblankBeforeTheSetBoundary(int startupOffset)
    {
        var before = new PpuFixture(startupOffset);
        before.AdvanceDots(241 * 341);
        Assert.AreEqual((byte)0, (byte)(before.ReadRegister(2) & 0x80));
        before.AdvanceDots(1);
        Assert.IsFalse(before.Ppu.Vblank);
        Assert.IsTrue(before.Board.NmiN);

        var after = new PpuFixture(startupOffset);
        after.AdvanceDots(241 * 341 + 1);
        Assert.AreEqual((byte)0x80, (byte)(after.ReadRegister(2) & 0x80));
        Assert.IsFalse(after.Ppu.Vblank);
    }

    [TestMethod]
    public void StatusSampleOnTheVblankBoundaryPrecedesTheFlagSet()
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(241 * 341);
        for (int transition = 0; transition < 7; transition++)
            fixture.StepPpuEdge();
        fixture.Board.AdvanceMasterTime(1);
        fixture.Ppu.AdvanceClock(1, fixture.Board.CpuData, fixture.Board.PpuAddressData);

        Assert.AreEqual((byte)0, (byte)(fixture.ReadRegister(2) & 0x80));
        fixture.Ppu.AdvanceDot();

        Assert.AreEqual(1, fixture.Ppu.Dot);
        Assert.IsFalse(fixture.Ppu.Vblank);
        Assert.IsTrue(fixture.Board.NmiN);
    }

    [TestMethod]
    public void ControlWriteChangesTheSharedNmiLineBetweenRasterDots()
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(89342 + 241 * 341 + 1);
        fixture.StepPpuEdge();
        Assert.IsTrue(fixture.Ppu.Vblank);
        Assert.IsTrue(fixture.Board.NmiN);
        ulong beforeWrite = fixture.Board.MasterTransition;

        fixture.WriteRegister(0, 0x81);
        Assert.IsFalse(fixture.Board.NmiN);
        Assert.AreEqual(beforeWrite, fixture.Board.MasterTransition);
        Assert.AreEqual((ushort)0x0400, fixture.Ppu.TemporaryVramAddress);

        fixture.WriteRegister(0, 0);
        Assert.IsTrue(fixture.Board.NmiN);
    }

    [TestMethod]
    public void VramAddressCopiesAfterThreeDotsAndReadsRefillThroughThePpuBus()
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341 + 1);
        fixture.WriteRegister(6, 0x20);
        fixture.WriteRegister(6, 0);
        fixture.AdvanceDots(2);
        Assert.AreEqual((ushort)0, fixture.Ppu.CurrentVramAddress);
        fixture.AdvanceDots(1);
        Assert.AreEqual((ushort)0x2000, fixture.Ppu.CurrentVramAddress);

        fixture.WriteRegister(7, 0xA5);
        fixture.AdvanceDots(1);
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.LatchAddress);
        Assert.AreEqual((ushort)0x2000, fixture.Board.PpuMemoryAddress);
        fixture.AdvanceDots(1);
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.Write);
        fixture.AdvanceDots(1);
        Assert.AreEqual((byte)0xA5, fixture.Board.Ciram.ReadPhysicalByte(0));

        fixture.SetVramAddress(0x2000);
        Assert.AreEqual((byte)0, fixture.ReadRegister(7));
        fixture.AdvanceDots(3);
        Assert.AreEqual((byte)0xA5, fixture.Ppu.VramReadBuffer);
        Assert.AreEqual((byte)0, fixture.ReadRegister(7));
        Assert.AreEqual((ushort)0x2001, fixture.Ppu.CurrentVramAddress);
        fixture.AdvanceDots(3);
        Assert.AreEqual((byte)0xA5, fixture.ReadRegister(7));
    }

    [TestMethod]
    public void PaletteReadUsesMirroredColorAndPreservesLatchHighBits()
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341 + 1);
        fixture.SetVramAddress(0x3F10);
        fixture.WriteRegister(7, 0x7F);
        Assert.AreEqual((byte)0x3F, fixture.Ppu.ReadPhysicalPalette(0));
        fixture.AdvanceDots(1);
        fixture.SetVramAddress(0x3F00);
        fixture.WriteRegister(3, 0x80);
        Assert.AreEqual((byte)0xBF, fixture.ReadRegister(7));
        fixture.AdvanceDots(1);
        Assert.AreEqual((ushort)0x2F00, fixture.Board.PpuMemoryAddress);
    }

    [TestMethod]
    public void WarmResetPreservesVramAddressPrimaryOamAndPalette()
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341 + 1);
        fixture.SetVramAddress(0x3F00);
        fixture.WriteRegister(7, 0x2A);
        fixture.AdvanceDots(1);
        fixture.WriteRegister(3, 0x11);
        fixture.WriteRegister(4, 0xA5);
        fixture.SetVramAddress(0x2123);
        fixture.WriteRegister(0, 0x80);

        fixture.Board.Reset.RequestWarmReset();
        fixture.Board.AdvanceSharedResetAtCpuBoundary();
        fixture.Ppu.ApplyResetLineChange();

        Assert.AreEqual((ushort)0x2123, fixture.Ppu.CurrentVramAddress);
        Assert.AreEqual((byte)0x2A, fixture.Ppu.ReadPhysicalPalette(0));
        Assert.AreEqual((byte)0xA5, fixture.Ppu.ReadPhysicalOam(0x11));
        Assert.AreEqual((byte)0, fixture.Ppu.Control);
        Assert.IsFalse(fixture.Ppu.RegisterWarmupComplete);
    }

    [TestMethod]
    public void WriteOnlyPortReturnsRetainedBitsUntilTheDigitalDecayBoundary()
    {
        var fixture = new PpuFixture();
        fixture.WriteRegister(3, 0xA5);
        Assert.AreEqual((byte)0xA5, fixture.ReadRegister(0, sampleTransition: 2_858_943));
        Assert.AreEqual((byte)0, fixture.ReadRegister(0, sampleTransition: 2_858_944));
    }

    [TestMethod]
    public void ControlWriteLatchesTheFirstFullyDrivenByteOncePerSelect()
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(89_342);
        fixture.CheckControlWriteWindow();
    }

    [TestMethod]
    public void ResetCancelsASelectedControlWriteBeforeItsDataIsDriven()
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(89_342);
        fixture.CheckResetCancelsControlWrite();
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ControlWriteSuppliesHorizontalNametableToTheDot257CopyOnlyWhenAlreadyLatched(bool writeBeforeCopy)
    {
        var fixture = new PpuFixture(mirroring: NametableMirroring.Vertical);
        fixture.AdvanceDots(261 * 341 + 1);
        fixture.WriteRegister(1, 0x08);
        fixture.AdvanceDots(255);
        Assert.AreEqual(256, fixture.Ppu.Dot);

        if (writeBeforeCopy)
            fixture.WriteRegister(0, 0x01);

        fixture.AdvanceDots(1);
        Assert.AreEqual(257, fixture.Ppu.Dot);
        Assert.AreEqual(writeBeforeCopy ? 0x0400 : 0, fixture.Ppu.CurrentVramAddress & 0x0400);
        if (!writeBeforeCopy)
            fixture.WriteRegister(0, 0x01);

        Assert.AreEqual(0x0400, fixture.Ppu.TemporaryVramAddress & 0x0400);
        Assert.AreEqual(writeBeforeCopy ? 0x0400 : 0, fixture.Ppu.CurrentVramAddress & 0x0400);

        fixture.AdvanceDots(64);
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.LatchAddress);
        Assert.AreEqual(writeBeforeCopy ? 0x0400 : 0, fixture.Board.PpuMemoryAddress & 0x0400);
        Assert.AreEqual(writeBeforeCopy, (fixture.Board.CiramAddress & 0x0400) != 0);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ControlWriteSelectsPatternBankOnlyWhenAlreadyLatchedAtAddressPhase(bool writeBeforeAddress)
    {
        byte[] chr = new byte[8192];
        chr[0x0000] = 0x5A;
        chr[0x1000] = 0xA5;
        var fixture = new PpuFixture(chrRom: chr);
        fixture.AdvanceDots(261 * 341 + 1);
        fixture.WriteRegister(1, 0x08);
        fixture.AdvanceDots(323);
        Assert.AreEqual(324, fixture.Ppu.Dot);

        if (writeBeforeAddress)
            fixture.WriteRegister(0, 0x10);

        fixture.AdvanceDots(1);
        Assert.AreEqual(325, fixture.Ppu.Dot);
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.LatchAddress);
        ushort expectedAddress = writeBeforeAddress ? (ushort)0x1000 : (ushort)0x0000;
        Assert.AreEqual(expectedAddress, fixture.Board.PpuMemoryAddress);
        if (!writeBeforeAddress)
            fixture.WriteRegister(0, 0x10);

        fixture.AdvanceDots(1);
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.Read);
        Assert.AreEqual(expectedAddress, fixture.Board.PpuMemoryAddress);
        Assert.AreEqual(writeBeforeAddress ? (byte)0xA5 : (byte)0x5A, fixture.Board.PpuAddressData.Value);
    }

    [TestMethod]
    [DataRow(256, 257, 0x01, 0x0400)]
    [DataRow(257, 257, 0x01, 0)]
    [DataRow(324, 325, 0x10, 0x1000)]
    [DataRow(325, 325, 0x10, 0)]
    public void BoardResolvesControlWriteDataAroundARasterBoundary(
        int expectedWriteDataDot, int rasterBoundaryDot, int controlByte, int expectedAddressBits)
    {
        byte[] prg = new byte[16384];
        byte[] program = [0xA9, (byte)controlByte, 0x8D, 0x00, 0x20, 0x4C, 0x05, 0x80];
        program.CopyTo(prg, 0);
        prg[0x3FFD] = 0x80;
        var fixture = new PpuFixture(prgRom: prg);
        fixture.AdvanceDots(261 * 341 + 1);
        fixture.WriteRegister(1, 0x08);
        fixture.AdvanceDots(341 + expectedWriteDataDot - 38); // Start the CPU on visible scanline 0.
        fixture.Board.Cpu.ApplyResetLineChange();
        bool sawRasterBoundary = false;
        bool sawSelectedWriteData = false;
        bool sawWriteClose = false;
        for (int transition = 0; transition < 340; transition++)
        {
            fixture.Board.AdvanceClockBy();
            if (!sawSelectedWriteData && fixture.Board.Cpu.ExternalAddress == 0x2000 && !fixture.Board.Cpu.ExternalRead
                && fixture.Board.PpuRegistersSelected && fixture.Board.CpuData.DrivenMask == byte.MaxValue)
            {
                Assert.AreEqual(expectedWriteDataDot, fixture.Ppu.Dot);
                Assert.AreEqual(12, fixture.Board.Cpu.CpuCyclePhase);
                Assert.AreEqual((byte)controlByte, fixture.Ppu.Control);
                sawSelectedWriteData = true;
            }
            if (!sawRasterBoundary && fixture.Ppu.Dot == rasterBoundaryDot)
            {
                if (rasterBoundaryDot == 257)
                    Assert.AreEqual(expectedAddressBits, fixture.Ppu.CurrentVramAddress & 0x0400);
                else
                    Assert.AreEqual(expectedAddressBits, fixture.Board.PpuMemoryAddress & 0x1000);
                sawRasterBoundary = true;
            }
            if (sawSelectedWriteData && !fixture.Board.PpuRegistersSelected)
            {
                Assert.AreEqual(0, fixture.Board.Cpu.CpuCyclePhase);
                Assert.IsTrue(sawRasterBoundary);
                sawWriteClose = true;
                break;
            }
        }
        Assert.IsTrue(sawRasterBoundary && sawSelectedWriteData && sawWriteClose);
    }

    private sealed class PpuFixture
    {
        private readonly DataBusDriver cpuDataDriver;
        private readonly DataBusDriver ppuReadDriver;
        public Motherboard Board { get; }
        public Rp2C02G Ppu => Board.Ppu;

        public PpuFixture(int startupOffset = 0, byte[]? chrRom = null, NametableMirroring mirroring = NametableMirroring.Horizontal, byte[]? prgRom = null)
        {
            var cartridge = NromCartridge.Create(
                NromVariant.Nrom128, mirroring, prgRom ?? new byte[16384], chrRom ?? new byte[8192]);
            Board = new Motherboard(cartridge, ppuStartupOffset: startupOffset);
            cpuDataDriver = Board.CpuData.ConnectDriver();
            ppuReadDriver = Board.CpuData.ConnectDriver();
            Board.AdvanceSharedResetAtCpuBoundary();
            Ppu.ApplyResetLineChange();
            for (int transition = 0; transition < startupOffset; transition++)
                StepPpuEdge();
        }

        public void AdvanceDots(int count)
        {
            for (int edge = 0; edge < count * 8; edge++)
                StepPpuEdge();
        }

        public void StepPpuEdge()
        {
            Board.AdvanceMasterTime(1);
            Ppu.AdvanceClock(1, Board.CpuData, Board.PpuAddressData);
            if (Ppu.AdvanceDot() is byte liveStatus)
            {
                ppuReadDriver.Drive(liveStatus);
                Board.CpuData.Resolve();
            }
            Board.PublishPpuMemoryPhase();
        }

        public void CheckControlWriteWindow()
        {
            cpuDataDriver.Drive(0x83);
            Board.CpuData.Resolve();
            Board.CpuData.RetainCompletedTransfer();
            cpuDataDriver.Release();
            Board.CpuData.Resolve();

            SelectRegister(0, read: false);
            Ppu.LatchSelectedControlWrite(Board.CpuData);
            Assert.AreEqual((byte)0, Ppu.Control);

            cpuDataDriver.Drive(0x80, 0x80);
            Board.CpuData.Resolve();
            Ppu.LatchSelectedControlWrite(Board.CpuData);
            Assert.AreEqual((byte)0, Ppu.Control);

            cpuDataDriver.Drive(0x81);
            Board.CpuData.Resolve();
            Ppu.LatchSelectedControlWrite(Board.CpuData);
            Assert.AreEqual((byte)0x81, Ppu.Control);
            Assert.AreEqual((ushort)0x0400, Ppu.TemporaryVramAddress);

            cpuDataDriver.Drive(0x02);
            Board.CpuData.Resolve();
            Ppu.LatchSelectedControlWrite(Board.CpuData);
            DeselectRegister();
            Assert.AreEqual((byte)0x81, Ppu.Control);

            WriteRegister(0, 0x02);
            Assert.AreEqual((byte)0x02, Ppu.Control);
            Assert.AreEqual((ushort)0x0800, Ppu.TemporaryVramAddress);
        }

        public void CheckResetCancelsControlWrite()
        {
            SelectRegister(0, read: false);
            Board.Reset.RequestWarmReset();
            Board.AdvanceSharedResetAtCpuBoundary();
            Ppu.ApplyResetLineChange();

            cpuDataDriver.Drive(0x80);
            Board.CpuData.Resolve();
            Ppu.LatchSelectedControlWrite(Board.CpuData);
            Assert.AreEqual((byte)0, Ppu.Control);

            DeselectRegister();
            cpuDataDriver.Release();
            Board.CpuData.Resolve();
            Board.AdvanceSharedResetAtCpuBoundary();
            Ppu.ApplyResetLineChange();
            Assert.AreEqual((byte)0, Ppu.Control);
        }

        public void SetVramAddress(ushort address)
        {
            WriteRegister(6, (byte)(address >> 8));
            WriteRegister(6, unchecked((byte)address));
            AdvanceDots(3);
        }

        public void WriteRegister(byte register, byte data)
        {
            SelectRegister(register, read: false);
            cpuDataDriver.Drive(data);
            Board.CpuData.Resolve();
            Ppu.LatchSelectedControlWrite(Board.CpuData);
            DeselectRegister();
            cpuDataDriver.Release();
            Board.CpuData.Resolve();
        }

        public byte ReadRegisterAcrossDots(byte register, int dots, byte newlySetBits = 0)
        {
            SelectRegister(register, read: true);
            Board.CpuData.Resolve();
            byte openingSample = Board.CpuData.Value;
            AdvanceDots(dots);
            Board.CpuData.Resolve();
            Assert.AreEqual((byte)(openingSample | newlySetBits), Board.CpuData.Value);
            DeselectRegister();
            Board.CpuData.Resolve();
            return openingSample;
        }

        public byte ReadRegister(byte register, ulong? sampleTransition = null)
        {
            SelectRegister(register, read: true, sampleTransition);
            Board.CpuData.Resolve();
            byte data = Board.CpuData.Value;
            DeselectRegister(sampleTransition);
            Board.CpuData.Resolve();
            return data;
        }

        private void SelectRegister(byte register, bool read, ulong? sampleTransition = null)
        {
            if (Ppu.SettleCpuPort(selected: true, (ushort)(0x2000 | register), read,
                sampleTransition ?? Board.MasterTransition, Board.CpuData).ReadData is byte data)
                ppuReadDriver.Drive(data);
            else
                ppuReadDriver.Release();
        }

        private void DeselectRegister(ulong? sampleTransition = null)
        {
            Ppu.SettleCpuPort(selected: false, address: 0, read: false,
                sampleTransition ?? Board.MasterTransition, Board.CpuData);
            ppuReadDriver.Release();
        }
    }
}
