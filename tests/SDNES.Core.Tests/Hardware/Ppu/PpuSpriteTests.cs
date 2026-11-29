using Microsoft.VisualStudio.TestTools.UnitTesting;
using SDNES.Hardware.Ppu;

namespace SDNES.Tests.Hardware.Ppu;

public sealed partial class PpuRegisterAndTimingTests
{
    [TestMethod]
    [DataRow(0)]
    [DataRow(2)]
    [DataRow(4)]
    [DataRow(6)]
    public void OamDataWriteClocksTheSpriteIndexOnlyDuringRendering(int startupOffset)
    {
        var fixture = new PpuFixture(startupOffset);
        fixture.AdvanceDots(261 * 341 + 320);
        Assert.AreEqual((261, 320), (fixture.Ppu.Scanline, fixture.Ppu.Dot));

        // Forced blanking still stores to an unaligned address and advances one byte.
        fixture.WriteRegister(3, 0x25);
        fixture.WriteRegister(4, 0xA5);
        Assert.AreEqual((byte)0x26, fixture.Ppu.OamAddress);
        Assert.AreEqual((byte)0xA5, fixture.Ppu.ReadPhysicalOam(0x25));

        fixture.WriteRegister(1, 0x08);
        fixture.AdvanceDots(1);
        Assert.AreEqual((261, 321), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        AssertRenderingWrite(0x24, 0x28);
        AssertRenderingWrite(0x25, 0x28);
        AssertRenderingWrite(0x26, 0x28);
        AssertRenderingWrite(0x27, 0x28);

        fixture.WriteRegister(1, 0x10);
        fixture.AdvanceDots(22);
        Assert.AreEqual((0, 2), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        AssertRenderingWrite(0xFF, 0x00);

        fixture.AdvanceDots(240 * 341 - 3);
        Assert.AreEqual((239, 340), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        AssertRenderingWrite(0xFD, 0x00);

        fixture.AdvanceDots(1);
        Assert.AreEqual((240, 0), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        Assert.IsTrue(fixture.Ppu.RenderingEnabled);
        fixture.WriteRegister(3, 0xFF);
        fixture.WriteRegister(4, 0x5A);
        Assert.AreEqual((byte)0, fixture.Ppu.OamAddress);
        fixture.WriteRegister(3, 0xFF);
        Assert.AreEqual((byte)0x5A, fixture.ReadRegister(4));
        Assert.AreEqual((byte)0xFF, fixture.Ppu.OamAddress);

        void AssertRenderingWrite(byte initialAddress, byte nextSpriteAddress)
        {
            fixture.WriteRegister(3, initialAddress);
            byte[] oamBeforeWrite = Enumerable.Range(0, 256).Select(fixture.Ppu.ReadPhysicalOam).ToArray();
            fixture.WriteRegister(4, 0xFF);
            Assert.AreEqual(nextSpriteAddress, fixture.Ppu.OamAddress);
            CollectionAssert.AreEqual(oamBeforeWrite,
                Enumerable.Range(0, 256).Select(fixture.Ppu.ReadPhysicalOam).ToArray());
        }
    }

    [TestMethod]
    public void OamAddressWriteDuringSpriteIdleSeedsTheNextEvaluation()
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341 + 1);
        fixture.WriteRegister(3, 0x29);
        fixture.WriteRegister(4, 0xA5);
        fixture.WriteRegister(3, 0);
        fixture.WriteRegister(1, 0x08);
        fixture.AdvanceDots(341 - fixture.Ppu.Dot + 310);

        Assert.AreEqual((0, 310), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        fixture.WriteRegister(3, 0x29);
        fixture.AdvanceDots(1);
        Assert.AreEqual((byte)0, fixture.Ppu.OamAddress);

        fixture.AdvanceDots(14);
        Assert.AreEqual((0, 325), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        byte[] primaryOamBeforeWrite = Enumerable.Range(0, 256).Select(fixture.Ppu.ReadPhysicalOam).ToArray();
        fixture.WriteRegister(3, 0x29);
        fixture.AdvanceDots(341 - 325 + 65);

        Assert.AreEqual((1, 65), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        Assert.AreEqual((byte)0x29, fixture.Ppu.OamAddress);
        Assert.AreEqual((byte)0xA5, fixture.ReadRegister(4));
        CollectionAssert.AreEqual(primaryOamBeforeWrite,
            Enumerable.Range(0, 256).Select(fixture.Ppu.ReadPhysicalOam).ToArray());
    }

    [TestMethod]
    public void OamAddressWriteTraceDistinguishesTheThreePossibleEarlyAddressSources()
    {
        byte[] prg = new byte[16384];
        byte[] program = [0xA9, 0x10, 0x8D, 0x03, 0x20, 0x4C, 0x05, 0x80];
        program.CopyTo(prg, 0);
        prg[0x3FFD] = 0x80;
        var fixture = new PpuFixture(prgRom: prg);
        fixture.AdvanceDots(261 * 341 + 1);
        fixture.WriteRegister(3, 0x40);
        fixture.WriteRegister(2, 0x30);
        fixture.Board.Cpu.ApplyResetLineChange();

        bool sampledOpen = false;
        bool sampledWriteDrive = false;
        for (int edge = 0; edge < 512; edge++)
        {
            fixture.Board.AdvanceClockBy();
            if (fixture.Board.Cpu.ExternalAddress == 0x2003 && !fixture.Board.Cpu.ExternalRead
                && fixture.Board.PpuRegistersSelected)
            {
                if (!sampledOpen)
                {
                    Assert.AreEqual((byte)0x40, fixture.Ppu.OamAddress);
                    Assert.AreEqual((byte)0x30, fixture.Ppu.CpuIoLatchValue);
                    Assert.AreEqual((byte)0x20, fixture.Board.CpuData.Value);
                    Assert.AreEqual((byte)0, fixture.Board.CpuData.DrivenMask);
                    sampledOpen = true;
                }
                if (fixture.Board.CpuData.DrivenMask == 0xFF)
                {
                    Assert.AreEqual((byte)0x10, fixture.Board.CpuData.Value);
                    Assert.AreEqual((byte)0x40, fixture.Ppu.OamAddress);
                    sampledWriteDrive = true;
                }
            }
            else if (sampledWriteDrive)
            {
                Assert.AreEqual((byte)0x10, fixture.Ppu.OamAddress);
                return;
            }
        }
        Assert.Fail("The board did not complete the selected OAMADDR write.");
    }

    [TestMethod]
    public void ResumedSpriteAttributeLoadUsesThePreviouslyLatchedPrimaryOamByte()
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341 + 1);
        fixture.WriteRegister(3, 0);
        foreach (byte value in new byte[] { 0, 0x05, 0, 0x20 })
            fixture.WriteRegister(4, value);
        fixture.WriteRegister(3, 0x0A);
        fixture.WriteRegister(4, 0x80);
        fixture.WriteRegister(3, 0);
        fixture.WriteRegister(1, 0x08);
        fixture.AdvanceDots(341 - fixture.Ppu.Dot + 257);

        Assert.AreEqual((0, 257), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        fixture.WriteRegister(1, 0);
        fixture.WriteRegister(3, 0x0A); // Primary address in row 1, shared with the held secondary entry.
        fixture.AdvanceDots(1);
        Assert.AreEqual((byte)0x80, fixture.ReadRegister(4));

        fixture.WriteRegister(1, 0x08);
        fixture.AdvanceDots(1);
        Assert.AreEqual((byte)0x05, fixture.ReadRegister(4));
        fixture.AdvanceDots(2);
        Assert.AreEqual((0, 261), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.LatchAddress);
        Assert.AreEqual(7, fixture.Board.PpuMemoryAddress & 7);
    }

    [TestMethod]
    [DataRow(164, 1)]
    [DataRow(165, 5)]
    [DataRow(288, 0)]
    public void CpuRenderDisableAffectsWhereTheNextOamDmaStarts(
        int cpuStartDot, int expectedPrimaryAdvance)
    {
        byte[] prg = new byte[16384];
        byte[] program =
        [
            0xA9, 0, 0x8D, 0x01, 0x20,       // LDA #0 / STA $2001
            0xA9, 0x82, 0x8D, 0x14, 0x40,    // LDA #$82 / STA $4014
            0x4C, 0x0A, 0x80
        ];
        program.CopyTo(prg, 0);
        prg[0x0200] = 0xA5;
        prg[0x3FFD] = 0x80;
        var fixture = new PpuFixture(prgRom: prg);
        fixture.AdvanceDots(261 * 341 + 1);
        for (int sprite = 0; sprite < 64; sprite++)
        {
            fixture.WriteRegister(3, (byte)(sprite * 4));
            fixture.WriteRegister(4, 0xFF);
        }
        fixture.WriteRegister(3, 0);
        fixture.WriteRegister(1, 0x08);
        fixture.AdvanceDots(341 - fixture.Ppu.Dot + cpuStartDot);
        fixture.Board.Cpu.ApplyResetLineChange();

        byte addressBeforeDisable = fixture.Ppu.OamAddress;
        for (int edge = 0; edge < 1200 && fixture.Ppu.RenderingEnabled; edge++)
        {
            addressBeforeDisable = fixture.Ppu.OamAddress;
            fixture.Board.AdvanceClockBy();
        }
        Assert.IsFalse(fixture.Ppu.RenderingEnabled);
        Assert.AreEqual(expectedPrimaryAdvance != 0, fixture.Ppu.Dot is >= 65 and <= 256);
        Console.WriteLine($"Disable at {fixture.Ppu.Scanline}:{fixture.Ppu.Dot} with OAMADDR 0x{addressBeforeDisable:X2} -> 0x{fixture.Ppu.OamAddress:X2}.");
        byte firstDmaDestination = unchecked((byte)(addressBeforeDisable + expectedPrimaryAdvance));
        Assert.AreEqual(firstDmaDestination, fixture.Ppu.OamAddress);

        byte firstDmaByte = (firstDmaDestination & 3) == 2 ? (byte)0xA1 : (byte)0xA5;
        Assert.AreNotEqual(firstDmaByte, fixture.Ppu.ReadPhysicalOam(firstDmaDestination));
        for (int edge = 0; edge < 1200 && fixture.Ppu.ReadPhysicalOam(firstDmaDestination) != firstDmaByte; edge++)
            fixture.Board.AdvanceClockBy();

        Assert.AreEqual(firstDmaByte, fixture.Ppu.ReadPhysicalOam(firstDmaDestination));
        Assert.AreEqual(unchecked((byte)(firstDmaDestination + 1)), fixture.Ppu.OamAddress);
    }

    [TestMethod]
    [DataRow(66, (byte)2, (byte)0xFF, (byte)0xE3, (byte)0x7A)]
    [DataRow(67, (byte)3, (byte)0x35, (byte)0x35, (byte)0x7A)]
    public void BlankingAPartialSpriteCopyFinishesAnInFlightEvenDot(
        int blankAfterDot, byte primaryOnBlank, byte storedTileOnBlank, byte resumedTile, byte resumedAttributes)
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341 + 1);
        fixture.WriteRegister(3, 0);
        foreach (byte value in new byte[] { 0x00, 0x35, 0xE3, 0x7A, 0xFF })
            fixture.WriteRegister(4, value);
        fixture.WriteRegister(3, 0);
        fixture.WriteRegister(1, 0x08);
        fixture.AdvanceDots(341 - fixture.Ppu.Dot + blankAfterDot);

        Assert.AreEqual((0, blankAfterDot), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        Assert.AreEqual((byte)1, fixture.Ppu.OamAddress);
        fixture.WriteRegister(1, 0);
        fixture.AdvanceDots(72 - fixture.Ppu.Dot);
        Assert.AreEqual(primaryOnBlank, fixture.Ppu.OamAddress);
        Assert.AreEqual((byte)0, fixture.Ppu.ReadPhysicalSecondaryOam(0));
        Assert.AreEqual(storedTileOnBlank, fixture.Ppu.ReadPhysicalSecondaryOam(1));

        fixture.WriteRegister(1, 0x08);
        fixture.AdvanceDots(blankAfterDot == 66 ? 6 : 4);
        byte[] copied = Enumerable.Range(0, 4).Select(fixture.Ppu.ReadPhysicalSecondaryOam).ToArray();
        CollectionAssert.AreEqual(new byte[] { 0, resumedTile, resumedAttributes, 0xFF }, copied);
        Assert.AreEqual((byte)4, fixture.Ppu.OamAddress);
    }

    [TestMethod]
    public void OamDataAlternatesBetweenPrimaryAndSecondaryAfterEvaluationWraps()
    {
        const byte lastRejectedSpriteY = 0xE3;
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341 + 1);
        for (int sprite = 0; sprite < 64; sprite++)
        {
            fixture.WriteRegister(3, (byte)(sprite * 4));
            fixture.WriteRegister(4, sprite < 2 ? (byte)0 : lastRejectedSpriteY);
        }
        fixture.WriteRegister(3, 0);
        fixture.WriteRegister(1, 0x08);
        fixture.AdvanceDots(341 - fixture.Ppu.Dot + 205);

        Assert.AreEqual((0, 205), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        Assert.AreEqual(lastRejectedSpriteY, fixture.Ppu.ReadPhysicalSecondaryOam(8));
        Assert.AreEqual((byte)0, fixture.ReadRegister(4));
        fixture.AdvanceDots(1);
        Assert.AreEqual(lastRejectedSpriteY, fixture.ReadRegister(4));
        fixture.AdvanceDots(1);
        Assert.AreEqual((byte)0, fixture.ReadRegister(4));
        fixture.AdvanceDots(1);
        Assert.AreEqual(lastRejectedSpriteY, fixture.ReadRegister(4));
        Assert.AreEqual(lastRejectedSpriteY, fixture.Ppu.ReadPhysicalSecondaryOam(8));
    }

    [TestMethod]
    public void OutOfRangeMisalignedOamCandidateRealignsTheNextSpriteAddress()
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341 + 1);
        fixture.WriteRegister(3, 0x01);
        fixture.WriteRegister(4, 0x80);
        fixture.WriteRegister(3, 0x04);
        fixture.WriteRegister(4, 0x20);
        fixture.WriteRegister(4, 0x40);
        fixture.WriteRegister(1, 0x08);
        fixture.AdvanceDots(341 - fixture.Ppu.Dot + 64);
        fixture.WriteRegister(3, 0x01);
        fixture.AdvanceDots(1);
        Assert.AreEqual((0, 65), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        Assert.AreEqual((byte)0x80, fixture.ReadRegister(4));

        fixture.AdvanceDots(1);
        Assert.AreEqual((byte)0x04, fixture.Ppu.OamAddress);
        fixture.AdvanceDots(1);
        Assert.AreEqual((byte)0x20, fixture.ReadRegister(4));
    }

    [TestMethod]
    [DataRow((byte)0x00, (byte)0x05)]
    [DataRow((byte)0x40, (byte)0x04)]
    public void LastCopiedSpriteByteQualifiesRealignmentOfAMisalignedOamAddress(
        byte copiedX, byte expectedNextAddress)
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341 + 1);
        fixture.WriteRegister(3, 0x04);
        fixture.WriteRegister(4, copiedX);
        fixture.WriteRegister(1, 0x08);
        fixture.AdvanceDots(341 - fixture.Ppu.Dot + 64);
        fixture.WriteRegister(3, 0x01);

        fixture.AdvanceDots(8);
        Assert.AreEqual((0, 72), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        Assert.AreEqual(copiedX, fixture.Ppu.ReadPhysicalSecondaryOam(3));
        Assert.AreEqual(expectedNextAddress, fixture.Ppu.OamAddress);
    }

    [TestMethod]
    [DataRow(267, (byte)0)]
    [DataRow(268, (byte)0x81)]
    public void SpriteFetchRetainsItsSecondaryOamAddressDuringForcedBlank(int blankAfterDot, byte initialOamRead)
    {
        PpuFixture fixture = PrepareEightSpritesForEvaluation();
        fixture.AdvanceDots(9 * 341 - fixture.Ppu.Dot + blankAfterDot);
        Assert.AreEqual((8, blankAfterDot), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        Assert.AreEqual(initialOamRead, fixture.ReadRegister(4));

        fixture.WriteRegister(1, 0);
        fixture.AdvanceDots(18);
        fixture.WriteRegister(1, 0x18);
        fixture.AdvanceDots(324 - fixture.Ppu.Dot);

        Assert.AreEqual((byte)7, fixture.Ppu.ReadPhysicalSecondaryOam(24));
        Assert.AreEqual((byte)7, fixture.ReadRegister(4));
    }

    [TestMethod]
    [DataRow(false, (byte)0x80)]
    [DataRow(true, (byte)1)]
    public void SecondaryOamFillInhibitsFetchIncrementsUntilTheEvaluationReset(
        bool blankTheEvaluationReset, byte expectedOamRead)
    {
        PpuFixture fixture = PrepareEightSpritesForEvaluation();
        fixture.AdvanceDots(9 * 341 - fixture.Ppu.Dot + 254);
        if (blankTheEvaluationReset)
        {
            fixture.WriteRegister(1, 0);
            fixture.AdvanceDots(2);
            fixture.WriteRegister(1, 0x18);
        }
        fixture.AdvanceDots(260 - fixture.Ppu.Dot);
        Assert.AreEqual((8, 260), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        Assert.AreEqual(expectedOamRead, fixture.ReadRegister(4));
    }

    [TestMethod]
    public void VisibleSpriteFetchUsesFrozenSecondaryYForThePatternRow()
    {
        PpuFixture fixture = PrepareEightSpritesForEvaluation();
        fixture.AdvanceDots(9 * 341 - fixture.Ppu.Dot + 254);
        Assert.AreEqual((8, 254), (fixture.Ppu.Scanline, fixture.Ppu.Dot));

        // Blanking covers the evaluation reset, so the full secondary address stays at zero.
        fixture.WriteRegister(1, 0);
        fixture.AdvanceDots(1);
        fixture.WriteRegister(3, 3); // Select a distinct primary byte in the same OAM row.
        fixture.AdvanceDots(1);
        Assert.AreEqual((byte)0x80, fixture.Ppu.OamDataLatch);
        Assert.AreEqual((byte)1, fixture.Ppu.ReadPhysicalSecondaryOam(0));
        fixture.WriteRegister(1, 0x18);
        fixture.AdvanceDots(5);

        Assert.AreEqual((8, 261), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.LatchAddress);
        // The frozen byte supplies tile 1 and Y=1, so line 8 fetches row 7.
        Assert.AreEqual((ushort)0x0017, fixture.Board.PpuMemoryAddress);
    }

    private static PpuFixture PrepareEightSpritesForEvaluation()
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341 + 1);
        for (int sprite = 0; sprite < 64; sprite++)
        {
            fixture.WriteRegister(3, (byte)(sprite * 4));
            fixture.WriteRegister(4, sprite < 8 ? (byte)(sprite + 1) : byte.MaxValue);
            fixture.WriteRegister(4, 0);
            fixture.WriteRegister(4, 0);
            fixture.WriteRegister(4, (byte)(0x80 + sprite));
        }
        fixture.WriteRegister(3, 0);
        fixture.WriteRegister(1, 0x18);
        return fixture;
    }

    [TestMethod]
    [DataRow(8, 4)]
    [DataRow(88, 4)]
    [DataRow(263, 3)]
    [DataRow(323, 0)]
    public void PreRenderOamHandoffCopiesTheCurrentPrimaryRowToTheRetainedSecondaryRow(
        int blankAfterDot, int destinationRow)
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341 + 1);
        for (int sprite = 0; sprite < 64; sprite++)
        {
            fixture.WriteRegister(3, (byte)(sprite * 4));
            fixture.WriteRegister(4, sprite == 1 ? (byte)0 : (byte)0xFF);
        }
        byte[] sourcePrimaryRow = [0xA5, 0xB1, 0xE3, 0x55, 0xD7, 0xC2, 0x60, 0x64];
        fixture.WriteRegister(3, 0x10);
        foreach (byte value in sourcePrimaryRow)
            fixture.WriteRegister(4, value);
        fixture.WriteRegister(3, 0);
        fixture.WriteRegister(1, 0x08);

        fixture.AdvanceDots(341 - fixture.Ppu.Dot + blankAfterDot);
        Assert.AreEqual((0, blankAfterDot), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        fixture.WriteRegister(1, 0);
        fixture.AdvanceDots(241 * 341 + 2 - blankAfterDot);
        Assert.AreEqual((241, 2), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        fixture.WriteRegister(3, 0x13);
        fixture.WriteRegister(1, 0x08);
        fixture.AdvanceDots((261 - 241) * 341 - 3);
        Assert.AreEqual((260, 340), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        int destinationAddress = destinationRow * 8;
        Assert.AreEqual((byte)0xFF, fixture.Ppu.ReadPhysicalOam(destinationAddress));
        byte sourceSecondaryByte = fixture.Ppu.ReadPhysicalSecondaryOam(2);

        fixture.AdvanceDots(1);
        Assert.AreEqual((261, 0), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        for (int byteInRow = 0; byteInRow < sourcePrimaryRow.Length; byteInRow++)
        {
            Assert.AreEqual(sourcePrimaryRow[byteInRow], fixture.Ppu.ReadPhysicalOam(destinationAddress + byteInRow));
            Assert.AreEqual(sourcePrimaryRow[byteInRow], fixture.Ppu.ReadPhysicalOam(0x10 + byteInRow));
        }
        Assert.AreEqual(sourceSecondaryByte, fixture.Ppu.ReadPhysicalSecondaryOam(destinationRow));
    }

    [TestMethod]
    [DataRow(338)]
    [DataRow(340)]
    public void Dot339CountdownRequestSurvivesBlankingOnTheNextLine(int disableAfterDot)
    {
        const int spriteX = 128;
        const int blankedVisibleDots = 16;
        var fixture = SpriteFixture(spriteX, attributes: 0, mask: 0x1E);
        fixture.AdvanceDots(341 - fixture.Ppu.Dot + disableAfterDot);
        Assert.AreEqual(0, fixture.Ppu.Scanline);
        Assert.AreEqual(disableAfterDot, fixture.Ppu.Dot);
        // Both writes follow the sprite fetch. Only the earlier write covers dot 339.
        fixture.WriteRegister(1, 0);
        fixture.AdvanceDots(341 - disableAfterDot + blankedVisibleDots);
        Assert.AreEqual(1, fixture.Ppu.Scanline);
        Assert.AreEqual(blankedVisibleDots, fixture.Ppu.Dot);
        Assert.IsFalse(fixture.Ppu.RenderingEnabled);
        fixture.WriteRegister(1, 0x1E);

        int firstSpritePixel = -1;
        for (int x = blankedVisibleDots; x < 255; x++)
        {
            fixture.AdvanceDots(1);
            if (fixture.Ppu.PixelAtThisEdge is { Color: 0x25 } pixel)
            {
                firstSpritePixel = pixel.X;
                break;
            }
        }

        Assert.AreEqual(disableAfterDot < 339 ? blankedVisibleDots : spriteX, firstSpritePixel);
    }

    [TestMethod]
    public void PreRenderFetchExposesWhetherStaleSecondaryOamSuppliesTheTile()
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341 + 1);
        byte[] oam = OffscreenOam();
        oam[0] = 239;
        oam[1] = 1;
        oam[2] = 0;
        oam[3] = 8;
        LoadPrimaryOam(fixture, oam);
        fixture.WriteRegister(1, 0x14);

        // Evaluation on line 239 left the sprite in secondary OAM. The pre-render
        // line has no new evaluation before its first sprite pattern fetch.
        fixture.AdvanceDots(341 - fixture.Ppu.Dot + 261 * 341 + 261);
        Assert.AreEqual(261, fixture.Ppu.Scanline);
        Assert.AreEqual(261, fixture.Ppu.Dot);
        Assert.AreEqual((byte)239, fixture.Ppu.ReadPhysicalSecondaryOam(0));
        Assert.AreEqual((byte)1, fixture.Ppu.ReadPhysicalSecondaryOam(1));
        Assert.AreEqual((byte)8, fixture.Ppu.ReadPhysicalSecondaryOam(3));
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.LatchAddress);

        // The current model suppresses the pre-render slot and fetches tile $FF.
        Assert.AreEqual((ushort)0x0FF0, fixture.Board.PpuMemoryAddress);
        fixture.AdvanceDots(2);
        Assert.AreEqual((ushort)0x0FF8, fixture.Board.PpuMemoryAddress);
    }

    [TestMethod]
    public void EvaluationReadsPrimaryAndWritesSecondaryOnAlternatingDots()
    {
        var fixture = new PpuFixture();
        fixture.AdvanceDots(261 * 341 + 1);
        byte[] oam = OffscreenOam();
        for (int sprite = 0; sprite < 8; sprite++)
        {
            oam[sprite * 4] = 0;
            oam[sprite * 4 + 1] = (byte)(sprite + 0x10);
        }
        oam[9 * 4 + 1] = 0; // An out-of-range ninth Y moves the next comparison to a tile byte.
        LoadPrimaryOam(fixture, oam);
        fixture.WriteRegister(1, 0x18);

        fixture.AdvanceDots(341 - fixture.Ppu.Dot + 64);
        Assert.AreEqual(byte.MaxValue, fixture.ReadRegister(4));
        Assert.AreEqual(byte.MaxValue, fixture.Ppu.ReadPhysicalSecondaryOam(0));

        fixture.AdvanceDots(1);
        Assert.AreEqual((byte)0, fixture.ReadRegister(4));
        Assert.AreEqual(byte.MaxValue, fixture.Ppu.ReadPhysicalSecondaryOam(0));
        fixture.AdvanceDots(1);
        Assert.AreEqual((byte)0, fixture.Ppu.ReadPhysicalSecondaryOam(0));

        fixture.AdvanceDots(130 - fixture.Ppu.Dot);
        Assert.IsFalse(fixture.Ppu.SpriteOverflow);
        Assert.AreEqual((byte)0x17, fixture.Ppu.ReadPhysicalSecondaryOam(29));
        fixture.AdvanceDots(2);
        Assert.IsTrue(fixture.Ppu.SpriteOverflow);
        Assert.AreEqual(0, fixture.ReadRegister(2) & 0x20);
        fixture.AdvanceDots(1);
        Assert.AreEqual(0x20, fixture.ReadRegister(2) & 0x20);

        fixture.Board.Reset.RequestWarmReset();
        fixture.Board.AdvanceSharedResetAtCpuBoundary();
        fixture.Ppu.ApplyResetLineChange();
        fixture.Board.AdvanceSharedResetAtCpuBoundary();
        fixture.Ppu.ApplyResetLineChange();
        Assert.AreEqual(0, fixture.ReadRegister(2) & 0x20);
    }

    [TestMethod]
    [DataRow(0, 0x00, 0x1E, 0x25, true)]
    [DataRow(0, 0x20, 0x1E, 0x11, true)]
    [DataRow(0, 0x00, 0x18, 0x0F, false)]
    [DataRow(0, 0x00, 0x1C, 0x25, false)]
    [DataRow(254, 0x00, 0x1E, 0x25, true)]
    [DataRow(255, 0x00, 0x1E, 0x25, false)]
    public void SpriteZeroComparisonUsesOpaquePixelsAfterClippingAndIgnoresX255(
        int x, int attributes, int mask, int selectedColor, bool expectedHit)
    {
        var fixture = SpriteFixture((byte)x, (byte)attributes, (byte)mask);
        fixture.AdvanceDots(341 - fixture.Ppu.Dot + 341 + x + 1);

        Assert.AreEqual(new DigitalPixel((byte)x, 1, (byte)selectedColor, 0), fixture.Ppu.PixelAtThisEdge);
        Assert.IsFalse(fixture.Ppu.SpriteZeroHit);
        fixture.StepPpuEdge();
        Assert.IsNull(fixture.Ppu.PixelAtThisEdge);
        for (int transition = 0; transition < 7; transition++)
            fixture.StepPpuEdge();
        Assert.AreEqual(expectedHit, fixture.Ppu.SpriteZeroHit);
    }

    [TestMethod]
    public void HeldStatusReadPublishesSpriteZeroHitOnTheFollowingDot()
    {
        var fixture = SpriteFixture(x: 0, attributes: 0, mask: 0x1E);
        fixture.AdvanceDots(341 - fixture.Ppu.Dot + 341 + 1);
        Assert.IsFalse(fixture.Ppu.SpriteZeroHit);

        byte openingStatus = fixture.ReadRegisterAcrossDots(2, dots: 1, newlySetBits: 0x40);

        Assert.AreEqual(0, openingStatus & 0x40);
        Assert.IsTrue(fixture.Ppu.SpriteZeroHit);
    }

    [TestMethod]
    public void HigherPriorityBehindBackgroundSpriteStillHidesTheNextSprite()
    {
        var fixture = SpriteFixture(x: 8, attributes: 0x20, mask: 0x1E, overlap: true);
        fixture.AdvanceDots(341 - fixture.Ppu.Dot + 341 + 9);

        Assert.AreEqual(new DigitalPixel(8, 1, 0x11, 0), fixture.Ppu.PixelAtThisEdge);
        fixture.AdvanceDots(1);
        Assert.IsTrue(fixture.Ppu.SpriteZeroHit);
    }

    [TestMethod]
    public void TallFlippedSpriteFetchUsesTheSelectedBankAndBottomRow()
    {
        byte[] chr = new byte[8192];
        chr[0x1037] = 0x01; // Vertical flip selects the last row. Horizontal flip starts at bit 0.
        var fixture = new PpuFixture(chrRom: chr);
        fixture.AdvanceDots(261 * 341 + 1);
        byte[] oam = OffscreenOam();
        oam[0] = 0;
        oam[1] = 3;
        oam[2] = 0xC0;
        oam[3] = 0;
        LoadPrimaryOam(fixture, oam);
        WritePpuByte(fixture, 0x3F11, 0x27);
        fixture.WriteRegister(0, 0x20);
        fixture.WriteRegister(1, 0x14);

        fixture.AdvanceDots(341 - fixture.Ppu.Dot + 261);
        Assert.AreEqual((ushort)0x1037, fixture.Board.PpuMemoryAddress);
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.LatchAddress);
        fixture.AdvanceDots(2);
        Assert.AreEqual((ushort)0x103F, fixture.Board.PpuMemoryAddress);

        fixture.AdvanceDots(342 - fixture.Ppu.Dot);
        Assert.AreEqual(new DigitalPixel(0, 1, 0x27, 0), fixture.Ppu.PixelAtThisEdge);
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public void PreRenderYComparisonUsesTheSelectedSecondaryByteWhenRenderingResumes(
        bool shortenedFrame, bool resumeOnFirstFetch)
    {
        byte[] chr = new byte[8192];
        chr[0x15] = 0xC0; // Two opaque pixels in row 5 of tile 1.
        var fixture = new PpuFixture(chrRom: chr);
        fixture.AdvanceDots(261 * 341 + 1);
        byte[] oam = OffscreenOam();
        oam[0] = 0;
        oam[1] = 1;
        oam[2] = 0;
        oam[3] = 8;
        LoadPrimaryOam(fixture, oam);
        WritePpuByte(fixture, 0x3F00, 0x0F);
        WritePpuByte(fixture, 0x3F11, 0x25);
        for (int dot = 0; dot <= 2 * 262 * 341; dot++)
        {
            if (fixture.Ppu.Scanline == 0 && fixture.Ppu.Dot == 0 && fixture.Ppu.OddFrame == shortenedFrame)
                break;
            fixture.AdvanceDots(1);
        }
        Assert.AreEqual((0, 0, shortenedFrame), (fixture.Ppu.Scanline, fixture.Ppu.Dot, fixture.Ppu.OddFrame));

        fixture.WriteRegister(1, 0x14);
        fixture.AdvanceDots(256);
        Assert.AreEqual((byte)1, fixture.Ppu.ReadPhysicalSecondaryOam(1));
        fixture.WriteRegister(1, 0); // Preserve the evaluated row across forced blank.
        fixture.AdvanceDots(261 * 341 - (resumeOnFirstFetch ? 0 : 1));
        Assert.AreEqual((261, resumeOnFirstFetch ? 256 : 255, shortenedFrame),
            (fixture.Ppu.Scanline, fixture.Ppu.Dot, fixture.Ppu.OddFrame));
        fixture.WriteRegister(3, 4); // Primary $FF differs from the selected secondary Y of $00.
        fixture.WriteRegister(1, 0x14);

        fixture.AdvanceDots(261 - fixture.Ppu.Dot);
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.LatchAddress);
        // D43's Y comparison path uses secondary OAM. The earlier primary-byte
        // assumption predicted $0FF0/$0FF8 and no pixels on the same-dot resume.
        Assert.AreEqual((ushort)0x0015, fixture.Board.PpuMemoryAddress);
        fixture.AdvanceDots(1);
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.Read);
        Assert.AreEqual((byte)0xC0, fixture.Board.PpuAddressData.Value);
        fixture.AdvanceDots(1);
        Assert.AreEqual((ushort)0x001D, fixture.Board.PpuMemoryAddress);

        while (fixture.Ppu.Scanline != 0)
            fixture.AdvanceDots(1);
        List<byte> spritePixels = [];
        for (int dot = 1; dot <= 16; dot++)
        {
            fixture.AdvanceDots(1);
            if (fixture.Ppu.PixelAtThisEdge is { Color: 0x25 } pixel)
                spritePixels.Add(pixel.X);
        }
        byte[] expectedPixels = [shortenedFrame ? (byte)0 : (byte)8, 9];
        CollectionAssert.AreEqual(expectedPixels, spritePixels);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AbortingSpritePatternFetchPreservesTheUnshiftedPixel(bool abortFetch)
    {
        var fixture = SpriteFixture(255, attributes: 0, mask: 0x14, firstRowPattern: 0xC0);
        fixture.AdvanceDots((341 - fixture.Ppu.Dot) + 341 + 256);
        Assert.AreEqual((1, 256), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        Assert.AreEqual(new DigitalPixel(255, 1, 0x25, 0), fixture.Ppu.PixelAtThisEdge);

        fixture.AdvanceDots(1);
        Assert.AreEqual(257, fixture.Ppu.Dot);
        Assert.IsTrue(fixture.Ppu.MemoryStrobes.LatchAddress);
        if (abortFetch)
            fixture.WriteRegister(1, 0);

        fixture.AdvanceDots(338 - 257);
        if (abortFetch)
            fixture.WriteRegister(1, 0x14);

        fixture.AdvanceDots(4);
        Assert.AreEqual((2, 1), (fixture.Ppu.Scanline, fixture.Ppu.Dot));
        Assert.AreEqual(new DigitalPixel(0, 2, abortFetch ? (byte)0x25 : (byte)0x0F, 0), fixture.Ppu.PixelAtThisEdge);
    }

    private static PpuFixture SpriteFixture(byte x, byte attributes, byte mask, bool overlap = false, byte firstRowPattern = 0x80)
    {
        byte[] chr = new byte[8192];
        Array.Fill(chr, byte.MaxValue, 0, 8); // Opaque background tile zero on each row.
        chr[0x10] = firstRowPattern;
        var fixture = new PpuFixture(chrRom: chr);
        fixture.AdvanceDots(261 * 341 + 1);
        byte[] oam = OffscreenOam();
        oam[0] = 0;
        oam[1] = 1;
        oam[2] = attributes;
        oam[3] = x;
        if (overlap)
        {
            oam[4] = 0;
            oam[5] = 1;
            oam[6] = 1;
            oam[7] = x;
        }
        LoadPrimaryOam(fixture, oam);
        WritePpuByte(fixture, 0x3F00, 0x0F);
        WritePpuByte(fixture, 0x3F01, 0x11);
        WritePpuByte(fixture, 0x3F11, 0x25);
        WritePpuByte(fixture, 0x3F15, 0x35);
        fixture.WriteRegister(5, 0);
        fixture.WriteRegister(5, 0);
        fixture.WriteRegister(1, mask);
        return fixture;
    }

    private static byte[] OffscreenOam()
    {
        byte[] contents = new byte[256];
        Array.Fill(contents, byte.MaxValue);
        return contents;
    }

    private static void LoadPrimaryOam(PpuFixture fixture, byte[] contents)
    {
        fixture.WriteRegister(3, 0);
        foreach (byte value in contents)
            fixture.WriteRegister(4, value);
    }
}
