using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using SDNES;
using SDNES.Performance;
using SDNES.Presentation;

internal sealed class DesktopBenchmark : Application
{
    private const int WarmupEdges = 2_200_000;
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static string scenario = "game";
    private static int measuredEdges = 2_400_000;
    private static double? pacedControl;
    private Window window = null!;
    private NesMachine machine = null!;
    private MachinePerformanceSnapshot start;
    private Trial? trial;

    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Length > 0)
            scenario = args[0];
        if (args.Length > 1)
            measuredEdges = int.Parse(args[1]);
        if (args.Length > 2)
            pacedControl = double.Parse(args[2], CultureInfo.InvariantCulture);
        if (measuredEdges <= 0 || scenario is not ("game" or "wav"))
            throw new ArgumentException("Use game or wav and a positive edge count.");
        AppBuilder.Configure<DesktopBenchmark>().UsePlatformDetect()
            .StartWithClassicDesktopLifetime([], ShutdownMode.OnMainWindowClose);
    }

    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        var desktop = (IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!;
        Type type = Assembly.Load("SDNES.Desktop").GetType("SDNES.Desktop.GameWindow", throwOnError: true)!;
        window = (Window)Activator.CreateInstance(type, [null])!;
        window.Title = $"SD-NES-Turbo benchmark · {scenario}";
        window.Position = new PixelPoint(20, 40);
        desktop.MainWindow = window;
        machine = Read<NesMachine>(window, "machine");
        window.Opened += (_, _) => BeginRun();
        base.OnFrameworkInitializationCompleted();
    }

    private void BeginRun()
    {
        // Adapt the published window without editing production code or user settings.
        Call(Read<object>(window, "paletteControls"), "ShowPalette", BuiltInNesPalettes.Default.Colors);
        using var image = new MemoryStream(BenchmarkFixture.MakeNromImage());
        Call(window, "LoadCartridge", image, "Authored NROM benchmark");
        object audio = Read<object>(window, "audioControls");
        if (scenario == "wav")
        {
            Read<ComboBox>(audio, "mode").SelectedIndex = 2;
            Directory.CreateDirectory("artifacts/performance/raw");
            string path = $"artifacts/performance/raw/benchmark-{Environment.ProcessId}-{Guid.NewGuid():N}.wav";
            Call(audio, "StartRecording", File.Open(path, FileMode.CreateNew, FileAccess.Write), Path.GetFileName(path));
        }
        else
            Console.Error.WriteLine(Read<TextBlock>(audio, "status").Text);

        var timeout = Stopwatch.StartNew();
        var poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        poll.Tick += (_, _) =>
        {
            var observation = machine.GetPerformanceSnapshot();
            if (observation.PowerState == MachinePowerState.Faulted || timeout.Elapsed.TotalSeconds > 90)
            {
                poll.Stop();
                Console.Error.WriteLine($"Benchmark stopped unexpectedly at edge {observation.MasterTransitions}.");
                ((IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!).Shutdown(1);
                return;
            }
            if (trial is null && observation.MasterTransitions >= WarmupEdges)
            {
                trial = new Trial();
                start = machine.GetPerformanceSnapshot();
            }
            if (trial is null || observation.MasterTransitions < start.MasterTransitions + (ulong)measuredEdges)
                return;

            poll.Stop();
            machine.Pause();
            var end = machine.GetPerformanceSnapshot();
            trial.Report(scenario, end.MasterTransitions - start.MasterTransitions,
                $"frames={end.GeneratedFrames - start.GeneratedFrames}");
            Console.Error.WriteLine(Read<TextBlock>(audio, "status").Text);
            Console.Error.WriteLine(Read<TextBlock>(window, "presentationLoss").Text);
            window.Close();
        };
        machine.SetPacing(pacedControl);
        machine.Start();
        poll.Start();
    }

    private static T Read<T>(object target, string field) => (T)target.GetType().GetField(field, Private)!.GetValue(target)!;
    private static void Call(object target, string method, params object[] args) =>
        target.GetType().GetMethod(method, Private)!.Invoke(target, args);
}
