using System.Security.Cryptography;
using SDNES.Cartridges;
using SDNES.Observation;

namespace SDNES.Core.Tests.Validation;

[TestClass]
public sealed class BlarggResetAndInterrupts
{
    private const string CpuAddress = "Board.CpuAddress";
    private const string CpuRead = "Rp2A03G.Read";
    private const string M2 = "Rp2A03G.M2";
    private const string CpuData = "Board.CpuData";
    private const int EdgesPerDrain = 100_000;

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [TestCategory("ExternalFixtures")]
    [DataRow("cpu_interrupts_v2/rom_singles/1-cli_latency.nes", "E402D36118F77DCBBE8DDCA90C15FC76A46BCB30B25CB028C383E4A621DE5FC0", 15_000_000, 0)]
    [DataRow("cpu_interrupts_v2/rom_singles/2-nmi_and_brk.nes", "6E6BF6205930AFCFEBDC213C583DF53986A688A8B36F8856B805EF4C1853E6EB", 100_000_000, 0)]
    [DataRow("cpu_interrupts_v2/rom_singles/3-nmi_and_irq.nes", "3008A9524D174A8ACA562FF0361EBA81DA53E38CF1EBB5125322FE151F14D945", 115_000_000, 0)]
    [DataRow("cpu_interrupts_v2/rom_singles/4-irq_and_dma.nes", "6D7B4C1947ADA64679AF56CF0C227286B2408AFE1747DFAA4DC7363D57FF87F6", 70_000_000, 0)]
    [DataRow("cpu_interrupts_v2/rom_singles/5-branch_delays_irq.nes", "F9E10B4A24D8F3CD3E51FB7457C72858AAB96A6467FDBBD806D0661C2D32FDC7", 305_000_000, 0)]
    [DataRow("cpu_reset/ram_after_reset.nes", "F1802A5618AAAA0C4D592CAA45B0B13C54082AF93FC311BDA0C27BCEACBC7C7F", 150_000_000, 125_400_001)]
    [DataRow("cpu_reset/registers.nes", "A30F33FB6C9F56012FBA38DC85DDC3DCCC06BFC0B25FEF7711B63F8207279715", 150_000_000, 125_400_001)]
    [DataRow("apu_reset/4017_timing.nes", "0E6072C6DCEE98FB73DC7F3AF2E48FACE78BE300E8510515ED48DC75D15C1F13", 55_000_000, 26_000_001)]
    public void FixtureReportsPassThroughTheReferenceBoard(
        string fixture, string expectedSha256, int edgeBudget, int warmResetEdge)
    {
        string? fixtureRoot = Environment.GetEnvironmentVariable("SDNES_BLARGG_ROOT");
        if (string.IsNullOrWhiteSpace(fixtureRoot))
            Assert.Inconclusive("Set SDNES_BLARGG_ROOT to the directory containing the pinned fixture folders.");
        string imagePath = Path.Combine(fixtureRoot, fixture);
        if (!File.Exists(imagePath))
            Assert.Inconclusive($"The local fixture is unavailable at {imagePath}.");

        using FileStream image = File.OpenRead(imagePath);
        Assert.AreEqual(expectedSha256, Convert.ToHexString(SHA256.HashData(image)), fixture);
        image.Position = 0;
        NromCartridge cartridge = CartridgeImageLoader.Load(image);
        Assert.AreEqual(NromVariant.Nrom256, cartridge.Variant);
        Assert.AreEqual(NametableMirroring.Vertical, cartridge.Mirroring);
        using var machine = FixtureObservations.CreateMachine();
        machine.InsertCartridge(cartridge);
        machine.PowerOn();

        bool checksApuFrameCounter = fixture.StartsWith("apu_reset/", StringComparison.Ordinal);
        if (warmResetEdge != 0)
        {
            (_, ulong requestEdge) = ReadFixtureStatus(machine, (ulong)warmResetEdge - 1, waitForResetRequest: true);
            TestContext.WriteLine($"Reset requested at edge {requestEdge}.");
            ulong settledEdge = machine.GetState().Edge;
            if (settledEdge < (ulong)warmResetEdge - 1)
                Assert.IsNull(machine.StepEdges(warmResetEdge - 1 - (int)settledEdge).Fault);
            if (checksApuFrameCounter)
                CheckApuFrameAge(machine);
            machine.QueueReset((ulong)warmResetEdge);
        }

        (uint status, ulong edge) = ReadFixtureStatus(machine, (ulong)edgeBudget, waitForResetRequest: false);
        Assert.AreEqual(0u, status, $"{fixture} reported ${status:X2} at edge {edge}.");
        TestContext.WriteLine($"Pass at edge {edge}. No capture drops.");
        if (checksApuFrameCounter)
            CheckApuFrameAge(machine);
    }

    private void CheckApuFrameAge(NesMachine machine)
    {
        byte age = machine.InspectPhysicalMemory(MemoryRegion.Wram, 0x0226, 1).Bytes[0];
        Assert.IsTrue(age is >= 9 and <= 12, $"The fixture reported {age} CPU cycles for the effective frame-counter write.");
        TestContext.WriteLine($"Effective frame-counter write after {age} CPU cycles.");
    }

    private static (uint Status, ulong Edge) ReadFixtureStatus(
        NesMachine machine, ulong throughEdge, bool waitForResetRequest)
    {
        // These cartridges have no PRG RAM. Observe the author's result writes on the bus.
        using TraceCapture capture = machine.CreateTraceCapture([CpuAddress, CpuRead, M2, CpuData],
            capacity: 4 * (EdgesPerDrain + 1), new TraceTrigger(CpuAddress, TraceTriggerKind.MaskedEquals, 0xFFFC, 0x6000));
        uint address = 0;
        bool writing = false;
        bool m2High = false;
        SignalReading data = default;
        var report = new uint[4];
        bool writeWindowOpen = false;
        ulong settledEdge = machine.GetState().Edge;
        while (settledEdge < throughEdge)
        {
            MachineState settled = machine.StepEdges((int)Math.Min(throughEdge - settledEdge, EdgesPerDrain));
            Assert.IsNull(settled.Fault);
            settledEdge = settled.Edge;
            ObservationBatch<TraceRecord> batch = capture.ReadAvailable();
            Assert.AreEqual(0UL, batch.DroppedCount);
            for (int index = 0; index < batch.Records.Count;)
            {
                ulong edge = batch.Records[index].Edge;
                // Read from one settled edge after applying all its pin changes.
                do
                {
                    TraceRecord record = batch.Records[index++];
                    switch (record.SignalId)
                    {
                        case CpuAddress: address = record.Reading.Value; break;
                        case CpuRead: writing = record.Reading is { KnownMask: 1, Value: 0 }; break;
                        case M2: m2High = record.Reading is { KnownMask: 1, Value: 1 }; break;
                        case CpuData: data = record.Reading; break;
                    }
                } while (index < batch.Records.Count && batch.Records[index].Edge == edge);
                bool qualifiedWrite = writing && m2High && address is >= 0x6000 and <= 0x6003 &&
                    data is { DrivenMask: 0xFF, KnownMask: 0xFF, ConflictMask: 0 };
                bool writeOpened = qualifiedWrite && !writeWindowOpen;
                writeWindowOpen = qualifiedWrite;
                if (!writeOpened)
                    continue;

                int reportByte = (int)(address - 0x6000);
                report[reportByte] = data.Value;
                if (reportByte == 0 && report[1] == 0xDE && report[2] == 0xB0 && report[3] == 0x61 &&
                    (waitForResetRequest ? data.Value == 0x81 : data.Value < 0x80))
                    return (data.Value, edge);
            }
        }
        throw new InvalidDataException($"Missing fixture {(waitForResetRequest ? "reset request" : "final report")} by edge {throughEdge}.");
    }
}
