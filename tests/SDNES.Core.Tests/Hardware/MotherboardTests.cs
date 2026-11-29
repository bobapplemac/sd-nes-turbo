using Microsoft.VisualStudio.TestTools.UnitTesting;
using SDNES.Cartridges;
using SDNES.Hardware;

namespace SDNES.Tests.Hardware;

[TestClass]
public sealed class MotherboardTests
{
    [TestMethod]
    public void MasterTransitionsAreCountedAndColdResetReleasesAtFirstCpuBoundary()
    {
        var motherboard = new Motherboard();
        Signal sharedResetN = motherboard.Reset.ResetN;
        Assert.IsFalse(sharedResetN.Value);

        for (ulong edge = 1; edge <= 48; edge++)
        {
            motherboard.StepClockEdge();

            Assert.AreEqual(edge, motherboard.MasterTransition);
            Assert.AreEqual(edge >= 24, sharedResetN.Value);
        }
    }

    [TestMethod]
    public void WarmResetPreservesNaturalCpuWriteAndCancelsUnfinishedPpuWrite()
    {
        var motherboard = CreateBoardWithVerticalMirroring();
        motherboard.AdvanceSharedResetAtCpuBoundary();
        DataBusDriver cpuData = motherboard.CpuData.ConnectDriver();
        DataBusDriver ppuAddressData = motherboard.PpuAddressData.ConnectDriver();

        motherboard.CpuAddress.Value = 0x0810;
        motherboard.CpuRead.Value = false;
        cpuData.Drive(0x96);
        motherboard.SettleCpuMemoryPins(accessSelected: true, controllerLoad: false);

        motherboard.PpuUpperAddress.Value = 0x2000;
        motherboard.PpuAle.Value = true;
        ppuAddressData.Drive(0x27);
        motherboard.SettlePpuMemoryPins();
        motherboard.PpuAle.Value = false;
        motherboard.PpuWriteN.Value = false;
        ppuAddressData.Drive(0xA5);
        motherboard.SettlePpuMemoryPins();

        motherboard.Reset.RequestWarmReset();
        // Phase 0 naturally closes the WRAM access before reset forces the other strobes idle.
        cpuData.Release();
        motherboard.SettleCpuMemoryPins(accessSelected: false, controllerLoad: false);
        motherboard.AdvanceSharedResetAtCpuBoundary();

        motherboard.PpuWriteN.Value = true;
        ppuAddressData.Release();
        motherboard.SettlePpuMemoryPins();

        Assert.IsFalse(motherboard.Reset.ResetN.Value);
        Assert.IsTrue(motherboard.WramChipEnableN.Value);
        Assert.AreEqual((byte)0x96, motherboard.Wram.ReadPhysicalByte(0x0010));
        Assert.AreEqual((byte)0, motherboard.Ciram.ReadPhysicalByte(0x0027));

        motherboard.Reset.RequestWarmReset();
        motherboard.AdvanceSharedResetAtCpuBoundary();
        Assert.IsTrue(motherboard.Reset.ResetN.Value);
        Assert.AreEqual((byte)0x96, motherboard.Wram.ReadPhysicalByte(0x0010));
    }

    [TestMethod]
    public void PpuWriteClosesBeforeNextAddressReplacesSettledAd()
    {
        var motherboard = CreateBoardWithVerticalMirroring();
        motherboard.AdvanceSharedResetAtCpuBoundary();
        DataBusDriver ppuAddressData = motherboard.PpuAddressData.ConnectDriver();
        motherboard.PpuUpperAddress.Value = 0x2400;
        motherboard.PpuAle.Value = true;
        ppuAddressData.Drive(0x27);
        motherboard.SettlePpuMemoryPins();

        motherboard.PpuAle.Value = false;
        motherboard.PpuWriteN.Value = false;
        ppuAddressData.Drive(0xA5);
        motherboard.SettlePpuMemoryPins();

        motherboard.PpuWriteN.Value = true;
        motherboard.PpuAle.Value = true;
        ppuAddressData.Drive(0x28);
        motherboard.SettlePpuMemoryPins();

        Assert.AreEqual((ushort)0x2428, motherboard.PpuMemoryAddress);
        Assert.AreEqual((byte)0x28, motherboard.PpuAddressData.Value);
        Assert.AreEqual((byte)0xA5, motherboard.Ciram.ReadPhysicalByte(0x0427));
        Assert.AreEqual((byte)0, motherboard.Ciram.ReadPhysicalByte(0x0428));
    }

    private static Motherboard CreateBoardWithVerticalMirroring() => new(NromCartridge.Create(
        NromVariant.Nrom128, NametableMirroring.Vertical, new byte[16384], new byte[8192]));
}
