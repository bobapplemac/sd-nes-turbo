using SDNES.Hardware;
using SDNES.Observation;
using SDNES.Performance;
using SDNES.Presentation;

const int WarmupEdges = 2_200_000;
const int DrainInterval = 15_000;
string scenario = args.Length == 0 ? "board" : args[0];
int measuredEdges = args.Length > 1 ? int.Parse(args[1]) : 2_400_000;
if (measuredEdges <= 0 || scenario is not ("board" or "catalog" or "machine" or "video" or "av" or "runner"))
    throw new ArgumentException("Use board, catalog, machine, video, av, or runner and a positive edge count.");

int callingThread = Trial.GetCurrentThreadId();
if (scenario is "board" or "catalog")
{
    var board = new Motherboard(BenchmarkFixture.Cartridge());
    var signals = new SignalReading[SignalCatalog.Descriptions.Count];
    bool sampleCatalog = scenario == "catalog";
    StepBoard(WarmupEdges);
    var trial = new Trial();
    StepBoard(measuredEdges);
    trial.Report(scenario, (ulong)measuredEdges, $"settled={board.Oscillator.MasterTransition}", callingThread);
    return;

    void StepBoard(int edges)
    {
        while (edges > 0)
        {
            int transitions = sampleCatalog ? 1 : Math.Min(edges, board.TransitionsToNextAction);
            board.StepClockEdge(transitions);
            edges -= transitions;
            if (sampleCatalog)
                SignalCatalog.SampleSettledSignals(board, signals);
        }
    }
}

using var machine = new SDNES.NesMachine();
machine.InsertCartridge(BenchmarkFixture.Cartridge());
machine.PowerOn();
var assembler = new VideoFrameAssembler();
using ObservationReader<VideoEvent>? video = scenario is "video" or "av" ? machine.OpenVideoReader(184_323) : null;
using NtscAudioPlayback? audio = scenario == "av" ? new NtscAudioPlayback(machine, capacity: 4096) : null;
long frames = 0;
long pcmSamples = 0;
ulong videoDrops = 0;
ulong audioDrops = 0;

if (scenario == "runner")
{
    machine.Start();
    WaitThrough(WarmupEdges);
    ulong start = machine.GetState().Edge;
    var trial = new Trial();
    WaitThrough(start + (ulong)measuredEdges);
    machine.Pause();
    trial.Report(scenario, machine.GetState().Edge - start, "uncapped-runner");
    return;
}

StepAndDrain(WarmupEdges);
frames = pcmSamples = 0;
var measured = new Trial();
StepAndDrain(measuredEdges);
measured.Report(scenario, (ulong)measuredEdges, $"frames={frames};pcm={pcmSamples};videoDrops={videoDrops};audioDrops={audioDrops}", callingThread);

void WaitThrough(ulong edge)
{
    var timeout = System.Diagnostics.Stopwatch.StartNew();
    while (machine.GetState() is var state && state.Edge < edge)
    {
        if (state.Fault is not null || timeout.Elapsed.TotalSeconds > 60)
            throw new InvalidOperationException($"Runner failed to reach {edge}. {state.Fault}");
        Thread.Sleep(10);
    }
}

void StepAndDrain(int edges)
{
    while (edges > 0)
    {
        int batch = Math.Min(edges, DrainInterval);
        SDNES.MachineState state = machine.StepEdges(batch);
        if (state.Fault is not null)
            throw new InvalidOperationException(state.Fault.ToString());
        if (video is not null)
        {
            var records = video.ReadAvailable();
            videoDrops = records.DroppedCount;
            frames += assembler.AcceptVideoBatch(records).Count;
        }
        if (audio is not null)
        {
            var pcm = audio.ReadAvailable();
            audioDrops = pcm.DroppedCount;
            if (pcm.SkippedBacklogSamples != 0)
                throw new InvalidOperationException("Headless benchmark lost pending audio samples.");
            pcmSamples += pcm.Samples.Count;
        }
        edges -= batch;
    }
}
