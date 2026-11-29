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

        board.SettleCpuMemoryPins(controllerLoad: true);
        Assert.AreEqual((byte)0xA1, ReadPort(board, board.ControllerRead1N, controllerLoad: true));
        Assert.AreEqual((byte)0xA1, ReadPort(board, board.ControllerRead1N, controllerLoad: true));
        board.SettleCpuMemoryPins();
        board.Controller1.PressedButtons = ControllerButtons.None;

        var serialBits = new List<int>();
        for (int read = 0; read < 10; read++)
            serialBits.Add(ReadPort(board, board.ControllerRead1N) & 1);
        int[] expected = [1, 0, 0, 0, 0, 0, 0, 1, 1, 1];
        CollectionAssert.AreEqual(expected, serialBits);
        Assert.AreEqual((byte)0xA0, ReadPort(board, board.ControllerRead2N));
        Assert.AreEqual((byte)0xA1, ReadPort(board, board.ControllerRead2N));
    }

    [TestMethod]
    public void ContiguousReadSelectDoesNotShiftAnAdditionalControllerBit()
    {
        var board = new Motherboard();
        board.Controller1!.PressedButtons = ControllerButtons.A;
        board.SettleCpuMemoryPins(controllerLoad: true);
        board.SettleCpuMemoryPins();

        board.ControllerRead1N.Value = false;
        for (int evaluation = 0; evaluation < 4; evaluation++)
        {
            board.SettleCpuMemoryPins();
            Assert.AreEqual((byte)1, board.CpuData.Value);
        }
        board.ControllerRead1N.Value = true;
        board.SettleCpuMemoryPins();
        Assert.AreEqual((byte)0, ReadPort(board, board.ControllerRead1N));
    }

    [TestMethod]
    public void AbsentPadUsesPullsAndKeepsTheExternalUpperBits()
    {
        var board = new Motherboard(controller1Connected: false);
        SeedCpuBus(board.CpuData);
        board.ControllerRead1N.Value = false;
        board.SettleCpuMemoryPins();

        Assert.AreEqual((byte)0xA0, board.CpuData.Value);
        Assert.AreEqual((byte)0x1F, board.CpuData.DrivenMask);
        Assert.AreEqual(byte.MaxValue, board.CpuData.KnownMask);
        Assert.IsNull(board.Controller1);

        board.ControllerRead1N.Value = true;
        board.SettleCpuMemoryPins();
        Assert.AreEqual((byte)0xA0, board.CpuData.Value);
        Assert.AreEqual((byte)0, board.CpuData.DrivenMask);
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
            board.StepClockEdge();
            if (board.CpuAddress.Value == 0x4016 && !board.CpuRead.Value && board.Cpu.CpuCyclePhase == 12)
                break;
        }
        Assert.AreEqual((ushort)0x4016, board.CpuAddress.Value);
        Assert.AreEqual((byte)0, board.Cpu.ControllerOutputs);
        bool writeOnGet = board.Cpu.DmaGetCycle;
        Assert.AreEqual(!addThreeCycleInstruction, writeOnGet);
        for (int edge = 0; edge < 12; edge++)
            board.StepClockEdge();

        Assert.AreEqual(writeOnGet ? (byte)7 : (byte)0, board.Cpu.ControllerOutputs);
        if (!writeOnGet)
        {
            for (int edge = 0; edge < 24; edge++)
                board.StepClockEdge();
        }
        Assert.AreEqual((byte)7, board.Cpu.ControllerOutputs);
        Assert.IsFalse(board.Cpu.DmaGetCycle);

        board.Controller1!.PressedButtons = ControllerButtons.A;
        board.Controller2!.PressedButtons = ControllerButtons.Right;
        board.StepClockEdge();
        // The parallel load remains live before the next CPU strobe.
        Assert.AreEqual(1, board.Cpu.CpuCyclePhase);
        Assert.AreEqual((byte)0xFE, board.Controller1.ShiftRegister);
        Assert.AreEqual((byte)0x7F, board.Controller2.ShiftRegister);

        board.Reset.RequestWarmReset();
        while (!board.Cpu.CpuCycleBoundary)
            board.StepClockEdge();
        Assert.IsFalse(board.Reset.ResetN.Value);
        Assert.AreEqual((byte)7, board.Cpu.ControllerOutputs);
        for (int edge = 0; edge < 24; edge++)
            board.StepClockEdge();
        Assert.IsTrue(board.Reset.ResetN.Value);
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

    private static byte ReadPort(Motherboard board, Signal readEnableN, bool controllerLoad = false)
    {
        readEnableN.Value = false;
        board.SettleCpuMemoryPins(controllerLoad);
        byte sample = board.CpuData.Value;
        readEnableN.Value = true;
        board.SettleCpuMemoryPins(controllerLoad);
        return sample;
    }
}
