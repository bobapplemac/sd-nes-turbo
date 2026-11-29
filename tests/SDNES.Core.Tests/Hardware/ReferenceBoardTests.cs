using SDNES.Cartridges;
using SDNES.Hardware;

namespace SDNES.Core.Tests.Hardware;

[TestClass]
public sealed class ReferenceBoardTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(0)]
    [DataRow(2)]
    [DataRow(4)]
    [DataRow(6)]
    public void ResetReleaseEstablishesTheSelectedCpuAndPpuClockRelationship(int ppuOffset)
    {
        var board = new Motherboard(CreateProgramCartridge(), ppuStartupOffset: ppuOffset);
        for (int edge = 1; edge <= 24 + ppuOffset + 16; edge++)
        {
            board.StepClockEdge();
            Assert.AreEqual(edge >= 24, board.Reset.ResetN.Value, $"edge {edge}");
            Assert.AreEqual(edge >= 33, board.Cpu.M2High, $"edge {edge}");
            bool expectedDotBoundary = edge >= 24 + ppuOffset && (edge - 24 - ppuOffset) % 8 == 0;
            Assert.AreEqual(expectedDotBoundary, board.Ppu.DotBoundary, $"edge {edge}");
            if (expectedDotBoundary)
                Assert.AreEqual((edge - 24 - ppuOffset) / 8, board.Ppu.Dot);
        }
    }

    [TestMethod]
    [DataRow(true, 0x00)]
    [DataRow(true, 0x40)]
    [DataRow(true, 0x80)]
    [DataRow(true, 0xC0)]
    [DataRow(false, 0x00)]
    [DataRow(false, 0x40)]
    [DataRow(false, 0x80)]
    [DataRow(false, 0xC0)]
    public void ApuResetRestartsAtFirstGetAndRetainsWarmFrameControl(bool resetReleaseStartsOnGet, int frameControl)
    {
        byte[] prg = new byte[16_384];
        byte[] program =
        [
            0xA5, 0x00, 0xD0, 0x11,             // LDA $00 / BNE $8015. Skip programming on warm reset.
            0xE6, 0x00,                         // INC $00. WRAM carries the boot marker.
            0xA9, (byte)frameControl, 0x8D, 0x17, 0x40, // STA $4017
            0xA9, 0x01, 0x8D, 0x15, 0x40,       // Enable pulse 1.
            0xA9, 0x08, 0x8D, 0x03, 0x40,       // Load pulse 1 length with 254.
            0x4C, 0x15, 0x80                    // JMP $8015
        ];
        program.CopyTo(prg, 0);
        prg[0x3FFD] = 0x80;
        var board = new Motherboard(NromCartridge.Create(
            NromVariant.Nrom128, NametableMirroring.Horizontal, prg, new byte[8_192]),
            resetReleaseStartsOnGet: resetReleaseStartsOnGet);
        var apu = board.Cpu.Apu;
        bool expectedFiveStep = (frameControl & 0x80) != 0;
        bool expectedInhibit = (frameControl & 0x40) != 0;
        int expectedAgeAtFirstFetch = resetReleaseStartsOnGet ? 7 : 6;

        StepToEdge(24);
        Assert.IsTrue(board.Reset.ResetN.Value);
        Assert.AreEqual(resetReleaseStartsOnGet, board.Cpu.DmaGetCycle);
        Assert.IsFalse(apu.FiveStepMode || apu.FrameIrqInhibited || apu.Status.FrameInterruptStatus);
        Assert.AreEqual((byte)0, apu.Pulse1.Length.Value);
        StepToEdge(24 + 7 * 24);
        Assert.AreEqual((ushort)0x8000, board.CpuAddress.Value);
        Assert.IsTrue(board.CpuRead.Value);
        Assert.AreEqual(expectedAgeAtFirstFetch, apu.FrameSequenceAge);

        // By the first frame IRQ opportunity the program has completed its register writes.
        while (apu.FrameSequenceAge != 29828 && board.MasterTransition < 730_000)
            board.StepClockEdge();
        Assert.AreEqual(29828, apu.FrameSequenceAge);
        Assert.AreEqual(expectedFiveStep, apu.FiveStepMode);
        Assert.AreEqual(expectedInhibit, apu.FrameIrqInhibited);
        Assert.IsGreaterThan((byte)0, apu.Pulse1.Length.Value);
        Assert.AreEqual(!expectedFiveStep, apu.Status.FrameInterruptStatus);

        board.Reset.RequestWarmReset();
        ulong warmReleaseEdge = board.MasterTransition + 2 * 24;
        StepToEdge(warmReleaseEdge - 24);
        Assert.IsFalse(board.Reset.ResetN.Value);
        StepToEdge(warmReleaseEdge);
        Assert.IsTrue(board.Reset.ResetN.Value);
        Assert.AreEqual(resetReleaseStartsOnGet, board.Cpu.DmaGetCycle);
        Assert.IsFalse(apu.Status.FrameInterruptStatus || apu.Status.FrameInterruptRequested);
        Assert.AreEqual((byte)0, apu.Pulse1.Length.Value);
        StepToEdge(warmReleaseEdge + 7 * 24);
        Assert.AreEqual((ushort)0x8000, board.CpuAddress.Value);
        Assert.IsTrue(board.CpuRead.Value);
        Assert.AreEqual(expectedAgeAtFirstFetch, apu.FrameSequenceAge);
        Assert.AreEqual(expectedFiveStep, apu.FiveStepMode);
        Assert.AreEqual(expectedInhibit, apu.FrameIrqInhibited);

        ulong firstFrameIrqEdge = warmReleaseEdge + (ulong)(29828 + (resetReleaseStartsOnGet ? 0 : 1)) * 24;
        StepToEdge(firstFrameIrqEdge - 1);
        Assert.IsFalse(apu.Status.FrameInterruptStatus || apu.Status.FrameInterruptRequested);
        StepToEdge(firstFrameIrqEdge);
        Assert.AreEqual(!expectedFiveStep, apu.Status.FrameInterruptStatus);
        Assert.AreEqual(!expectedFiveStep && !expectedInhibit, apu.Status.FrameInterruptRequested);

        void StepToEdge(ulong targetEdge)
        {
            while (board.MasterTransition < targetEdge)
                board.StepClockEdge();
        }
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(2)]
    [DataRow(4)]
    [DataRow(6)]
    public void SelectedStatusReadCrossesPreRenderSpriteFlagClear(int ppuOffset)
    {
        byte[] prg = new byte[16_384];
        byte[] program =
        [
            0x2C, 0x02, 0x20, 0x10, 0xFB, // BIT $2002 / BPL, wait through full frames.
            0x2C, 0x02, 0x20, 0x10, 0xFB,
            0x2C, 0x02, 0x20, 0x10, 0xFB,
            0x2C, 0x02, 0x20, 0x10, 0xFB,
            0xA9, 0x1E, 0x8D, 0x01, 0x20, // Enable sprites and background, including the left edge.
            0x4C, 0x19, 0x80              // JMP $8019
        ];
        program.CopyTo(prg, 0);
        byte[] statusRead = [0xAD, 0x02, 0x20]; // LDA $2002
        statusRead.CopyTo(prg, 0x100);
        prg[0x3FFD] = 0x80;
        byte[] chr = new byte[8_192];
        // Blank WRAM-backed nametables and cold OAM select opaque tile zero.
        Array.Fill(chr, byte.MaxValue, 0, 8);
        var board = new Motherboard(NromCartridge.Create(
            NromVariant.Nrom128, NametableMirroring.Horizontal, prg, chr), ppuStartupOffset: ppuOffset);

        while (board.MasterTransition < 4_400_000
            && !(board.Ppu.Scanline == 260 && board.Ppu.Dot == 300 && board.Ppu.DotBoundary && board.Ppu.SpriteZeroHit))
            board.StepClockEdge();
        Assert.IsTrue(board.Ppu.SpriteZeroHit && board.Ppu.SpriteOverflow && board.Ppu.Vblank);
        Assert.AreEqual(260, board.Ppu.Scanline);
        Assert.AreEqual(300, board.Ppu.Dot);

        ulong clearEdge = board.MasterTransition + (341 - 300 + 1) * 8;
        ulong cpuSampleEdge = clearEdge + (24 - clearEdge % 24);
        ulong readSelectEdge = cpuSampleEdge - 15;
        Assert.IsLessThan(clearEdge, readSelectEdge);

        // Start the instruction on its opcode-cycle boundary. Its fourth cycle
        // closes at cpuSampleEdge, while the PPU and motherboard keep normal clocks.
        ulong opcodeCycleStart = cpuSampleEdge - 4 * 24;
        while (board.MasterTransition < opcodeCycleStart)
            board.StepClockEdge();
        board.Cpu.Core.PrepareOpcodeFetchAt(0x8100);
        board.Cpu.DriveCpuBusPins();
        board.SettleCpuMemoryPins();

        while (board.MasterTransition < readSelectEdge)
            board.StepClockEdge();
        Assert.AreEqual((ushort)0x2002, board.CpuAddress.Value);
        Assert.IsTrue(board.CpuRead.Value && board.Cpu.M2High);
        Assert.IsFalse(board.PpuCpuChipSelectN.Value);
        Assert.AreEqual(0xE0, board.CpuData.Value & 0xE0);
        Assert.IsFalse(board.Ppu.Vblank);

        while (board.MasterTransition < clearEdge)
            board.StepClockEdge();
        Assert.AreEqual(261, board.Ppu.Scanline);
        Assert.AreEqual(1, board.Ppu.Dot);
        Assert.IsFalse(board.Ppu.SpriteZeroHit || board.Ppu.SpriteOverflow);
        Assert.IsTrue(board.Cpu.M2High);
        Assert.IsFalse(board.PpuCpuChipSelectN.Value);
        Assert.AreEqual(0x80, board.CpuData.Value & 0xE0);
        Assert.AreEqual((byte)0x9E, board.CpuData.Value);
        Assert.AreEqual((byte)0x9E, board.Ppu.CpuIoLatchValue);
        Assert.AreEqual(byte.MaxValue, board.CpuData.KnownMask);
        Assert.AreEqual(byte.MaxValue, board.CpuData.DrivenMask);
        Assert.AreEqual((byte)0, board.CpuData.ConflictMask);
        byte dataAtDotClear = board.CpuData.Value;

        while (board.MasterTransition < cpuSampleEdge)
            board.StepClockEdge();
        Assert.IsFalse(board.Cpu.M2High);
        Assert.IsTrue(board.PpuCpuChipSelectN.Value);
        Assert.AreEqual((byte)0x9E, board.Cpu.Core.A);
        TestContext.WriteLine(
            $"Offset {ppuOffset}, select edge {readSelectEdge}, flag clear edge {clearEdge}, M2 fall edge {cpuSampleEdge}. " +
            $"Status at flag clear ${dataAtDotClear & 0xE0:X2}, CPU sample ${board.Cpu.Core.A & 0xE0:X2}.");
    }

    [TestMethod]
    public void IndexedPageCrossingClearsThePpuWriteToggleOnTheTentativeRead()
    {
        byte[] prg = new byte[16_384];
        byte[] program =
        [
            0x2C, 0x02, 0x20, 0x10, 0xFB, // BIT $2002 / BPL, first vblank
            0x2C, 0x02, 0x20, 0x10, 0xFB, // BIT $2002 / BPL, after warmup
            0xA2, 0x03,                   // LDX #$03
            0xA9, 0x12,                   // LDA #$12
            0x8D, 0x05, 0x20,             // STA $2005, marks the next scroll write as second
            0xBD, 0xFF, 0x3F,             // LDA $3FFF,X, tentative $3F02 then corrected $4002
            0x4C, 0x14, 0x80              // JMP $8014
        ];
        program.CopyTo(prg, 0);
        prg[0x3FFD] = 0x80;
        var board = new Motherboard(NromCartridge.Create(
            NromVariant.Nrom128, NametableMirroring.Horizontal, prg, new byte[8192]));

        bool sawTentativeStatusRead = false;
        for (int edge = 0; edge < 1_500_000; edge++)
        {
            board.StepClockEdge();
            if (board.CpuAddress.Value == 0x3F02)
            {
                if (board.Cpu.CpuCyclePhase == 0)
                    Assert.IsTrue(board.Ppu.SecondScrollWrite);
                if (board.Cpu.M2High)
                {
                    Assert.IsTrue(board.CpuRead.Value);
                    Assert.IsFalse(board.PpuCpuChipSelectN.Value);
                    Assert.IsFalse(board.Ppu.SecondScrollWrite);
                    sawTentativeStatusRead = true;
                }
            }
            else if (board.CpuAddress.Value == 0x4002 && board.Cpu.M2High)
            {
                Assert.IsTrue(sawTentativeStatusRead);
                Assert.IsTrue(board.CpuRead.Value);
                Assert.IsTrue(board.PpuCpuChipSelectN.Value);
                return;
            }
        }
        Assert.Fail("The indexed read did not reach its corrected external address.");
    }

    [TestMethod]
    public void WarmResetAtTheEndOfAnInstructionWritePreservesTheClosingWramByte()
    {
        var board = new Motherboard(CreateProgramCartridge());
        for (int edge = 0; edge < 600; edge++)
        {
            board.StepClockEdge();
            if (!board.WramChipEnableN.Value && !board.CpuRead.Value && board.Cpu.CpuCyclePhase == 12)
                break;
        }

        Assert.AreEqual((ushort)0, board.CpuAddress.Value);
        Assert.AreEqual(12, board.Cpu.CpuCyclePhase);
        Assert.IsTrue(board.Reset.ResetN.Value);
        Assert.IsTrue(board.Cpu.M2High);
        Assert.IsFalse(board.WramChipEnableN.Value);
        Assert.AreEqual((byte)0x42, board.CpuData.Value);
        Assert.AreEqual(byte.MaxValue, board.CpuData.KnownMask);
        Assert.AreEqual((byte)0, board.Wram.ReadPhysicalByte(0));

        board.Reset.RequestWarmReset();
        for (int edge = 0; edge < 11; edge++)
            board.StepClockEdge();

        Assert.AreEqual(23, board.Cpu.CpuCyclePhase);
        Assert.IsTrue(board.Reset.ResetN.Value);
        Assert.AreEqual((byte)0, board.Wram.ReadPhysicalByte(0));
        board.StepClockEdge();

        Assert.AreEqual(0, board.Cpu.CpuCyclePhase);
        Assert.IsFalse(board.Reset.ResetN.Value);
        Assert.IsTrue(board.WramChipEnableN.Value);
        Assert.AreEqual((byte)0x42, board.Wram.ReadPhysicalByte(0));
        Assert.AreEqual((byte)0, board.Wram.ReadPhysicalByte(1));
    }

    [TestMethod]
    [DataRow(NromVariant.Nrom128, NametableMirroring.Horizontal, 0x12B, 0x52B)]
    [DataRow(NromVariant.Nrom128, NametableMirroring.Vertical, 0x52B, 0x12B)]
    [DataRow(NromVariant.Nrom256, NametableMirroring.Horizontal, 0x12B, 0x52B)]
    [DataRow(NromVariant.Nrom256, NametableMirroring.Vertical, 0x52B, 0x12B)]
    public void ProgramBootsThroughThePhysicalResetVectorAndProducesColorSoundAndNmi(
        NromVariant variant, NametableMirroring mirroring, int selectedCiramOffset, int unselectedCiramOffset)
    {
        var board = new Motherboard(CreateProgramCartridge(variant, mirroring));
        bool observedNmiLow = false;
        bool observedPulse = false;
        bool observedProgrammedColor = false;
        for (int edge = 0; edge < 2_200_000; edge++)
        {
            board.StepClockEdge();
            observedNmiLow |= !board.NmiN;
            observedPulse |= board.Cpu.Apu.ChannelLevels.Pulse1 == 0x0F;
            observedProgrammedColor |= board.Ppu.PixelAtThisEdge is { Color: 0x30 };
            if (observedNmiLow && observedPulse && observedProgrammedColor && board.Wram.ReadPhysicalByte(1) > 0)
                break;
        }

        Assert.IsTrue(observedNmiLow);
        Assert.IsTrue(observedPulse);
        Assert.IsTrue(observedProgrammedColor);
        Assert.AreEqual((byte)0x30, board.Ppu.ReadPhysicalPalette(0));
        Assert.AreEqual((byte)0x42, board.Wram.ReadPhysicalByte(0));
        Assert.AreEqual((byte)1, board.Wram.ReadPhysicalByte(1));
        Assert.AreEqual((byte)0x5A, board.Ciram.ReadPhysicalByte(selectedCiramOffset));
        Assert.AreEqual((byte)0, board.Ciram.ReadPhysicalByte(unselectedCiramOffset));

        board.Reset.RequestWarmReset();
        for (int edge = 0; edge < 48; edge++)
            board.StepClockEdge();
        Assert.IsTrue(board.Reset.ResetN.Value);
        Assert.AreEqual((byte)0x42, board.Wram.ReadPhysicalByte(0));
        Assert.AreEqual((byte)0x30, board.Ppu.ReadPhysicalPalette(0));
        Assert.AreEqual((byte)0x5A, board.Ciram.ReadPhysicalByte(selectedCiramOffset));
        Assert.AreEqual((byte)0, board.Ciram.ReadPhysicalByte(unselectedCiramOffset));
        Assert.IsFalse(board.Ppu.NmiEnabled);
    }

    [TestMethod]
    [DataRow(16, 0)]
    [DataRow(17, 1)]
    public void OamDmaHoldsTheCoreWhileItsNmiPinKeepsSampling(int pulsePhase, int expectedHandlerCount)
    {
        byte[] prg = new byte[16384];
        byte[] program = [0xA9, 0x02, 0x8D, 0x14, 0x40, 0x4C, 0x05, 0x80]; // Start OAM DMA, then loop.
        program.CopyTo(prg, 0);
        byte[] handler = [0xE6, 0x02, 0x40]; // INC $02 / RTI.
        handler.CopyTo(prg, 0x100);
        prg[0x3FFB] = 0x81;
        prg[0x3FFD] = 0x80;
        var board = new Motherboard(NromCartridge.Create(
            NromVariant.Nrom128, NametableMirroring.Horizontal, prg, new byte[8192]));

        bool pulsed = false;
        for (int edge = 0; edge < 20_000; edge++)
        {
            bool pulseThisEdge = !pulsed && board.Cpu.OamDmaReading
                && board.Cpu.CpuCyclePhase == pulsePhase - 1;
            board.StepClockEdge(testNmiLevel: pulseThisEdge ? false : null);
            pulsed |= pulseThisEdge;
        }

        Assert.IsTrue(pulsed);
        Assert.IsFalse(board.Cpu.CoreReadHeld);
        Assert.AreEqual((byte)expectedHandlerCount, board.Wram.ReadPhysicalByte(2));
    }

    internal static NromCartridge CreateProgramCartridge(
        NromVariant variant = NromVariant.Nrom128, NametableMirroring mirroring = NametableMirroring.Vertical)
    {
        byte[] prg = new byte[variant == NromVariant.Nrom128 ? 16_384 : 32_768];
        byte[] resetProgram =
        [
            0xA9, 0x42, 0x85, 0x00,             // LDA #$42 / STA $00
            0x2C, 0x02, 0x20, 0x10, 0xFB,       // BIT $2002 / BPL (first vblank)
            0x2C, 0x02, 0x20, 0x10, 0xFB,       // BIT $2002 / BPL (after warmup)
            0xA9, 0x3F, 0x8D, 0x06, 0x20,       // $2006 high
            0xA9, 0x00, 0x8D, 0x06, 0x20,       // $2006 low
            0xA9, 0x30, 0x8D, 0x07, 0x20,       // $2007 writes backdrop palette
            0xA9, 0x25, 0x8D, 0x06, 0x20,       // $2006 high
            0xA9, 0x2B, 0x8D, 0x06, 0x20,       // $2006 low
            0xA9, 0x5A, 0x8D, 0x07, 0x20,       // $2007 writes nametable address $252B
            0xA9, 0x01, 0x8D, 0x15, 0x40,       // Enable pulse 1
            0xA9, 0xBF, 0x8D, 0x00, 0x40,       // Duty, constant volume, length halt
            0xA9, 0x20, 0x8D, 0x02, 0x40,       // Timer period low
            0xA9, 0x00, 0x8D, 0x03, 0x40,       // Timer high and length reload
            0xA9, 0x80, 0x8D, 0x00, 0x20,       // Enable PPU NMI
            0xA9, 0x08, 0x8D, 0x01, 0x20,       // Enable background
            0x4C, 0x4A, 0x80                    // JMP to itself
        ];
        resetProgram.CopyTo(prg, 0);
        byte[] nmiHandler = [0xE6, 0x01, 0x40]; // INC $01 / RTI
        nmiHandler.CopyTo(prg, 0x100);
        prg[^5] = 0x81; // NMI vector high at $FFFB
        prg[^3] = 0x80; // Reset vector high at $FFFD
        return NromCartridge.Create(variant, mirroring, prg, new byte[8192]);
    }
}
