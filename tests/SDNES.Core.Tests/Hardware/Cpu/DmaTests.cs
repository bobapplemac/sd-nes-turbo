using SDNES.Cartridges;
using SDNES.Hardware;
using SDNES.Hardware.Cpu;

namespace SDNES.Core.Tests.Hardware.Cpu;

[TestClass]
public sealed class DmaTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(false, 513, (byte)0x00)]
    [DataRow(true, 514, (byte)0x00)]
    [DataRow(false, 513, (byte)0x01)]
    [DataRow(true, 514, (byte)0xFE)]
    public void OamTransferUsesAlternatingReadsAndWritesAfterTheHalt(
        bool padWithThreeCycles, int haltedCycles, byte initialOamAddress)
    {
        byte[] setup = padWithThreeCycles ? [0xA5, 0x00] : [];
        Motherboard board = CreateBoard([
            .. setup,
            0xA9, initialOamAddress, 0x8D, 0x03, 0x20, // Set the PPU destination without changing halt parity.
            0xA9, 0x82, 0x8D, 0x14, 0x40, 0xEA
        ]);
        FindAtDataPhase(board, 0x4014, read: false);
        CloseCycle(board);
        Assert.AreEqual(initialOamAddress, board.Ppu.OamAddress);
        ushort heldAddress = board.Cpu.Core.BusAddress;

        Assert.AreEqual(heldAddress, board.Cpu.ExternalAddress);
        CloseCycle(board);
        if (haltedCycles == 514)
        {
            Assert.AreEqual(heldAddress, board.Cpu.ExternalAddress);
            CloseCycle(board);
        }

        for (int offset = 0; offset < 256; offset++)
        {
            Assert.IsTrue(board.Cpu.ExternalRead && board.Cpu.DmaGetCycle);
            Assert.AreEqual(0x8200 + offset, board.Cpu.ExternalAddress);
            Assert.AreEqual(heldAddress, board.Cpu.Core.BusAddress);
            CloseCycle(board);

            Assert.IsFalse(board.Cpu.ExternalRead || board.Cpu.DmaGetCycle);
            Assert.AreEqual(0x2004, board.Cpu.ExternalAddress);
            CloseCycle(board);
            int destinationAddress = (initialOamAddress + offset) & 0xFF;
            Assert.AreEqual(ExpectedOamByte(offset, initialOamAddress), board.Ppu.ReadPhysicalOam(destinationAddress));
        }

        Assert.AreEqual(initialOamAddress, board.Ppu.OamAddress);
        Assert.AreEqual(heldAddress, board.Cpu.ExternalAddress);
        CloseCycle(board);
        Assert.AreEqual(heldAddress + 1, board.Cpu.Core.BusAddress);
    }

    [TestMethod]
    public void ConsecutiveWritesTo4014ReplaceThePageBeforeTheFirstReadHalt()
    {
        Motherboard board = CreateBoard([0x0E, 0x14, 0x40, 0xEA]); // ASL $4014
        FindAtDataPhase(board, 0x4014, read: false);
        Assert.AreEqual(0x40, board.CpuData.Value);
        CloseCycle(board);
        Assert.AreEqual(0x4014, board.Cpu.ExternalAddress);
        Assert.IsFalse(board.Cpu.ExternalRead);
        AdvanceToDataPhase(board);
        Assert.AreEqual(0x80, board.CpuData.Value);
        CloseCycle(board);
        Assert.AreEqual(0x8003, board.Cpu.ExternalAddress);
        FindAtDataPhase(board, 0x8000, read: true);
        Assert.IsTrue(board.Cpu.DmaGetCycle);
        Assert.AreEqual(0x8003, board.Cpu.Core.BusAddress);
    }

    [TestMethod]
    public void DmcLoadHoldsOnTheSecondGetAndFetchesAfterDummyRead()
    {
        Motherboard board = CreateBoard([0xA9, 0x80, 0x8D, 0x10, 0x40, 0xA9, 0x10, 0x8D, 0x15, 0x40,
            0xEA, 0xEA, 0xEA, 0xEA, 0xEA]);
        FindAtDataPhase(board, 0x4015, read: false);
        int haltAfter = board.Cpu.DmaGetCycle ? 4 : 3;
        for (int elapsed = 0; elapsed < haltAfter; elapsed++)
            CloseCycle(board);

        Assert.AreEqual((ushort)1, board.Cpu.Apu.Dmc.BytesRemaining);
        ushort heldAddress = board.Cpu.Core.BusAddress;
        Assert.IsTrue(board.Cpu.DmaGetCycle);
        Assert.AreEqual(heldAddress, board.Cpu.ExternalAddress);
        CloseCycle(board);
        Assert.AreEqual(heldAddress, board.Cpu.ExternalAddress);
        Assert.AreEqual(heldAddress, board.Cpu.Core.BusAddress);
        CloseCycle(board);
        Assert.AreEqual(0xC000, board.Cpu.ExternalAddress);
        Assert.AreEqual(heldAddress, board.Cpu.Core.BusAddress);
        CloseCycle(board);
        Assert.IsTrue(board.Cpu.Apu.Dmc.InterruptRequested);
        Assert.IsFalse(board.Cpu.Apu.Dmc.BufferEmpty);
        Assert.AreEqual((ushort)0, board.Cpu.Apu.Dmc.BytesRemaining);
        Assert.AreEqual(heldAddress, board.Cpu.ExternalAddress);
        bool heldOpcodeFetch = board.Cpu.Core.OpcodeFetchPending;
        CloseCycle(board);
        Assert.AreNotEqual(heldOpcodeFetch, board.Cpu.Core.OpcodeFetchPending);
    }

    [TestMethod]
    public void DmcGetInsertsAReadGapAndOamRetriesTheSameOffset()
    {
        Motherboard board = CreateBoard([0xA9, 0x82, 0x8D, 0x14, 0x40, 0xEA]);
        FindAtDataPhase(board, 0x8208, read: true);
        board.Cpu.Apu.Dmc.LatchReaderEnable(true, board.Cpu.DmaGetCycle);

        int oamReadsBeforeDmc = 0;
        for (int elapsed = 0; board.Cpu.ExternalAddress != 0xC000 && elapsed < 12; elapsed++)
        {
            if (board.Cpu.ExternalAddress is >= 0x8208 and < 0x8300)
                oamReadsBeforeDmc++;
            CloseCycle(board);
        }
        Assert.AreEqual(0xC000, board.Cpu.ExternalAddress);
        CloseCycle(board);
        Assert.AreEqual(board.Cpu.Core.BusAddress, board.Cpu.ExternalAddress);
        Assert.IsTrue(board.Cpu.ExternalRead);
        CloseCycle(board);
        Assert.AreEqual(0x8208 + oamReadsBeforeDmc, board.Cpu.ExternalAddress);

        for (int elapsed = 0; elapsed < 512 && board.Cpu.ExternalAddress != 0x8006; elapsed++)
            CloseCycle(board);
        for (int offset = 0; offset < 256; offset++)
            Assert.AreEqual(ExpectedOamByte(offset), board.Ppu.ReadPhysicalOam(offset));
    }

    [TestMethod]
    [DataRow(252, true)]
    [DataRow(253, false)]
    public void DmcAtTheOamTailChangesTheFirstResumedCpuParity(int startOffset, bool dmcBeforeFinalOamPut)
    {
        Motherboard board = CreateBoard([0xA9, 0x82, 0x8D, 0x14, 0x40, 0xEA]);
        FindAtDataPhase(board, (ushort)(0x8200 + startOffset), read: true);
        board.Cpu.Apu.Dmc.LatchReaderEnable(true, writeOnGet: true);

        bool dmcGetSeen = false;
        int oamPuts = 0;
        int remainingOamPuts = 256 - startOffset;
        for (int cycle = 0; cycle < 20 && (!dmcGetSeen || oamPuts < remainingOamPuts); cycle++)
        {
            if (board.Cpu.ExternalAddress == 0xC000)
            {
                Assert.IsFalse(dmcGetSeen);
                Assert.AreEqual(dmcBeforeFinalOamPut, oamPuts < remainingOamPuts);
                dmcGetSeen = true;
            }
            if (board.Cpu.ExternalAddress == 0x2004 && !board.Cpu.ExternalRead)
                oamPuts++;
            CloseCycle(board);
        }

        Assert.IsTrue(dmcGetSeen);
        Assert.AreEqual(remainingOamPuts, oamPuts);
        Assert.AreEqual(0x8005, board.Cpu.ExternalAddress);
        Assert.AreEqual(dmcBeforeFinalOamPut, board.Cpu.DmaGetCycle);
        Assert.AreEqual(ExpectedOamByte(255), board.Ppu.ReadPhysicalOam(255));
        CloseCycle(board);
        Assert.AreEqual(0x8006, board.Cpu.ExternalAddress);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ResetDiscardsBufferedOamByteUnlessThePutAlreadyCloses(bool resetAtClosingPut)
    {
        Motherboard board = CreateBoard([0xA9, 0x82, 0x8D, 0x14, 0x40, 0xEA]);
        FindAtDataPhase(board, 0x8200, read: true);
        if (resetAtClosingPut)
            CloseCycle(board);
        board.Reset.RequestWarmReset();
        CloseCycle(board);
        Assert.IsFalse(board.Reset.Released || board.Cpu.M2High);
        Assert.AreEqual(resetAtClosingPut ? (byte)0x5A : (byte)0, board.Ppu.ReadPhysicalOam(0));
        CloseCycle(board);
        Assert.IsTrue(board.Reset.Released);
        Assert.IsFalse(board.Cpu.M2High);
        Assert.AreNotEqual(0x2004, board.Cpu.ExternalAddress);
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public void AbortedReloadOnlyHoldsAReadOnItsSingleHaltOpportunity(bool attemptFallsOnWrite, bool explicitStop)
    {
        byte opcode = attemptFallsOnWrite ? (byte)0x8D : (byte)0xAD; // STA/LDA $0010
        Motherboard board = CreateBoard([opcode, 0x10, 0x00, 0xEA]);
        CloseCycle(board);
        board.Cpu.Core.PrepareOpcodeFetchAt(0x8000);
        board.Cpu.DriveCpuBusPins();
        board.SettleCpuMemoryPins();

        var dmc = board.Cpu.Apu.Dmc;
        dmc.LatchRateControl(0x0F);
        if (explicitStop)
            dmc.LatchSampleLength(1);
        dmc.LatchReaderEnable(true, writeOnGet: true);
        if (explicitStop)
            dmc.LatchFetchedByte(0xFF);
        int boundariesToEmptyBuffer = explicitStop ? 2 : 3;
        for (int elapsed = 0; elapsed < 428 + 7 * 54 - boundariesToEmptyBuffer; elapsed++)
            dmc.ClockCpuBoundary();
        if (explicitStop)
            dmc.LatchReaderEnable(false, writeOnGet: true);
        CloseCycle(board);
        if (!explicitStop)
            dmc.LatchFetchedByte(0xFF);
        CloseCycle(board);
        CloseCycle(board);
        Assert.AreEqual(0x0010, board.Cpu.ExternalAddress);
        Assert.AreEqual(!attemptFallsOnWrite, board.Cpu.ExternalRead);

        CloseCycle(board);
        Assert.AreEqual(attemptFallsOnWrite ? 0x8003 : 0x0010, board.Cpu.ExternalAddress);
        CloseCycle(board);
        Assert.AreEqual(attemptFallsOnWrite ? 0x8004 : 0x8003, board.Cpu.ExternalAddress);
        Assert.IsTrue(dmc.BufferEmpty);
    }

    [TestMethod]
    public void StopAfterASuccessfulHaltLeavesThePhysicalGetAndDiscardsTheByte()
    {
        Motherboard board = CreateBoard([0xAD, 0x10, 0x00, 0xEA]); // LDA $0010
        CloseCycle(board);
        board.Cpu.Core.PrepareOpcodeFetchAt(0x8000);
        board.Cpu.DriveCpuBusPins();
        board.SettleCpuMemoryPins();

        var dmc = board.Cpu.Apu.Dmc;
        dmc.LatchRateControl(0x0F);
        dmc.LatchSampleLength(1);
        dmc.LatchReaderEnable(true, writeOnGet: true);
        dmc.LatchFetchedByte(0xFF);
        for (int elapsed = 0; elapsed < 428 + 7 * 54 - 2; elapsed++)
            dmc.ClockCpuBoundary();
        CloseCycle(board);
        CloseCycle(board);
        // Seed the delayed stop one GET before the qualified halt.
        dmc.LatchReaderEnable(false, writeOnGet: true);
        CloseCycle(board);
        Assert.AreEqual(0x0010, board.Cpu.ExternalAddress);
        CloseCycle(board);
        CloseCycle(board);
        Assert.AreEqual(0, dmc.BytesRemaining);
        Assert.AreEqual(0x0010, board.Cpu.ExternalAddress);
        CloseCycle(board);
        Assert.AreEqual(0xC001, board.Cpu.ExternalAddress);
        CloseCycle(board);
        Assert.IsTrue(dmc.BufferEmpty);
        Assert.AreEqual(0x0010, board.Cpu.ExternalAddress);
        CloseCycle(board);
        Assert.AreEqual(0x8003, board.Cpu.ExternalAddress);
    }

    [TestMethod]
    [DataRow(0x15)]
    [DataRow(0x16)]
    [DataRow(0x17)]
    public void DmcDuringAControllerReadUsesSeparateExternalAndInternalAddressPaths(int lowAddress)
    {
        Motherboard board = CreateBoard([0xAD, 0x16, 0x40, 0xEA], (byte)lowAddress);
        CloseCycle(board);
        // A three-cycle address fetch from GET reaches the port on PUT.
        Assert.IsTrue(board.Cpu.DmaGetCycle);
        board.Cpu.Core.PrepareOpcodeFetchAt(0x8000);
        board.Cpu.DriveCpuBusPins();
        board.SettleCpuMemoryPins();

        var dmc = board.Cpu.Apu.Dmc;
        dmc.LatchRateControl(0x0F);
        dmc.LatchSampleLength(2);
        dmc.LatchReaderEnable(true, writeOnGet: true);
        for (int byteIndex = 0; byteIndex < lowAddress; byteIndex++)
            dmc.LatchFetchedByte(0);
        for (int elapsed = 0; elapsed < 428 + 7 * 54 - 3; elapsed++)
            dmc.ClockCpuBoundary();

        CloseCycle(board);
        CloseCycle(board);
        CloseCycle(board);
        Assert.AreEqual(0x4016, board.Cpu.ExternalAddress);
        Assert.AreEqual(1, board.Cpu.ControllerReadPort);
        CloseCycle(board); // DMC dummy read.
        CloseCycle(board); // Held PUT aligns the sample get.
        Assert.AreEqual(1, board.Cpu.ControllerReadPort);
        CloseCycle(board);
        Assert.AreEqual(0xC000 | lowAddress, board.Cpu.ExternalAddress);
        Assert.AreEqual(lowAddress - 0x15, board.Cpu.ControllerReadPort);
        AdvanceToDataPhase(board);
        if (lowAddress == 0x15)
        {
            board.Cpu.Apu.Status.AssertFrameInterrupt(inhibited: false);
            Assert.AreEqual(0xBF, board.CpuData.Value);
            CloseCycle(board);
            Assert.IsFalse(board.Cpu.Apu.Status.FrameInterruptRequested);
        }
        else
        {
            Assert.AreEqual(0xA0, board.CpuData.Value);
            Assert.AreEqual(0x1F, board.CpuData.ConflictMask);
            Assert.AreEqual(0xFF, board.CpuData.KnownMask);
        }
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    public void DmcControllerOverlapExposesTheResumedCpuReadAndTheFirstOutputBit(int romD0)
    {
        // The held read is open bus. The DMC address alone selects the controller.
        Motherboard board = CreateBoard([0xAD, 0x00, 0x40, 0x4C, 0x03, 0x80], 0x16, (byte)romD0);
        CloseCycle(board);
        Assert.IsTrue(board.Cpu.DmaGetCycle);
        board.Controller1!.PressedButtons = ControllerButtons.A;
        board.SettleCpuMemoryPins(controllerLoad: true);
        board.Cpu.Core.PrepareOpcodeFetchAt(0x8000);
        board.Cpu.DriveCpuBusPins();
        board.SettleCpuMemoryPins();
        Assert.AreEqual((byte)0, board.Cpu.ControllerOutputs);

        var dmc = board.Cpu.Apu.Dmc;
        dmc.LatchRateControl(0x0F);
        dmc.LatchSampleLength(2);
        dmc.LatchReaderEnable(true, writeOnGet: true);
        for (int byteIndex = 0; byteIndex < 0x16; byteIndex++)
            dmc.LatchFetchedByte(0);
        for (int cycle = 0; cycle < 428 + 7 * 54 - 3; cycle++)
            dmc.ClockCpuBoundary();
        dmc.LatchDirectLevel(64);

        for (int cycle = 0; cycle < 6; cycle++)
            CloseCycle(board);
        Assert.AreEqual(0x4000, board.Cpu.Core.BusAddress);
        Assert.AreEqual(0x4016, board.Cpu.InternalReadAddress);
        Assert.AreEqual(0xC016, board.Cpu.ExternalAddress);
        AdvanceToDataPhase(board);
        Assert.AreEqual(1, board.Cpu.ControllerReadPort);
        Assert.AreEqual(0xFF, board.CpuData.DrivenMask);
        Assert.AreEqual(1 ^ romD0, board.CpuData.ConflictMask);
        byte overlapValue = board.CpuData.Value;

        CloseCycle(board);
        Assert.IsFalse(dmc.BufferEmpty);
        Assert.AreEqual(0, board.Cpu.ControllerReadPort);
        Assert.AreEqual(0x4000, board.Cpu.ExternalAddress);
        Assert.AreEqual(0, board.CpuData.DrivenMask);
        byte retainedValue = board.CpuData.Value;
        CloseCycle(board);
        byte resumedCpuValue = board.Cpu.Core.A;
        Assert.AreEqual(retainedValue, resumedCpuValue);

        // Observe the DAC just before and after the captured byte's first bit.
        // The previous byte was zero, so the two bit values give distinct deltas.
        for (int cycle = 0; cycle < 8 * 54 && !dmc.BufferEmpty; cycle++)
            CloseCycle(board);
        Assert.IsTrue(dmc.BufferEmpty);
        Assert.AreEqual(8, dmc.BitsRemaining);
        byte levelBeforeBit = dmc.DigitalLevel;
        for (int cycle = 0; cycle < 54; cycle++)
            CloseCycle(board);
        Assert.AreEqual(7, dmc.BitsRemaining);
        int firstBitDelta = dmc.DigitalLevel - levelBeforeBit;
        Assert.AreEqual(1, resumedCpuValue);
        Assert.AreEqual(romD0 == 1 ? 2 : -2, firstBitDelta);
        TestContext.WriteLine(
            $"ROM D0 {romD0}, controller D0 1, overlap ${overlapValue:X2}, resumed CPU ${resumedCpuValue:X2}, DMC first-bit delta {firstBitDelta}.");
    }

    [TestMethod]
    [DataRow(0x00)]
    [DataRow(0x20)]
    public void WramOamDmaWithHeldApuReadExposesStatusBitFiveAndControllerContention(int wramStatusBitFive)
    {
        Motherboard board = CreateBoard(
        [
            0xA9, 0x04, 0x8D, 0x15, 0x40,               // Enable triangle length.
            0xA9, 0x18, 0x8D, 0x0B, 0x40,               // Load triangle length.
            0xA9, (byte)wramStatusBitFive, 0x8D, 0x15, 0x02, // Seed WRAM $0215.
            0xA9, 0xFF, 0x8D, 0x16, 0x02,               // Seed WRAM $0216.
            0xA9, 0x02, 0x8D, 0x14, 0x40, 0xEA          // Start page 2 OAM DMA.
        ]);
        FindAtDataPhase(board, 0x4014, read: false);
        CloseCycle(board);
        Assert.IsTrue(board.Cpu.CoreReadHeld);
        // Arrange the halted read in the APU region before any OAM source cycle.
        board.Cpu.Core.PrepareOpcodeFetchAt(0x4000);
        board.Cpu.DriveCpuBusPins();
        board.SettleCpuMemoryPins();

        FindAtDataPhase(board, 0x0215, read: true);
        Assert.AreEqual(0x4015, board.Cpu.InternalReadAddress);
        Assert.AreEqual(0, board.Cpu.InternalRetainedData & 0x20);
        Assert.AreEqual(wramStatusBitFive, board.CpuData.Value & 0x20);
        Assert.AreEqual(0xFF, board.CpuData.DrivenMask);
        Assert.AreEqual(0, board.Cpu.ControllerReadPort);
        CloseCycle(board);
        Assert.IsTrue(board.Cpu.OamDmaWriting);
        CloseCycle(board);
        byte transferredStatus = board.Ppu.ReadPhysicalOam(0x15);
        Assert.AreEqual(0x04 | wramStatusBitFive, transferredStatus);

        AdvanceToDataPhase(board);
        Assert.AreEqual(0x0216, board.Cpu.ExternalAddress);
        Assert.AreEqual(0x4016, board.Cpu.InternalReadAddress);
        Assert.AreEqual(1, board.Cpu.ControllerReadPort);
        Assert.AreEqual(0xFF, board.CpuData.DrivenMask);
        Assert.AreEqual(0x1F, board.CpuData.ConflictMask);
        Assert.AreEqual(0xFF, board.CpuData.KnownMask);
        Assert.AreEqual(0xE0, board.CpuData.Value);
        CloseCycle(board);
        Assert.AreEqual(0, board.Cpu.ControllerReadPort);
        Assert.IsTrue(board.Cpu.OamDmaWriting);
        CloseCycle(board);
        Assert.AreEqual(0xE0, board.Ppu.ReadPhysicalOam(0x16));
        TestContext.WriteLine($"WRAM D5 ${wramStatusBitFive:X2}, OAM status ${transferredStatus:X2}, $0216 conflict mask $1F.");
    }

    private static Motherboard CreateBoard(byte[] instructions, byte? sampleOffset = null, byte sampleData = 0xBF)
    {
        byte[] program = new byte[16384];
        Array.Fill(program, (byte)0xEA);
        instructions.CopyTo(program, 0);
        if (sampleOffset is byte offsetInPage)
            program[offsetInPage] = sampleData;
        for (int offset = 0; offset < 256; offset++)
            program[0x0200 + offset] = (byte)(offset ^ 0x5A);
        program[0x3FFC] = 0x00;
        program[0x3FFD] = 0x80;
        var cartridge = NromCartridge.Create(NromVariant.Nrom128, NametableMirroring.Horizontal, program, new byte[8192]);
        return new Motherboard(cartridge);
    }

    private static byte ExpectedOamByte(int offset, int initialOamAddress = 0) =>
        (byte)((offset ^ 0x5A) & (((initialOamAddress + offset) & 3) == 2 ? 0xE3 : 0xFF));

    private static void FindAtDataPhase(Motherboard board, ushort address, bool read)
    {
        for (int edge = 0; edge < 24000; edge++)
        {
            board.StepClockEdge();
            if (board.Cpu.ExternalAddress == address && board.Cpu.ExternalRead == read && board.Cpu.CpuCyclePhase == 12)
                return;
        }
        Assert.Fail($"CPU bus did not reach ${address:X4} ({(read ? "read" : "write")}).");
    }

    private static void AdvanceToDataPhase(Motherboard board)
    {
        while (board.Cpu.CpuCyclePhase != 12)
            board.StepClockEdge();
    }

    private static void CloseCycle(Motherboard board)
    {
        do
        {
            board.StepClockEdge();
        }
        while (!board.Cpu.CpuCycleBoundary);
    }
}
