using SDNES.Core.Tests.Hardware;
using SDNES.Observation;

namespace SDNES.Core.Tests.Frontend;

[TestClass]
public sealed class VideoReaderTests
{
    [TestMethod]
    public async Task DetachingVideoDuringPacedRenderingPreservesOtherReadersAndHardware()
    {
        using var observed = new NesMachine();
        using var control = new NesMachine();
        foreach (NesMachine machine in new[] { observed, control })
        {
            machine.InsertCartridge(ReferenceBoardTests.CreateProgramCartridge());
            machine.PowerOn();
            Assert.AreEqual(MachinePowerState.Paused, machine.StepEdges(1_440_000).PowerState);
        }

        using ObservationReader<VideoEvent> survivingVideo = observed.OpenVideoReader(8_192);
        using ObservationReader<VideoEvent> controlVideo = control.OpenVideoReader(8_192);
        using ObservationReader<VideoEvent> closingVideo = observed.OpenVideoReader(8_192);

        // A window of one full scanline includes pixels even if attachment falls in hblank.
        const ulong ScanlineEdges = 341 * 8;
        ulong startEdge = observed.GetState().Edge;
        observed.SetPacing(10_000);
        observed.Start();
        await PacedExecutionTest.WaitForSettledEdgeAsync(observed, startEdge + ScanlineEdges);
        Assert.AreEqual(MachinePowerState.Running, observed.GetState().PowerState);
        closingVideo.Dispose();
        ObservationBatch<VideoEvent> finalVideo = closingVideo.ReadAvailable();
        Assert.IsTrue(finalVideo.Closed);
        Assert.IsNotEmpty(finalVideo.Records);

        ulong detachedEdge = observed.GetState().Edge;
        await PacedExecutionTest.WaitForSettledEdgeAsync(observed, detachedEdge + ScanlineEdges);
        observed.Pause();
        MachineState observedEnd = observed.GetState();
        MachineState controlEnd = control.StepEdges(checked((int)(observedEnd.Edge - startEdge)));
        Assert.AreEqual(controlEnd with { SessionId = observedEnd.SessionId }, observedEnd);
        Assert.HasCount(0, closingVideo.ReadAvailable().Records);

        ObservationBatch<VideoEvent> survivingPixels = survivingVideo.ReadAvailable();
        ObservationBatch<VideoEvent> controlPixels = controlVideo.ReadAvailable();
        Assert.IsFalse(survivingPixels.Closed);
        Assert.AreEqual(0UL, survivingPixels.DroppedCount);
        Assert.AreEqual(0UL, controlPixels.DroppedCount);
        Assert.IsTrue(survivingPixels.Records.Any(record => record.Edge > detachedEdge));
        CollectionAssert.AreEqual(controlPixels.Records.Select(pixel => pixel with { SessionId = observedEnd.SessionId }).ToArray(),
            survivingPixels.Records.ToArray());
    }
}
