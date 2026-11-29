using SDNES.Hardware;
using SDNES.Observation;
using SDNES.Performance;
using SDNES.Presentation;

const int DrainInterval = 15_000;
string scenario = args.Length == 0 ? "board" : args[0];
int measuredEdges = args.Length > 1 ? int.Parse(args[1]) : 2_400_000;
int warmupEdges = args.Length > 2 ? int.Parse(args[2]) : 2_200_000;
int ppuStartupOffset = args.Length > 3 ? int.Parse(args[3]) : 0;
bool pollController = args.Length > 4 && args[4] == "--poll-controller";
if (measuredEdges <= 0 || warmupEdges < 0 || ppuStartupOffset is not (0 or 2 or 4 or 6) ||
    scenario is not ("board" or "machine" or "video" or "av" or "runner") ||
    args.Length > 5 || (args.Length == 5 && !pollController))
    throw new ArgumentException("Use board, machine, video, av, or runner, a positive measured edge count, "
        + "optional warmup edges, optional PPU startup offset (0, 2, 4, or 6), and optional --poll-controller.");

int callingThread = Trial.GetCurrentThreadId();
var cartridge = BenchmarkFixture.Cartridge(pollController);
string workloadDetails = pollController ? $"pollController=true;ppuOffset={ppuStartupOffset}" : $"ppuOffset={ppuStartupOffset}";
if (scenario == "board")
{
    var board = new Motherboard(cartridge, ppuStartupOffset: ppuStartupOffset);
    StepBoard(warmupEdges);
    var trial = new Trial();
    StepBoard(measuredEdges);
    trial.Report(scenario, (ulong)measuredEdges, $"settled={board.MasterTransition};{workloadDetails}", callingThread);
    return;

    void StepBoard(int edges)
    {
        while (edges > 0)
        {
            int transitions = Math.Min(edges, board.TransitionsToNextAction);
            board.AdvanceClockBy(transitions);
            edges -= transitions;
        }
    }
}

using var machine = new SDNES.NesMachine(ppuStartupOffset: ppuStartupOffset);
machine.InsertCartridge(cartridge);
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
    WaitThrough((ulong)warmupEdges);
    ulong start = machine.GetState().Edge;
    var trial = new Trial();
    WaitThrough(start + (ulong)measuredEdges);
    machine.Pause();
    trial.Report(scenario, machine.GetState().Edge - start, $"uncapped-runner;{workloadDetails}");
    return;
}

StepAndDrain(warmupEdges);
frames = pcmSamples = 0;
var measured = new Trial();
StepAndDrain(measuredEdges);
measured.Report(scenario, (ulong)measuredEdges,
    $"frames={frames};pcm={pcmSamples};videoDrops={videoDrops};audioDrops={audioDrops};{workloadDetails}", callingThread);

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
