using Microsoft.VisualStudio.TestTools.UnitTesting;
using SDNES.Cartridges;
using SDNES.Hardware;

namespace SDNES.Tests.Hardware;

[TestClass]
public sealed class ControllerTests
{
    [TestMethod]
    public void StandardPadLatchesAndShiftsOneBitForEachRisingClock()
    {
        var board = new Motherboard();
        board.Controller1!.PressedButtons = ControllerButtons.A | ControllerButtons.Right;
        board.Controller2!.PressedButtons = ControllerButtons.B;
        SeedCpuBus(board.CpuData);

        SettlePorts(board, 0, parallelLoad: true);
        Assert.AreEqual((byte)0xA1, ReadPort(board, 1, parallelLoad: true));
        Assert.AreEqual((byte)0xA1, ReadPort(board, 1, parallelLoad: true));
        SettlePorts(board, 0);
        board.Controller1.PressedButtons = ControllerButtons.None;

        var serialBits = new List<int>();
        for (int read = 0; read < 10; read++)
            serialBits.Add(ReadPort(board, 1) & 1);
        int[] expected = [1, 0, 0, 0, 0, 0, 0, 1, 1, 1];
        CollectionAssert.AreEqual(expected, serialBits);
        Assert.AreEqual((byte)0xA0, ReadPort(board, 2));
        Assert.AreEqual((byte)0xA1, ReadPort(board, 2));
    }

    [TestMethod]
    public void ContiguousReadSelectDoesNotShiftAnAdditionalControllerBit()
    {
        var board = new Motherboard();
        board.Controller1!.PressedButtons = ControllerButtons.A;
        SettlePorts(board, 0, parallelLoad: true);
        SettlePorts(board, 0);

        for (int evaluation = 0; evaluation < 4; evaluation++)
        {
            SettlePorts(board, 1);
            Assert.AreEqual((byte)1, board.CpuData.Value);
        }
        SettlePorts(board, 0);
        Assert.AreEqual((byte)0, ReadPort(board, 1));
    }

    [TestMethod]
    public void AbsentPadUsesPullsAndKeepsTheExternalUpperBits()
    {
        var board = new Motherboard(controller1Connected: false);
        SeedCpuBus(board.CpuData);
        SettlePorts(board, 1);

        Assert.AreEqual((byte)0xA0, board.CpuData.Value);
        Assert.AreEqual((byte)0x1F, board.CpuData.DrivenMask);
        Assert.AreEqual(byte.MaxValue, board.CpuData.KnownMask);
        Assert.IsNull(board.Controller1);

        SettlePorts(board, 0);
        Assert.AreEqual((byte)0xA0, board.CpuData.Value);
        Assert.AreEqual((byte)0, board.CpuData.DrivenMask);
    }

    [TestMethod]
    public void HeldParallelLoadRefreshesTheSelectedPortBetweenCpuStrobes()
    {
        byte[] program = new byte[16384];
        byte[] instructions = [0xA9, 0x01, 0x8D, 0x16, 0x40, 0xAD, 0x16, 0x40];
        instructions.CopyTo(program, 0);
        program[0x3FFD] = 0x80;
        var cartridge = NromCartridge.Create(
            NromVariant.Nrom128, NametableMirroring.Horizontal, program, new byte[8192]);
        var board = new Motherboard(cartridge);

        while (board.MasterTransition < 480 && board.Cpu.ControllerReadPort != 1)
            board.AdvanceClockBy();

        Assert.AreEqual(1, board.Cpu.ControllerReadPort);
        Assert.AreEqual(0, board.Cpu.CpuCyclePhase);
        Assert.AreEqual((byte)1, board.Cpu.ControllerOutputs);
        Assert.AreEqual(0, board.CpuData.Value & 1);

        board.Controller1!.PressedButtons = ControllerButtons.A;
        board.AdvanceClockBy();

        Assert.AreEqual(1, board.Cpu.CpuCyclePhase);
        Assert.AreEqual(1, board.CpuData.Value & 1);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void CpuPublishesQueuedControllerOutputsOnPutBoundary(bool addThreeCycleInstruction)
    {
        byte[] program = new byte[16384];
        byte[] instructions = addThreeCycleInstruction
            ? [0xA5, 0x00, 0xA9, 0x07, 0x8D, 0x16, 0x40, 0xEA]
            : [0xA9, 0x07, 0x8D, 0x16, 0x40, 0xEA];
        instructions.CopyTo(program, 0);
        program[0x3FFD] = 0x80;
        var cartridge = NromCartridge.Create(
            NromVariant.Nrom128, NametableMirroring.Horizontal, program, new byte[8192]);
        var board = new Motherboard(cartridge);

        while (board.MasterTransition < 480)
        {
            board.AdvanceClockBy();
            if (board.Cpu.ExternalAddress == 0x4016 && !board.Cpu.ExternalRead && board.Cpu.CpuCyclePhase == 12)
                break;
        }
        Assert.AreEqual((ushort)0x4016, board.Cpu.ExternalAddress);
        Assert.AreEqual((byte)0, board.Cpu.ControllerOutputs);
        bool writeOnGet = board.Cpu.DmaGetCycle;
        Assert.AreEqual(!addThreeCycleInstruction, writeOnGet);
        for (int edge = 0; edge < 12; edge++)
            board.AdvanceClockBy();

        Assert.AreEqual(writeOnGet ? (byte)7 : (byte)0, board.Cpu.ControllerOutputs);
        if (!writeOnGet)
        {
            for (int edge = 0; edge < 24; edge++)
                board.AdvanceClockBy();
        }
        Assert.AreEqual((byte)7, board.Cpu.ControllerOutputs);
        Assert.IsFalse(board.Cpu.DmaGetCycle);

        board.Controller1!.PressedButtons = ControllerButtons.A;
        board.Controller2!.PressedButtons = ControllerButtons.Right;
        board.AdvanceClockBy();
        // The parallel load remains live before the next CPU strobe.
        Assert.AreEqual(1, board.Cpu.CpuCyclePhase);
        Assert.AreEqual((byte)0xFE, board.Controller1.ShiftRegister);
        Assert.AreEqual((byte)0x7F, board.Controller2.ShiftRegister);

        board.Reset.RequestWarmReset();
        while (!board.Cpu.CpuCycleBoundary)
            board.AdvanceClockBy();
        Assert.IsFalse(board.Reset.Released);
        Assert.AreEqual((byte)7, board.Cpu.ControllerOutputs);
        for (int edge = 0; edge < 24; edge++)
            board.AdvanceClockBy();
        Assert.IsTrue(board.Reset.Released);
        Assert.AreEqual((byte)7, board.Cpu.ControllerOutputs);
    }

    private static void SeedCpuBus(DataBus8 bus)
    {
        DataBusDriver source = bus.ConnectDriver();
        source.Drive(0xA0);
        bus.Resolve();
        bus.RetainCompletedTransfer();
        source.Release();
        bus.Resolve();
    }

    private static byte ReadPort(Motherboard board, int port, bool parallelLoad = false)
    {
        SettlePorts(board, port, parallelLoad);
        byte sample = board.CpuData.Value;
        SettlePorts(board, 0, parallelLoad);
        return sample;
    }

    private static void SettlePorts(Motherboard board, int port, bool parallelLoad = false)
    {
        board.SettleControllerPorts(port, parallelLoad);
        board.CpuData.Resolve();
    }
}
