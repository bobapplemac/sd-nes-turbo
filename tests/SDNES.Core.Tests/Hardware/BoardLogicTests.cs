using Microsoft.VisualStudio.TestTools.UnitTesting;
using SDNES.Hardware;

namespace SDNES.Tests.Hardware;

[TestClass]
public sealed class BoardLogicTests
{
    [TestMethod]
    public void BoardSelectsCpuAddressRangesOnlyDuringQualifiedM2()
    {
        var board = new Motherboard();
        bool[] levels = [false, true];
        foreach (bool clockHigh in levels)
        foreach (bool clockDriven in levels)
        foreach (bool busValid in levels)
        {
            board.M2.Value = clockHigh;
            board.M2Driven.Value = clockDriven;
            board.CpuBusValid.Value = busValid;

            for (int segment = 0; segment < 8; segment++)
            {
                bool selected = clockHigh && clockDriven && busValid;
                board.CpuAddress.Value = (ushort)((segment << 13) | 0x1FFF);
                board.SettleCpuMemoryPins();

                Assert.AreEqual(!(selected && segment == 0), board.WramChipEnableN.Value);
                Assert.AreEqual(!(selected && segment == 1), board.PpuCpuChipSelectN.Value);
                Assert.AreEqual(!(selected && segment >= 4), board.CartridgeRomSelectN.Value);
            }
        }
    }

    [TestMethod]
    public void LowAddressFollowsAdWhileAleIsHighAndHoldsDuringTheDataPhase()
    {
        var board = new Motherboard();
        DataBusDriver ppu = board.PpuAddressData.ConnectDriver();
        board.PpuAle.Value = true;

        ppu.Drive(0x3C);
        board.SettlePpuMemoryPins();
        Assert.AreEqual((byte)0x3C, board.LatchedPpuLowAddress);

        ppu.Drive(0x96);
        board.SettlePpuMemoryPins();
        Assert.AreEqual((byte)0x96, board.LatchedPpuLowAddress);

        board.PpuAle.Value = false;
        ppu.Drive(0xC7);
        board.SettlePpuMemoryPins();
        Assert.AreEqual((byte)0x96, board.LatchedPpuLowAddress);
    }
}
