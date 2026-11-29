using Microsoft.VisualStudio.TestTools.UnitTesting;
using SDNES.Cartridges;
using SDNES.Hardware;

namespace SDNES.Tests.Hardware;

[TestClass]
public sealed class NromBoardTests
{
    [TestMethod]
    public void ProgramMemoryKeepsItsImageAndReleasesTheBusWhenDeselected()
    {
        byte[] prg = new byte[16384];
        prg[0x10] = 0xA5;
        var cartridge = NromCartridge.Create(NromVariant.Nrom128, NametableMirroring.Horizontal, prg, new byte[8192]);
        prg[0x10] = 0;
        var board = new Motherboard(cartridge);
        board.CpuAddress.Value = 0xC010;
        board.M2.Value = board.M2Driven.Value = board.CpuBusValid.Value = true;
        board.SettleCpuMemoryPins();

        Assert.AreEqual((byte)0xA5, board.Cartridge!.ReadProgramByte(0x10));
        Assert.AreEqual((byte)0xA5, board.CpuData.Value);
        Assert.AreEqual(byte.MaxValue, board.CpuData.DrivenMask);

        board.M2.Value = false;
        board.SettleCpuMemoryPins();
        Assert.AreEqual((byte)0, board.CpuData.DrivenMask);
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void ProgramCharacterAndNametablePinsFollowAllFourNromWirings(bool largePrg, bool vertical)
    {
        byte[] prg = new byte[largePrg ? 32768 : 16384];
        byte[] chr = new byte[8192];
        prg[0] = 0xA5;
        if (largePrg)
            prg[16384] = 0x3C;
        chr[8191] = 0x96;
        var cartridge = NromCartridge.Create(
            largePrg ? NromVariant.Nrom256 : NromVariant.Nrom128,
            vertical ? NametableMirroring.Vertical : NametableMirroring.Horizontal, prg, chr);
        var board = new Motherboard(cartridge);
        board.M2.Value = board.M2Driven.Value = board.CpuBusValid.Value = true;
        board.CpuAddress.Value = 0x8000;
        board.SettleCpuMemoryPins();
        Assert.AreEqual((byte)0xA5, board.CpuData.Value);
        board.CpuAddress.Value = 0xC000;
        board.SettleCpuMemoryPins();
        Assert.AreEqual(largePrg ? (byte)0x3C : (byte)0xA5, board.CpuData.Value);

        DataBusDriver ppu = board.PpuAddressData.ConnectDriver();
        board.PpuAle.Value = true;
        board.PpuUpperAddress.Value = 0x1F00;
        ppu.Drive(0xFF);
        board.SettlePpuMemoryPins();
        board.PpuAle.Value = false;
        board.PpuReadN.Value = false;
        ppu.Release();
        board.SettlePpuMemoryPins();
        Assert.AreEqual((byte)0x96, board.PpuAddressData.Value);
        Assert.AreEqual(byte.MaxValue, board.PpuAddressData.DrivenMask);
        Assert.IsTrue(board.CiramChipEnableN.Value);

        board.PpuReadN.Value = true;
        board.SettlePpuMemoryPins();
        Assert.AreEqual((byte)0, board.PpuAddressData.DrivenMask);

        var addressLines = new List<bool>();
        foreach (ushort upperAddress in new ushort[] { 0x2000, 0x2400, 0x2800, 0x2C00 })
        {
            board.PpuUpperAddress.Value = upperAddress;
            board.SettlePpuMemoryPins();
            addressLines.Add(board.CiramA10.Value);
            Assert.IsFalse(board.CiramChipEnableN.Value);
        }

        bool[] expectedAddressLines = vertical ? [false, true, false, true] : [false, false, true, true];
        CollectionAssert.AreEqual(expectedAddressLines, addressLines);
    }

    [TestMethod]
    public void SelectedPrgWriteContendsAndLeavesTheRomUnchanged()
    {
        byte[] prg = new byte[16384];
        prg[0] = 0x3C;
        var cartridge = NromCartridge.Create(NromVariant.Nrom128, NametableMirroring.Horizontal, prg, new byte[8192]);
        var board = new Motherboard(cartridge);
        DataBusDriver cpu = board.CpuData.ConnectDriver();
        board.CpuAddress.Value = 0x8000;
        board.M2.Value = board.M2Driven.Value = board.CpuBusValid.Value = true;
        board.CpuRead.Value = false;
        cpu.Drive(0xA5);

        board.SettleCpuMemoryPins();

        Assert.AreEqual((byte)0x24, board.CpuData.Value);
        Assert.AreEqual((byte)0x99, board.CpuData.ConflictMask);
        Assert.AreEqual(byte.MaxValue, board.CpuData.KnownMask);
        Assert.AreEqual((byte)0x3C, board.Cartridge!.ReadProgramByte(0));
    }
}
