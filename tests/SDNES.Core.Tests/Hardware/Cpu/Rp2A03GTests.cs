using Microsoft.VisualStudio.TestTools.UnitTesting;
using SDNES.Cartridges;
using SDNES.Hardware;

namespace SDNES.Tests.Hardware.Cpu;

[TestClass]
public sealed class Rp2A03GTests
{
    [TestMethod]
    public void ColdReleaseReturnsM2DriveAndStartsSevenResetReads()
    {
        var console = new CpuBoardFixture(0xEA);
        var resetReads = new List<ushort>();

        for (int edge = 1; edge <= 192; edge++)
        {
            console.AdvanceClockBy();
            Motherboard board = console.Board;
            Assert.AreEqual(edge >= 24, board.Reset.Released, $"Edge {edge}");
            Assert.AreEqual(edge >= 24 && edge % 24 >= 9, board.Cpu.M2High, $"Edge {edge}");
            if (edge > 24 && edge % 24 == 9)
            {
                Assert.IsTrue(board.Cpu.ExternalRead);
                resetReads.Add(board.Cpu.ExternalAddress);
            }
        }

        ushort[] expectedReads = [0x0000, 0x0000, 0x0100, 0x01FF, 0x01FE, 0xFFFC, 0xFFFD];
        CollectionAssert.AreEqual(expectedReads, resetReads);
        Assert.AreEqual((ushort)0x8000, console.Board.Cpu.ExternalAddress);
        Assert.AreEqual((byte)0xFD, console.Board.Cpu.Core.StackPointer);
    }

    [TestMethod]
    public void CpuWriteDriveFollowsM2RiseAndCompletesThroughTheWramPins()
    {
        var console = new CpuBoardFixture(0xA9, 0x96, 0x85, 0x10, 0xE6, 0x10);
        var risingWriteWindows = 0;
        var publishedWriteBytes = new List<byte>();

        while (console.Board.MasterTransition < 432)
        {
            console.AdvanceClockBy();
            Motherboard board = console.Board;
            if (board.Cpu.ExternalAddress != 0x0010 || board.Cpu.ExternalRead)
                continue;

            int phase = board.Cpu.CpuCyclePhase;
            Assert.AreEqual(phase >= 9, board.Cpu.M2High, $"M2 at phase {phase}");
            Assert.AreEqual(phase >= 12 ? byte.MaxValue : (byte)0, board.CpuData.DrivenMask, $"Drive at phase {phase}");
            if (phase > 12)
                Assert.AreEqual(publishedWriteBytes[^1], board.CpuData.Value, $"Held write byte at phase {phase}");

            if (phase == 9)
            {
                risingWriteWindows++;
            }
            else if (phase == 12)
            {
                publishedWriteBytes.Add(board.CpuData.Value);
            }
        }

        Assert.AreEqual(3, risingWriteWindows);
        byte[] expected = [0x96, 0x96, 0x97];
        CollectionAssert.AreEqual(expected, publishedWriteBytes);
        Assert.AreEqual((byte)0x97, console.Board.Wram.ReadPhysicalByte(0x0010));
    }

    [TestMethod]
    public void ApuStatusUsesInternalBitFiveAndLeavesExternalDataUnchanged()
    {
        var console = new CpuBoardFixture(0xAD, 0x15, 0x40, 0xEA);
        Motherboard board = console.Board;
        var externalFixtureDriver = board.CpuData.ConnectDriver();
        while (board.MasterTransition < 273)
            console.AdvanceClockBy();

        Assert.AreEqual((ushort)0x4015, board.Cpu.ExternalAddress);
        Assert.IsTrue(board.Cpu.ExternalRead);
        board.Cpu.Apu.Status.AssertFrameInterrupt(inhibited: false);

        // Emulate a distinct retained external value while the CPU
        // is disconnected from these data lines by its status decode.
        externalFixtureDriver.Drive(0x20);
        board.CpuData.Resolve();
        board.CpuData.RetainCompletedTransfer();
        externalFixtureDriver.Drive(0x5A);
        board.CpuData.Resolve();

        while (board.MasterTransition < 288)
            console.AdvanceClockBy();

        Assert.AreEqual((byte)0x40, board.Cpu.Core.A);
        externalFixtureDriver.Release();
        board.CpuData.Resolve();
        Assert.AreEqual((byte)0x20, board.CpuData.Value);
        Assert.IsFalse(board.Cpu.Apu.Status.FrameInterruptRequested);
    }

    private sealed class CpuBoardFixture
    {
        public Motherboard Board { get; }

        public CpuBoardFixture(params byte[] instructions)
        {
            byte[] program = new byte[32768];
            instructions.CopyTo(program, 0);
            program[0x7FFC] = 0x00;
            program[0x7FFD] = 0x80;
            var cartridge = NromCartridge.Create(
                NromVariant.Nrom256, NametableMirroring.Horizontal, program, new byte[8192]);
            Board = new Motherboard(cartridge);
        }

        public void AdvanceClockBy() => Board.AdvanceClockBy();
    }
}
