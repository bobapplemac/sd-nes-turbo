using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SDNES.Cartridges;
using SDNES.Hardware;
using SDNES.Presentation;

namespace SDNES.Tests.Hardware;

[TestClass]
public sealed class Mmc3BoardTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void BankModesAndMirroringSelectPhysicalAddressLines()
    {
        var mmc3 = new Mmc3Registers(false, false);
        mmc3.Write(0x8000, 6);
        mmc3.Write(0x8001, 0xC4);
        mmc3.Write(0x8002, 7);
        mmc3.Write(0x8003, 9);
        Assert.AreEqual(4 * 8192, mmc3.PrgAddress(0x8000, 262_144));
        Assert.AreEqual(9 * 8192, mmc3.PrgAddress(0xA000, 262_144));
        Assert.AreEqual(30 * 8192, mmc3.PrgAddress(0xC000, 262_144));
        Assert.AreEqual(31 * 8192, mmc3.PrgAddress(0xE000, 262_144));
        mmc3.Write(0x8000, 0x46);
        Assert.AreEqual(30 * 8192, mmc3.PrgAddress(0x8000, 262_144));
        Assert.AreEqual(4 * 8192, mmc3.PrgAddress(0xC000, 262_144));
        mmc3.Write(0x8000, 0);
        mmc3.Write(0x8001, 15);
        mmc3.Write(0x8000, 2);
        mmc3.Write(0x8001, 61);
        Assert.AreEqual(14 * 1024, mmc3.ChrAddress(0, 131_072));
        Assert.AreEqual(15 * 1024, mmc3.ChrAddress(0x0400, 131_072));
        Assert.AreEqual(61 * 1024, mmc3.ChrAddress(0x1000, 131_072));
        mmc3.Write(0x8000, 0x80);
        Assert.AreEqual(61 * 1024, mmc3.ChrAddress(0, 131_072));
        Assert.AreEqual(14 * 1024, mmc3.ChrAddress(0x1000, 131_072));
        Assert.IsTrue(mmc3.CiramA10(0x2400));
        mmc3.Write(0xA000, 1);
        Assert.IsFalse(mmc3.CiramA10(0x2400));
        Assert.IsTrue(mmc3.CiramA10(0x2800));
    }

    [TestMethod]
    public void IrqNeedsThreeM2FallsAndReloadsWhileDisabled()
    {
        var mmc3 = new Mmc3Registers(false, false);
        mmc3.Write(0xC000, 2);
        mmc3.Write(0xC001, 0);
        ClockA12(mmc3, 3); // Reload while disabled.
        mmc3.Write(0xE001, 0);
        ClockA12(mmc3, 2); // Reject a short pulse, even after a long high period.
        mmc3.M2Falling();
        mmc3.M2Falling();
        ClockA12(mmc3, 3); // Decrement to 1.
        Assert.IsTrue(mmc3.IrqN);
        ClockA12(mmc3, 3); // Decrement to 0.
        Assert.IsFalse(mmc3.IrqN);
        mmc3.Write(0xE000, 0);
        Assert.IsTrue(mmc3.IrqN);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ZeroLatchDistinguishesIrqRevisions(bool alternate)
    {
        var mmc3 = new Mmc3Registers(alternate, false);
        mmc3.Write(0xE001, 0);
        mmc3.Write(0xC001, 0);
        ClockA12(mmc3, 3);
        Assert.IsFalse(mmc3.IrqN, "An explicit reload can fire once in either revision.");
        mmc3.Write(0xE000, 0);
        mmc3.Write(0xE001, 0);
        ClockA12(mmc3, 3);
        Assert.AreEqual(alternate, mmc3.IrqN);
    }

    [TestMethod]
    public void RamProtectionDistinguishesReadOnlyAndOpenBus()
    {
        var cartridge = new Mmc3Cartridge(Mmc3BoardKind.Tkrom, false, NametableMirroring.Vertical,
            new byte[131_072], new byte[8192]);
        var data = new DataBus8();
        var board = new Mmc3Board(cartridge);
        Assert.IsNull(Read());
        Write(0xA001, 0x80);
        Write(0x6000, 0x5A);
        Assert.AreEqual((byte?)0x5A, Read());
        Write(0xA001, 0xC0);
        Write(0x6000, 0x59);
        Assert.AreEqual((byte?)0x5A, Read());
        Write(0xA001, 0);
        Assert.IsNull(Read());
        Assert.AreEqual((byte)0x5A, board.ReadPrgRamByte(0));

        void Write(ushort address, byte value)
        {
            Assert.IsNull(board.SettleCpuPins(address, m2: true, read: false, data));
            data.SetChipDrive(value);
            data.Resolve();
            board.SettleCpuPins(address, m2: false, read: false, data);
            data.SetChipDrive(null);
            data.Resolve();
        }

        byte? Read()
        {
            byte? value = board.SettleCpuPins(0x6000, m2: true, read: true, data);
            board.SettleCpuPins(0x6000, m2: false, read: true, data);
            return value;
        }
    }

    [TestMethod]
    public void HeaderRejectsAmbiguousMapperAndUnsupportedRam()
    {
        byte[] image = new byte[16 + 131_072];
        "NES"u8.CopyTo(image);
        image[4] = 8;
        image[6] = 0x40;
        Assert.ThrowsExactly<NotSupportedException>(() => CartridgeImageLoader.LoadSupported(image));
        image[7] = 0x08;
        Assert.ThrowsExactly<NotSupportedException>(() => CartridgeImageLoader.LoadSupported(image));
        image[11] = 7;
        Assert.AreEqual(Mmc3BoardKind.Tgrom, ((Mmc3Cartridge)CartridgeImageLoader.LoadSupported(image)).Board);
        image[8] = 0x40;
        Assert.IsTrue(((Mmc3Cartridge)CartridgeImageLoader.LoadSupported(image)).AlternateIrq);
        image[8] = 0x10;
        Assert.ThrowsExactly<NotSupportedException>(() => CartridgeImageLoader.LoadSupported(image));
    }

    [TestMethod]
    [TestCategory("ExternalFixtures")]
    [DataRow("1-clocking.nes", "B06D8A97F0CA672BE92C841D6AF7D1E650696E86E9CC0CF6EEB90D67A6AB499B", false)]
    [DataRow("2-details.nes", "E7AF16C764B119E60EFFB7B1CFEEC3DD8E2E657041283693CDBBEEDB4081F1E3", false)]
    [DataRow("3-A12_clocking.nes", "B375F15B9F9D372C8084B9C50928BE9E41A3AC48BE831CE82D203C18891433AD", false)]
    [DataRow("4-scanline_timing.nes", "14A220B9D1272ACC7A820AB38E9762A7CDF2D54C65E753BE87F23DFCAF1BB845", false)]
    [DataRow("5-MMC3.nes", "E0824123D60B83868DAC1189B28250F8E10376A01BE468A5A74AA59937CB32CA", false)]
    [DataRow("6-MMC3_alt.nes", "56698B6918453D161A8D4E51F66E363D6966B054939C8176C53C401A6B55269B", true)]
    public void IndependentMmc3IrqTiming(string filename, string digest, bool alternate)
    {
        string folder = FixtureFolder("SDNES_MMC3_TEST_2");
        byte[] rom = ReadPinned(Path.Combine(folder, filename), digest);
        // The archived iNES test omits the RAM metadata and uses 32 KiB PRG.
        // Repeat the four PRG banks to wire the same program onto the admitted board.
        byte[] image = new byte[16 + 131_072 + 8192];
        byte[] header = [0x4E, 0x45, 0x53, 0x1A, 8, 1, 0x41, 8, alternate ? (byte)0x40 : (byte)0, 0, 7];
        header.CopyTo(image, 0);
        for (int bank = 0; bank < 4; ++bank)
            rom.AsSpan(16, 32768).CopyTo(image.AsSpan(16 + bank * 32768));
        rom.AsSpan(16 + 32768).CopyTo(image.AsSpan(16 + 131_072));
        // The legacy test shell assumes writable SRAM and consecutive initial PRG banks.
        // A reset stub in erased ROM initializes these through the actual bus.
        byte[] setup = [
            0xA9, 0x80, 0x8D, 0x01, 0xA0,
            0xA9, 0x07, 0x8D, 0x00, 0x80,
            0xA9, 0x01, 0x8D, 0x01, 0x80,
            0x4C, rom[16 + 32768 - 4], rom[16 + 32768 - 3]
        ];
        int lastBank = 16 + 131_072 - 8192;
        Assert.IsTrue(image.AsSpan(lastBank, setup.Length).IndexOfAnyExcept((byte)0xFF) == -1);
        setup.CopyTo(image, lastBank);
        image[16 + 131_072 - 4] = 0;
        image[16 + 131_072 - 3] = 0xE0;
        var board = new Motherboard(CartridgeImageLoader.LoadSupported(image));

        for (int elapsed = 0; elapsed < 400_000_000; elapsed += 125_000)
        {
            ulong target = (ulong)elapsed + 125_000u;
            while (board.MasterTransition < target)
                board.AdvanceClockBy((int)Math.Min((ulong)board.TransitionsToNextAction, target - board.MasterTransition));
            Mmc3Board slot = board.Mmc3!;
            if (slot.ReadPrgRamByte(1) != 0xDE || slot.ReadPrgRamByte(2) != 0xB0 || slot.ReadPrgRamByte(3) != 0x61)
                continue;
            byte result = slot.ReadPrgRamByte(0);
            if (result >= 0x80)
                continue;
            byte[] bytes = Enumerable.Range(4, 2048).Select(slot.ReadPrgRamByte).TakeWhile(b => b != 0).ToArray();
            string message = Encoding.ASCII.GetString(bytes);
            TestContext.WriteLine(message);
            Assert.AreEqual((byte)0, result, message);
            return;
        }
        Mmc3Board mapper = board.Mmc3!;
        byte[] tail = Enumerable.Range(0, 512).Select(mapper.ReadPrgRamByte).ToArray();
        int end = Array.IndexOf(tail, (byte)0, 4);
        string output = Encoding.ASCII.GetString(tail, 4, (end < 0 ? tail.Length : end) - 4);
        Assert.Fail($"The fixture timed out at PC {board.Cpu.Core.ProgramCounter:X4}. " +
            $"Mailbox {Convert.ToHexString(tail.AsSpan(0, 4))}: {output}");
    }

    [TestMethod]
    [TestCategory("ExternalFixtures")]
    [DataRow("Super Mario Bros. 3 (USA) (Rev 1).nes", "1DDC4B429490E298C05FA70389034107C0CB50F671C7C1BAAA3F228224AFC2E9", "Tsrom", 11, 7147384, 7801424, "91D728B5FF3570B79E0B6B79D5ECF86157BEBCFF9ACFFD3371020D6B7DF4492F")]
    [DataRow("Kirby's Adventure (USA) (Rev 1).nes", "A7A742F5288CD4AB220F530EE7C8D0E3714B8BF107E89C9BF03039217FEC5829", "Tkrom", 7, 4288440, 4942480, "2F725824FB1FEF721D0BFE21943B2BF15D40B6DC473307B0C043EF5D40FCFCB6")]
    public void LocalCartridgeBoots(string filename, string digest, string kind,
                                    int frameNumber, int first, int last, string frameDigest)
    {
        byte[] rom = ReadPinned(Path.Combine(FixtureFolder("SDNES_MMC3_ROMS"), filename), digest);
        var cartridge = (Mmc3Cartridge)CartridgeImageLoader.LoadSupported(rom);
        Assert.AreEqual(kind, cartridge.Board.ToString());
        using var machine = new NesMachine();
        machine.InsertCartridge(cartridge);
        machine.PowerOn();
        using var reader = machine.OpenVideoReader(32_000);
        var assembler = new VideoFrameAssembler();
        for (int elapsed = 0; elapsed < 50_000_000; elapsed += 125_000)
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
                Assert.AreEqual((ulong)frameNumber, frame.Frame);
                Assert.AreEqual((ulong)first, frame.FirstEdge);
                Assert.AreEqual((ulong)last, frame.LastEdge);
                Assert.AreEqual(frameDigest, Convert.ToHexString(SHA256.HashData(argb)));
                return;
            }
        }
        Assert.Fail("No complete nonuniform frame within the boot budget.");
    }

    [TestMethod]
    [TestCategory("ExternalFixtures")]
    [DataRow("M4_P128K_CR8K.nes", "EDB301630DAE50A8470C1FB914F436434A150C886D9537D072275B751A9B4125", 31, 0, false, false)]
    [DataRow("M4_P256K_C256K.nes", "278041824AF3A0530D6A1367FA1A1D3BB544D2DD1E97AD8372673F7FE0379B17", 63, 31, true, false)]
    [DataRow("M1_P128K_C128K.nes", "A3F520601C1CC92842F02B415B803D6B8C95BBF0C34FF6BAACA34A79B127765B", 31, 15, true, false)]
    [DataRow("M1_P128K_C128K_S8K.nes", "2263D212FE9C8E857F89C846962E7E78F3BA885E1413644B94E50CFFF65ECD08", 31, 15, true, true)]
    public void HolyMapperelVerifiesItsBoard(string filename, string digest, int lastPrg, int lastChr, bool chrRom, bool saves)
    {
        byte[] image = ReadPinned(Path.Combine(FixtureFolder("SDNES_HOLY_MAPPEREL"), filename), digest);
        using var machine = new NesMachine();
        machine.InsertCartridge(CartridgeImageLoader.LoadSupported(image));
        machine.PowerOn();
        Assert.IsNull(machine.StepEdges(80_000_000).Fault);

        // Holy Mapperel v0.02 link order places its published result variables at $17–$20.
        var bytes = machine.InspectPhysicalMemory(SDNES.Observation.MemoryRegion.Wram, 0x17, 10).Bytes;
        string result = Convert.ToHexString(bytes.ToArray());
        Assert.AreEqual((byte)lastPrg, bytes[0], result);
        Assert.AreEqual(chrRom, bytes[1] != 0, result);
        Assert.AreEqual((byte)lastChr, bytes[2], result);
        Assert.AreEqual((byte)0, bytes[3], result);
        Assert.AreEqual(saves, bytes[5] != 0, result);
        if (saves)
            Assert.AreEqual((byte)0, bytes[7], result);
        Assert.AreEqual((byte)0, bytes[8], result);
        Assert.AreEqual((byte)0, bytes[9], result);
    }

    private static void ClockA12(Mmc3Registers mmc3, int lowEdges)
    {
        mmc3.SetA12(false);
        for (int edge = 0; edge < lowEdges; ++edge)
            mmc3.M2Falling();
        mmc3.SetA12(true);
    }

    private static string FixtureFolder(string variable)
    {
        string? path = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrEmpty(path))
            Assert.Inconclusive($"Set {variable} to the local fixture directory.");
        return path!;
    }

    private static byte[] ReadPinned(string path, string digest)
    {
        byte[] rom = File.ReadAllBytes(path);
        Assert.AreEqual(digest, Convert.ToHexString(SHA256.HashData(rom)));
        return rom;
    }
}
