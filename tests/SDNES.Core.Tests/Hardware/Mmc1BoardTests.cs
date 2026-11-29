using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SDNES.Cartridges;
using SDNES.Hardware;
using SDNES.Presentation;

namespace SDNES.Tests.Hardware;

[TestClass]
public sealed class Mmc1BoardTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void SerialWritesUseTheFifthAddressAndSuppressFollowingD0()
    {
        var registers = new Mmc1Registers();
        registers.CloseWrite(0x8000, 1, 24);
        registers.CloseWrite(0x8000, 1, 48); // Consecutive RMW write. Only the first D0 counts.
        registers.CloseWrite(0x8000, 0, 96);
        registers.CloseWrite(0x8000, 1, 144);
        registers.CloseWrite(0x8000, 0, 192);
        Assert.AreEqual(0, registers.PrgAddress(0x8000, 131_072, fixedPrg: false));
        registers.CloseWrite(0xE000, 0, 240); // The five accepted bits encode PRG bank 5.
        Assert.AreEqual(5 * 16_384, registers.PrgAddress(0x8000, 131_072, fixedPrg: false));
        Assert.AreEqual(7 * 16_384, registers.PrgAddress(0xC000, 131_072, fixedPrg: false));
    }

    [TestMethod]
    public void D7ResetForcesFixedUpperModeEvenOnAConsecutiveCycle()
    {
        var registers = new Mmc1Registers();
        ulong edge = 0;
        Write(registers, 0x8000, 0x12, ref edge);
        Write(registers, 0xE000, 3, ref edge);
        Assert.AreEqual(2 * 16_384, registers.PrgAddress(0x8000, 131_072, fixedPrg: false));
        registers.CloseWrite(0xA000, 1, edge += 48);
        registers.CloseWrite(0xA000, 0x80, edge += 24);
        Assert.AreEqual(3 * 16_384, registers.PrgAddress(0x8000, 131_072, fixedPrg: false));
        Assert.AreEqual(7 * 16_384, registers.PrgAddress(0xC000, 131_072, fixedPrg: false));
        Assert.IsTrue(registers.CiramA10(0x2400)); // Reset preserves mirroring bits.
        Write(registers, 0xA000, 2, ref edge);
        Assert.AreEqual(2 * 4096, registers.ChrAddress(0, 16_384));
    }

    [TestMethod]
    public void SeromKeepsPrgFixedWhileChrAndCiramUseTheSerialRegisters()
    {
        var registers = new Mmc1Registers();
        ulong edge = 0;
        Write(registers, 0x8000, 0x12, ref edge);
        Write(registers, 0xA000, 3, ref edge);
        Write(registers, 0xC000, 2, ref edge);
        Write(registers, 0xE000, 7, ref edge);
        Assert.AreEqual(0, registers.PrgAddress(0x8000, 32_768, fixedPrg: true));
        Assert.AreEqual(16_384, registers.PrgAddress(0xC000, 32_768, fixedPrg: true));
        Assert.AreEqual(3 * 4096, registers.ChrAddress(0, 16_384));
        Assert.AreEqual(2 * 4096, registers.ChrAddress(0x1000, 16_384));
        Assert.IsFalse(registers.CiramA10(0x2800));
        Assert.IsTrue(registers.CiramA10(0x2400));

        Write(registers, 0x8000, 3, ref edge);
        Assert.AreEqual(2 * 4096, registers.ChrAddress(0, 16_384));
        Assert.AreEqual(3 * 4096, registers.ChrAddress(0x1000, 16_384));
        Assert.IsFalse(registers.CiramA10(0x2400));
        Assert.IsTrue(registers.CiramA10(0x2800));
        Write(registers, 0x8000, 1, ref edge);
        Assert.IsTrue(registers.CiramA10(0x2000));
        Write(registers, 0x8000, 0, ref edge);
        Assert.IsFalse(registers.CiramA10(0x2C00));
    }

    [TestMethod]
    public void SkromRamBusFollowsM2AndTheMmc1BEnableBit()
    {
        var chip = new Mmc1Cartridge(Mmc1BoardKind.Skrom, new byte[131_072], new byte[8192]);
        var cpu = new DataBus8();
        var slot = new Mmc1Board(chip);

        ulong edge = 0;
        AccessWrite(0x6000, 0x96);
        Assert.AreEqual((byte?)0x96, AccessRead(0x6000));
        for (int bit = 0; bit < 5; ++bit)
            AccessWrite(0xE000, bit == 4 ? (byte)1 : (byte)0);
        Assert.IsNull(AccessRead(0x6000));
        AccessWrite(0x6000, 0x55);
        for (int bit = 0; bit < 5; ++bit)
            AccessWrite(0xE000, 0);
        Assert.AreEqual((byte?)0x96, AccessRead(0x6000));

        void AccessWrite(ushort address, byte data)
        {
            Assert.IsNull(slot.SettleCpuPins(address, true, false, edge += 36, cpu),
                "A cartridge write leaves the CPU alone on the bus.");
            cpu.SetChipDrive(data);
            cpu.Resolve();
            slot.SettleCpuPins(address, false, false, edge += 12, cpu);
            cpu.SetChipDrive(null);
            cpu.Resolve();
        }

        byte? AccessRead(ushort address)
        {
            byte? value = slot.SettleCpuPins(address, true, true, edge += 36, cpu);
            slot.SettleCpuPins(address, false, true, edge += 12, cpu);
            return value;
        }
    }

    [TestMethod]
    public void SeromHeaderRequiresExplicitFixedPrgMetadata()
    {
        byte[] image = new byte[16 + 32_768 + 16_384];
        "NES\u001a"u8.CopyTo(image);
        image[4] = 2;
        image[5] = 2;
        image[6] = 0x10;
        Assert.ThrowsExactly<NotSupportedException>(() => CartridgeImageLoader.LoadSupported(image));
        image[7] = 0x08;
        Assert.ThrowsExactly<NotSupportedException>(() => CartridgeImageLoader.LoadSupported(image));
        image[8] = 0x50;
        Assert.AreEqual(Mmc1BoardKind.Serom, ((Mmc1Cartridge)CartridgeImageLoader.LoadSupported(image)).Board);
    }

    [TestMethod]
    [TestCategory("ExternalFixtures")]
    public void PreparedSeromTetrisBootsToACompleteNonuniformFrame()
    {
        string? path = Environment.GetEnvironmentVariable("SDNES_TETRIS_NES2");
        if (string.IsNullOrEmpty(path))
            Assert.Inconclusive("Set SDNES_TETRIS_NES2 to the owner's pinned local cartridge image.");
        byte[] image = File.ReadAllBytes(path!);
        Assert.AreEqual("DDB876C302CFD4EE19FABFF8E3EDE0B6801DED70C49980D1682A32D352953082",
            Convert.ToHexString(SHA256.HashData(image)));
        var cartridge = (Mmc1Cartridge)CartridgeImageLoader.LoadSupported(image);
        Assert.AreEqual(Mmc1BoardKind.Serom, cartridge.Board);

        using var machine = new NesMachine();
        machine.InsertCartridge(cartridge);
        machine.PowerOn();
        using var reader = machine.OpenVideoReader(32_000);
        var assembler = new VideoFrameAssembler();
        for (int elapsed = 0; elapsed < 32_000_000; elapsed += 125_000)
        {
            Assert.IsNull(machine.StepEdges(125_000).Fault);
            var video = reader.ReadAvailable();
            Assert.AreEqual(0UL, video.DroppedCount);
            foreach (DisplayFrame frame in assembler.AcceptVideoBatch(video))
            {
                if (!frame.OpaqueArgbPixels.Any(pixel => pixel != frame.OpaqueArgbPixels[0]))
                    continue;
                byte[] argb = new byte[frame.OpaqueArgbPixels.Count * 4];
                for (int pixel = 0; pixel < frame.OpaqueArgbPixels.Count; ++pixel)
                    BinaryPrimitives.WriteUInt32LittleEndian(argb.AsSpan(pixel * 4), frame.OpaqueArgbPixels[pixel]);
                string frameHash = Convert.ToHexString(SHA256.HashData(argb));
                Assert.AreEqual(11UL, frame.Frame);
                Assert.AreEqual(7_147_368UL, frame.FirstEdge);
                Assert.AreEqual(7_801_408UL, frame.LastEdge);
                Assert.AreEqual("21BDE9C0A6E17625B0D2FFFDB7EE36A31A5CD431A4FF0C00F59D7994B026F2B4", frameHash);
                TestContext.WriteLine($"Tetris SEROM frame {frame.Frame}, edges {frame.FirstEdge}–{frame.LastEdge}, " +
                    $"ARGB SHA-256 {frameHash}.");
                return;
            }
        }
        Assert.Fail("Tetris did not produce a complete nonuniform frame before the boot budget.");
    }

    private static void Write(Mmc1Registers registers, ushort address, byte value, ref ulong edge)
    {
        for (int bit = 0; bit < 5; ++bit)
            registers.CloseWrite(address, (byte)((value >> bit) & 1), edge += 48);
    }
}
