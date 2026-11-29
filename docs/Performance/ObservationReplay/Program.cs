using System.Security.Cryptography;
using SDNES;
using SDNES.Observation;
using SDNES.Performance;
using SDNES.Presentation;

bool audioVideoOnly = args is ["--av-only"];
foreach (int offset in new[] { 0, 2, 4, 6 })
{
    using var machine = new NesMachine(ppuStartupOffset: offset);
    machine.InsertCartridge(BenchmarkFixture.Cartridge());
    machine.PowerOn();
    using TraceCapture? pins = audioVideoOnly ? null : machine.CreateTraceCapture(
        ["Board.CpuData", "Board.CpuAddress", "Rp2C02G.AddressData", "Rp2C02G.ALE"], 8_192);
    using TraceCapture? trigger = audioVideoOnly ? null : machine.CreateTraceCapture(["Board.CpuData", "Board.MasterClock"], 512,
        new TraceTrigger("Board.ResetN", TraceTriggerKind.Rising, 1));
    using var video = machine.OpenVideoReader(8_192);
    using var audio = new MemoryStream();
    using var recorder = new NtscWaveRecording(machine, audio);
    using var snapshotEvidence = new MemoryStream();
    using var traceEvidence = new MemoryStream();
    using var videoEvidence = new MemoryStream();
    using var snapshotWriter = new BinaryWriter(snapshotEvidence);
    using var traceWriter = new BinaryWriter(traceEvidence);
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
        if (!audioVideoOnly && batch % 13 == 0)
        {
            MachineSnapshot snapshot = machine.GetSnapshot();
            snapshotWriter.Write(snapshot.State.Edge);
            snapshotWriter.Write(snapshot.State.ResetAsserted);
            snapshotWriter.Write(snapshot.State.MasterClock);
            snapshotWriter.Write(snapshot.State.CpuCyclePhase);
            snapshotWriter.Write(snapshot.State.Scanline);
            snapshotWriter.Write(snapshot.State.Dot);
            foreach (var (id, reading) in snapshot.Signals)
            {
                snapshotWriter.Write(id);
                WriteReading(snapshotWriter, reading);
            }
        }
        foreach (TraceCapture? capture in new[] { pins, trigger })
        {
            if (capture is null)
                continue;
            ObservationBatch<TraceRecord> observations = capture.ReadAvailable();
            traceWriter.Write(observations.DroppedCount);
            traceWriter.Write(observations.Records.Count);
            foreach (TraceRecord record in observations.Records)
            {
                traceWriter.Write(record.Edge);
                traceWriter.Write(record.SignalId);
                traceWriter.Write((int)record.Kind);
                WriteReading(traceWriter, record.Reading);
            }
        }
        foreach (VideoEvent pixel in video.ReadAvailable().Records)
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

    // Session IDs are random and intentionally absent. Timing, values, masks and ordering are compared exactly.
    string audioVideo = $"video={Hash(videoEvidence)} wav={Hash(audio)}";
    Console.WriteLine(audioVideoOnly ? $"{offset} {audioVideo}" :
        $"{offset} snapshot={Hash(snapshotEvidence)} trace={Hash(traceEvidence)} {audioVideo}");
}

static void WriteReading(BinaryWriter writer, SignalReading reading)
{
    writer.Write(reading.Value);
    writer.Write(reading.DrivenMask);
    writer.Write(reading.KnownMask);
    writer.Write(reading.ConflictMask);
}

static string Hash(MemoryStream stream) => Convert.ToHexString(SHA256.HashData(stream.ToArray()));
