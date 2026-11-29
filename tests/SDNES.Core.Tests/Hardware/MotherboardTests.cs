using Microsoft.VisualStudio.TestTools.UnitTesting;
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
        var motherboard = new Motherboard();
        motherboard.AdvanceSharedResetAtCpuBoundary();
        DataBusDriver cpuData = motherboard.CpuData.ConnectDriver();
        DataBusDriver ppuAddressData = motherboard.PpuAddressData.ConnectDriver();

        motherboard.CpuAddress.Value = 0x0810;
        motherboard.CpuRead.Value = false;
        motherboard.CpuBusValid.Value = true;
        motherboard.M2Driven.Value = true;
        motherboard.M2.Value = true;
        cpuData.Drive(0x96);
        motherboard.SettleCpuMemoryPins();

        motherboard.PpuUpperAddress.Value = 0x2000;
        motherboard.PpuAle.Value = true;
        ppuAddressData.Drive(0x27);
        motherboard.SettlePpuMemoryPins();
        motherboard.CiramChipEnableN.Value = false;
        motherboard.PpuAle.Value = false;
        motherboard.PpuWriteN.Value = false;
        ppuAddressData.Drive(0xA5);
        motherboard.SettlePpuMemoryPins();

        motherboard.Reset.RequestWarmReset();
        // Phase 0 naturally closes the WRAM access before reset forces the other strobes idle.
        motherboard.M2.Value = false;
        cpuData.Release();
        motherboard.SettleCpuMemoryPins();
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
        var motherboard = new Motherboard();
        motherboard.AdvanceSharedResetAtCpuBoundary();
        DataBusDriver ppuAddressData = motherboard.PpuAddressData.ConnectDriver();
        motherboard.PpuUpperAddress.Value = 0x2000;
        motherboard.CiramChipEnableN.Value = false;
        motherboard.CiramA10.Value = true;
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

        Assert.AreEqual((ushort)0x2028, motherboard.PpuMemoryAddress.Value);
        Assert.AreEqual((byte)0x28, motherboard.PpuAddressData.Value);
        Assert.AreEqual((byte)0xA5, motherboard.Ciram.ReadPhysicalByte(0x0427));
        Assert.AreEqual((byte)0, motherboard.Ciram.ReadPhysicalByte(0x0428));
    }
}
