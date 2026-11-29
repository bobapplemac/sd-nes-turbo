using System.Security.Cryptography;
using SDNES;
using SDNES.Observation;
using SDNES.Performance;
using SDNES.Presentation;

foreach (int offset in new[] { 0, 2, 4, 6 })
{
    using var machine = new NesMachine(ppuStartupOffset: offset);
    machine.InsertCartridge(BenchmarkFixture.Cartridge());
    machine.PowerOn();
    using var video = machine.OpenVideoReader(8_192);
    using var audio = new MemoryStream();
    using var recorder = new NtscWaveRecording(machine, audio);
    using var videoEvidence = new MemoryStream();
    using var videoWriter = new BinaryWriter(videoEvidence);
    machine.QueueControllerButtons(1, ControllerButtons.A | ControllerButtons.Right, 123);
    machine.QueueReset(2_601_233);

    // Include arbitrary edges between CPU and PPU boundaries as well as checkpoints.
    for (int batch = 0; batch <= 260; batch++)
    {
        if (batch > 0)
        {
            MachineState state = machine.StepEdges(12_001);
            if (state.Fault is not null)
                throw new InvalidOperationException(state.Fault.ToString());
        }
        ObservationBatch<VideoEvent> batchVideo = video.ReadAvailable();
        if (batchVideo.DroppedCount != 0)
            throw new InvalidOperationException($"Replay lost {batchVideo.DroppedCount} video records.");
        foreach (VideoEvent pixel in batchVideo.Records)
        {
            videoWriter.Write(pixel.Frame);
            videoWriter.Write(pixel.Edge);
            videoWriter.Write((int)pixel.Kind);
            videoWriter.Write(pixel.Scanline);
            videoWriter.Write(pixel.Dot);
            videoWriter.Write(pixel.X);
            videoWriter.Write(pixel.Y);
            videoWriter.Write(pixel.PaletteCode);
            videoWriter.Write(pixel.Emphasis);
        }
        recorder.RecordAvailable();
    }
    recorder.Stop();
    if (recorder.IncompleteReason is not null)
        throw new InvalidOperationException(recorder.IncompleteReason);

    Console.WriteLine($"{offset} video={Hash(videoEvidence)} wav={Hash(audio)}");
}

static string Hash(MemoryStream stream) => Convert.ToHexString(SHA256.HashData(stream.ToArray()));
