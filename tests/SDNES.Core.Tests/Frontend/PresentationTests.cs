using SDNES.Observation;
using SDNES.Presentation;

namespace SDNES.Core.Tests.Frontend;

[TestClass]
public sealed class PresentationTests
{
    [TestMethod]
    public void CompleteRasterMapsPaletteCodesAndEmphasisInCoordinateOrder()
    {
        var video = new VideoFrameAssembler();
        Guid session = Guid.NewGuid();
        Assert.IsNull(video.AcceptVideoEvent(new VideoEvent(session, 24, 1, VideoEventKind.FrameStart,
            0, 0, 0, 0, 0, 0)));

        DisplayFrame? complete = null;
        for (int y = 0; y < VideoFrameAssembler.Height; y++)
        {
            for (int x = 0; x < VideoFrameAssembler.Width; x++)
            {
                ulong edge = (ulong)(32 + (y * 341 + x) * 8);
                byte emphasis = (byte)((x + y) % 8);
                complete = video.AcceptVideoEvent(new VideoEvent(session, edge, 1, VideoEventKind.Pixel,
                    y, x + 1, (byte)x, (byte)y, 0x30, emphasis));
            }
        }

        Assert.IsNotNull(complete);
        Assert.AreEqual(24UL, complete.FirstEdge);
        Assert.AreEqual(654_064UL, complete.LastEdge);
        Assert.AreEqual(61_440, complete.OpaqueArgbPixels.Count);
        Assert.AreEqual(0xFFFFFFFFU, complete.OpaqueArgbPixels[0]);
        Assert.AreEqual(0xFFFFD1D1U, complete.OpaqueArgbPixels[1]);
        Assert.AreEqual(0xFFD1FFD1U, complete.OpaqueArgbPixels[2]);
        Assert.AreEqual(0xFFABD1D1U, complete.OpaqueArgbPixels[^1]);
        Assert.AreEqual(0xFF000000U, NtscDisplayPalette.ToOpaqueArgb(0x2F, 7));

        // Render the retained frame without another video event. Each pixel still has its original emphasis.
        var imported = new byte[NesRgbPalette.FullPaletteBytes];
        imported[0x30 * 3] = 0x12;
        imported[(64 + 0x30) * 3 + 1] = 0x34;
        imported[(128 + 0x30) * 3 + 2] = 0x56;
        IReadOnlyList<uint> recolored = complete.MapColors(NesRgbPalette.FromPal(imported));
        Assert.AreEqual(0xFF120000U, recolored[0]);
        Assert.AreEqual(0xFF003400U, recolored[1]);
        Assert.AreEqual(0xFF000056U, recolored[2]);
        Assert.AreEqual(new DisplayPixel(0x30, 1), complete.DigitalPixels[1]);
        Assert.AreEqual(0xFFFFD1D1U, complete.OpaqueArgbPixels[1]);
        Assert.AreSame(complete.OpaqueArgbPixels, complete.MapColors(NesRgbPalette.SdNes));
    }

    [TestMethod]
    public void MissingPixelInvalidatesOnlyThatFrame()
    {
        var video = new VideoFrameAssembler();
        Guid session = Guid.NewGuid();
        Assert.IsNull(video.AcceptVideoEvent(new VideoEvent(session, 24, 1, VideoEventKind.FrameStart,
            0, 0, 0, 0, 0, 0)));
        Assert.IsNull(video.AcceptVideoEvent(new VideoEvent(session, 40, 1, VideoEventKind.Pixel,
            0, 2, 1, 0, 0, 0)));
        Assert.IsNull(video.AcceptVideoEvent(new VideoEvent(session, 48, 1, VideoEventKind.Pixel,
            0, 3, 2, 0, 0, 0)));
        Assert.IsNull(video.AcceptVideoEvent(new VideoEvent(session, 714_760, 2, VideoEventKind.FrameStart,
            0, 0, 0, 0, 0, 0)));
        Assert.IsNull(video.AcceptVideoEvent(new VideoEvent(session, 714_768, 2, VideoEventKind.Pixel,
            0, 1, 0, 0, 0, 0)));
    }

    [TestMethod]
    public void VideoBatchOverrunDiscardsTheStaleFrameAndRecoversAtTheNextMarker()
    {
        var assembler = new VideoFrameAssembler();
        Guid session = Guid.NewGuid();
        const int PixelCount = VideoFrameAssembler.Width * VideoFrameAssembler.Height;
        VideoEvent firstMarker = FrameMarker(session, 1, 24);
        VideoEvent nextMarker = FrameMarker(session, 2, 714_760);

        Assert.HasCount(0, assembler.AcceptVideoBatch(new ObservationBatch<VideoEvent>(
            [firstMarker, FramePixel(firstMarker, 0, 0x30)], 0, false)));
        VideoEvent[] afterGap = Enumerable.Range(1, PixelCount - 1)
            .Select(pixel => FramePixel(firstMarker, pixel, 0x30)).ToArray();
        Assert.HasCount(0, assembler.AcceptVideoBatch(new ObservationBatch<VideoEvent>(afterGap, 3, false)));

        const int HalfFrame = PixelCount / 2;
        VideoEvent[] nextBeginning = [nextMarker, .. Enumerable.Range(0, HalfFrame)
            .Select(pixel => FramePixel(nextMarker, pixel, 0x0F))];
        Assert.HasCount(0, assembler.AcceptVideoBatch(new ObservationBatch<VideoEvent>(nextBeginning, 3, false)));
        VideoEvent[] nextEnd = Enumerable.Range(HalfFrame, HalfFrame)
            .Select(pixel => FramePixel(nextMarker, pixel, 0x0F)).ToArray();
        DisplayFrame recovered = assembler.AcceptVideoBatch(new ObservationBatch<VideoEvent>(nextEnd, 3, false)).Single();
        Assert.AreEqual(2UL, recovered.Frame);
        Assert.AreEqual(nextMarker.Edge, recovered.FirstEdge);
        Assert.AreEqual(nextEnd[^1].Edge, recovered.LastEdge);
        Assert.IsTrue(recovered.OpaqueArgbPixels.All(pixel => pixel == 0xFF000000U));
    }

    private static VideoEvent FrameMarker(Guid session, ulong frame, ulong edge) =>
        new(session, edge, frame, VideoEventKind.FrameStart, 0, 0, 0, 0, 0, 0);

    private static VideoEvent FramePixel(VideoEvent marker, int index, byte paletteCode)
    {
        int y = index / VideoFrameAssembler.Width;
        int x = index % VideoFrameAssembler.Width;
        ulong edge = marker.Edge + (ulong)((y * 341 + x + 1) * 8);
        return new VideoEvent(marker.SessionId, edge, marker.Frame, VideoEventKind.Pixel,
            y, x + 1, (byte)x, (byte)y, paletteCode, 0);
    }

    [TestMethod]
    public void AudioMixAndResamplingAreIndependentOfBatchSize()
    {
        Guid session = Guid.NewGuid();
        AudioEvent zero = new(session, 5, 0, 0, 0, 0, 0);
        AudioEvent unsampled = zero with { Edge = 500, Pulse2 = 7 };
        AudioEvent pulse = zero with { Edge = 850, Pulse1 = 15 };
        AudioEvent mixed = pulse with { Edge = 1_000, Triangle = 10, Noise = 3, Dmc = 40 };
        AudioEvent silent = zero with { Edge = 3_250 };
        Assert.AreEqual(0, NesAudioMixer.Mix(zero));
        Assert.AreEqual(0.1494, NesAudioMixer.Mix(pulse), 0.0001);
        Assert.AreEqual(0.5393, NesAudioMixer.Mix(mixed), 0.0001);

        var oneBatch = new NtscAudioResampler(zero);
        var severalBatches = new NtscAudioResampler(zero);
        float[] expected = oneBatch.ResampleThrough(4_000, [unsampled, pulse, mixed, silent]).ToArray();
        float[] actual =
        [
            .. severalBatches.ResampleThrough(5, []),
            .. severalBatches.ResampleThrough(850, [unsampled, pulse]),
            .. severalBatches.ResampleThrough(1_800, [mixed]),
            .. severalBatches.ResampleThrough(4_000, [silent])
        ];
        Assert.HasCount(5, expected);
        CollectionAssert.AreEqual(expected, actual);
        Assert.AreEqual(0f, expected[0]);
        Assert.AreEqual((float)NesAudioMixer.Mix(pulse), expected[1]);
        Assert.AreEqual((float)NesAudioMixer.Mix(mixed), expected[2]);
        Assert.AreEqual(0f, expected[^1]);
    }

    [TestMethod]
    [DataRow(8000)]
    [DataRow(44100)]
    [DataRow(48000)]
    [DataRow(192000)]
    public void ResamplingKeepsExactDacBoundaryAtEachSampleRate(int rate)
    {
        AudioEvent initial = new(Guid.Empty, ulong.MaxValue - 1_000_000, 0, 0, 0, 0, 0);
        var resampler = new NtscAudioResampler(initial, rate);
        Assert.AreEqual(0f, resampler.ResampleThrough(initial.Edge, []).Single());
        var allChanges = new List<AudioEvent>();
        var expected = new List<float> { 0 };

        for (ulong sample = 1; sample <= 100; sample++)
        {
            ulong sampleEdge = initial.Edge + sample * 472_500_000 / (11 * (ulong)rate);
            AudioEvent atSample = initial with { Edge = sampleEdge, Dmc = (sample & 1) == 0 ? (byte)15 : (byte)50 };
            AudioEvent beforeSample = atSample with { Edge = sampleEdge - 1, Dmc = 100 };
            AudioEvent afterSample = atSample with { Edge = sampleEdge + 1, Dmc = 1 };
            AudioEvent[] changes = [beforeSample, atSample, afterSample];
            float current = (float)NesAudioMixer.Mix(atSample);
            Assert.AreEqual(current, resampler.ResampleThrough(afterSample.Edge, changes).Single());
            allChanges.AddRange(changes);
            expected.Add(current);
        }

        var oneBatch = new NtscAudioResampler(initial, rate);
        CollectionAssert.AreEqual(expected.ToArray(),
            oneBatch.ResampleThrough(allChanges[^1].Edge, allChanges.ToArray()).ToArray());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AudioPlaybackRestartsAtTheFirstSurvivingLevelAndClosesWithItsSession(bool useSharedState)
    {
        using var machine = FrontendFixtureMachine.StartDmcLevelWrites();
        using var playback = new NtscAudioPlayback(machine, capacity: 1);
        using ObservationReader<AudioEvent> reference = machine.OpenAudioReader(8);
        AudioPlaybackBatch initial = Drain();
        Assert.IsFalse(initial.Discontinuity);
        Assert.HasCount(1, initial.Samples);

        MachineState boundary = machine.StepEdges(800);
        ObservationBatch<AudioEvent> events = reference.ReadAvailable();
        Assert.AreEqual(0UL, events.DroppedCount);
        CollectionAssert.AreEqual(new byte[] { 0, 0x10, 0x20, 0x30 }, events.Records.Select(audio => audio.Dmc).ToArray());
        AudioEvent survivingLevel = events.Records[^1];
        var expected = new NtscAudioResampler(survivingLevel);

        AudioPlaybackBatch recovered = Drain();
        Assert.IsTrue(recovered.Discontinuity);
        Assert.AreEqual(2UL, recovered.DroppedCount);
        Assert.AreEqual(0UL, recovered.SkippedBacklogSamples);
        CollectionAssert.AreEqual(expected.ResampleThrough(boundary.Edge, []).ToArray(), recovered.Samples.ToArray());
        Assert.AreEqual((float)NesAudioMixer.Mix(survivingLevel), recovered.Samples.Single());

        boundary = machine.StepEdges(1_000);
        AudioPlaybackBatch heldLevel = Drain();
        Assert.IsFalse(heldLevel.Discontinuity);
        Assert.AreEqual(2UL, heldLevel.DroppedCount);
        CollectionAssert.AreEqual(expected.ResampleThrough(boundary.Edge, []).ToArray(), heldLevel.Samples.ToArray());
        Assert.IsNotEmpty(heldLevel.Samples);

        machine.PowerOff();
        machine.PowerOn();
        AudioPlaybackBatch closed = Drain();
        Assert.IsTrue(closed.Closed);
        Assert.HasCount(0, closed.Samples);

        using var freshPlayback = new NtscAudioPlayback(machine, capacity: 1);
        machine.Dispose();
        AudioPlaybackBatch disposed = freshPlayback.ReadAvailable();
        Assert.IsTrue(disposed.Closed);
        Assert.HasCount(0, disposed.Samples);

        AudioPlaybackBatch Drain() => useSharedState
            ? playback.ReadAvailable(machine.GetControlSnapshot().State)
            : playback.ReadAvailable();
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AudioPlaybackReportsStalePcmBacklogWithOrWithoutNewDacRecords(bool drainDacChangesFirst)
    {
        using var machine = FrontendFixtureMachine.StartDmcLevelWrites();
        using var playback = new NtscAudioPlayback(machine, capacity: 8, maximumSamplesPerDrain: 2);
        using ObservationReader<AudioEvent> reference = machine.OpenAudioReader(8);
        Assert.HasCount(1, playback.ReadAvailable().Samples);
        machine.StepEdges(800);
        if (drainDacChangesFirst)
            Assert.HasCount(0, playback.ReadAvailable().Samples);

        machine.StepEdges(5_200);
        AudioEvent finalDacState = reference.ReadAvailable().Records[^1];
        Assert.AreEqual((byte)0x30, finalDacState.Dmc);
        float expected = (float)NesAudioMixer.Mix(finalDacState);
        AudioPlaybackBatch recovered = playback.ReadAvailable();
        Assert.IsTrue(recovered.Discontinuity);
        Assert.AreEqual(0UL, recovered.DroppedCount);
        Assert.AreEqual(6UL, recovered.SkippedBacklogSamples);
        Assert.AreEqual(expected, recovered.Samples.Single());

        machine.StepEdges(894);
        Assert.HasCount(0, playback.ReadAvailable().Samples);
        machine.StepEdges(1);
        AudioPlaybackBatch next = playback.ReadAvailable();
        Assert.IsFalse(next.Discontinuity);
        Assert.AreEqual(0UL, next.SkippedBacklogSamples);
        Assert.AreEqual(expected, next.Samples.Single());
    }
}
