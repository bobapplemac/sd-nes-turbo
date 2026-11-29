using Microsoft.VisualStudio.TestTools.UnitTesting;
using SDNES.Hardware;

namespace SDNES.Tests.Hardware;

[TestClass]
public sealed class BoardLogicTests
{
    [TestMethod]
    public void BoardSelectsCpuAddressRangesOnlyDuringQualifiedM2()
    {
        foreach (int edge in new[] { 0, 24, 32, 33, 47, 48 })
        {
            var board = new Motherboard();
            for (int transition = 0; transition < edge; transition++)
                board.AdvanceClockBy();
            bool selected = edge is >= 33 and < 48;

            for (int segment = 0; segment < 8; segment++)
            {
                ushort address = (ushort)((segment << 13) | 0x1FFF);
                board.SettleCpuMemoryPins(address, read: true, board.Cpu.M2High, controllerLoad: false);

                Assert.AreEqual(selected && segment == 0, board.WramSelected);
                Assert.AreEqual(selected && segment == 1, board.PpuRegistersSelected);
                Assert.AreEqual(selected && segment >= 4, board.ProgramRomSelected);
            }
        }
    }

    [TestMethod]
    public void LowAddressFollowsAdWhileAleIsHighAndHoldsDuringTheDataPhase()
    {
        var board = new Motherboard();
        DataBusDriver ppu = board.PpuAddressData.ConnectDriver();
        ppu.Drive(0x3C);
        board.SettlePpuMemoryPins(0, new(LatchAddress: true));
        Assert.AreEqual((byte)0x3C, board.LatchedPpuLowAddress);

        ppu.Drive(0x96);
        board.SettlePpuMemoryPins(0, new(LatchAddress: true));
        Assert.AreEqual((byte)0x96, board.LatchedPpuLowAddress);

        ppu.Drive(0xC7);
        board.SettlePpuMemoryPins(0, default);
        Assert.AreEqual((byte)0x96, board.LatchedPpuLowAddress);
    }
}
