using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using SDL;
using SDNES;
using SDNES.Observation;
using SDNES.Performance;
using SDNES.Presentation;

internal sealed class DesktopBenchmark : Application
{
    private const int WarmupEdges = 2_200_000;
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static string scenario = "game";
    private static int measuredEdges = 2_400_000;
    private static double? pacedControl;
    private static bool controllerSmoke;
    private static bool gamepadSmoke;
    private static string? localRom;
    private static int deliveryWarmupSeconds;
    private static long managedStart;
    private static bool fullScreenSmoke;
    private static bool integerScalingSmoke;
    private static bool inputLatencyProbe;
    private static int inputWarmupSeconds = 1;
    private static bool keyboardBindingsSmoke;
    private static bool preferencesSmoke;
    private readonly string keyboardSettings = Path.Combine(Path.GetTempPath(), $"sdnes-keyboard-{Guid.NewGuid():N}.json");
    private readonly string desktopSettings = Path.Combine(Path.GetTempPath(), $"sdnes-desktop-{Guid.NewGuid():N}.json");
    private static bool audioControlsSmoke;
    private Window window = null!;
    private NesMachine machine = null!;
    private MachinePerformanceSnapshot start;
    private (ulong Submitted, ulong Recorded, ulong Dropped, ulong Omitted) startFrames;
    private (long Samples, ulong DacDrops, ulong SkippedSamples, ulong Overruns, ulong Shortfalls, ulong EstimatedMissing) startAudio;
    private Trial? trial;
    private ulong controllerPressEdge;
    private bool controllerReleased;

    [STAThread]
    public static void Main(string[] args)
    {
        managedStart = Stopwatch.GetTimestamp();
        if (args.Length > 0)
            scenario = args[0];
        if (args.Length > 1)
            measuredEdges = int.Parse(args[1]);
        if (args.Length > 2 && args[2] != "uncapped")
            pacedControl = double.Parse(args[2], CultureInfo.InvariantCulture);
        if (args.Length > 3)
        {
            switch (args[3..])
            {
                case ["controller"]:
                    controllerSmoke = true;
                    break;
                case ["gamepad"]:
                    gamepadSmoke = true;
                    break;
                case ["fullscreen"]:
                    controllerSmoke = fullScreenSmoke = true;
                    break;
                case ["integer-scaling"]:
                    controllerSmoke = fullScreenSmoke = integerScalingSmoke = true;
                    break;
                case ["audio-controls"]:
                    audioControlsSmoke = true;
                    break;
                case ["input-latency"]:
                    inputLatencyProbe = true;
                    break;
                case ["input-latency", var warmup]:
                    inputWarmupSeconds = ParseDeliveryWarmup(warmup);
                    inputLatencyProbe = true;
                    break;
                case ["keyboard-bindings"]:
                    keyboardBindingsSmoke = true;
                    break;
                case ["preferences"]:
                    preferencesSmoke = true;
                    break;
                case ["--rom", var path]:
                    localRom = Path.GetFullPath(path);
                    break;
                case ["--delivery", var warmup]:
                    deliveryWarmupSeconds = ParseDeliveryWarmup(warmup);
                    break;
                case ["--delivery", var warmup, "--rom", var path]:
                    deliveryWarmupSeconds = ParseDeliveryWarmup(warmup);
                    localRom = Path.GetFullPath(path);
                    break;
                default:
                    throw new ArgumentException("Choose a smoke test, --rom <local NROM file>, or --delivery <warmup seconds> with optional --rom <local NROM file>.");
            }
        }
        if (measuredEdges <= 0 || scenario is not ("game" or "wav"))
            throw new ArgumentException("Use game or wav and a positive edge count.");
        if (deliveryWarmupSeconds != 0 && (scenario != "game" || pacedControl is not double target ||
            Math.Abs(target - NtscTiming.NativeMasterTransitionsPerSecond) >= 1))
            throw new ArgumentException("--delivery requires game mode and the native NTSC pacing target.");
        AppBuilder.Configure<DesktopBenchmark>().UsePlatformDetect()
            .With(new X11PlatformOptions { UseRetainedFramebuffer = true })
            .StartWithClassicDesktopLifetime([], ShutdownMode.OnMainWindowClose);
    }

    private static int ParseDeliveryWarmup(string value) =>
        int.TryParse(value, out int seconds) && seconds >= 5
            ? seconds : throw new ArgumentException("Warmup must be at least five seconds.");

    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        var desktop = (IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!;
        Type type = Assembly.Load("SDNES.Desktop").GetType("SDNES.Desktop.GameWindow", throwOnError: true)!;
        window = (Window)Activator.CreateInstance(type, [null, keyboardSettings, desktopSettings])!;
        window.Closed += (_, _) => File.Delete(desktopSettings);
        window.Title = $"SD-NES-Turbo benchmark · {scenario}";
        window.Position = new PixelPoint(20, 40);
        desktop.MainWindow = window;
        machine = Read<NesMachine>(window, "machine");
        window.Opened += (_, _) => BeginRun();
        base.OnFrameworkInitializationCompleted();
    }

    private async void BeginRun()
    {
        long windowOpened = Stopwatch.GetTimestamp();
        if (preferencesSmoke)
        {
            await VerifyDesktopPreferences();
            return;
        }
        // Adapt the published window without editing production code or user settings.
        Call(Read<object>(window, "paletteControls"), "ShowPalette", BuiltInNesPalettes.Default.Colors);
        using Stream image = localRom is null
            ? new MemoryStream(BenchmarkFixture.MakeNromImage(pollController: controllerSmoke || gamepadSmoke || keyboardBindingsSmoke,
                showControllerInput: inputLatencyProbe))
            : File.OpenRead(localRom);
        Call(window, "LoadCartridge", image, localRom is null ? "Authored NROM benchmark" : Path.GetFileName(localRom));
        if (localRom is not null)
        {
            // Give the title screen time to start, then exercise controller reads during play.
            machine.QueueControllerButtons(1, ControllerButtons.Start, 42_954_545);
            machine.QueueControllerButtons(1, ControllerButtons.None, 51_545_454);
            machine.QueueControllerButtons(1, ControllerButtons.Right | ControllerButtons.B, 128_863_636);
            machine.QueueControllerButtons(1, ControllerButtons.None, 343_636_364);
        }
        object audio = Read<object>(window, "audioControls");
        if (deliveryWarmupSeconds != 0)
        {
            MeasureDelivery(audio, windowOpened);
            return;
        }
        if (scenario == "wav")
        {
            Read<ComboBox>(audio, "mode").SelectedIndex = 2;
            Directory.CreateDirectory("artifacts/performance/raw");
            string path = $"artifacts/performance/raw/benchmark-{Environment.ProcessId}-{Guid.NewGuid():N}.wav";
            Call(audio, "StartRecording", File.Open(path, FileMode.CreateNew, FileAccess.Write), Path.GetFileName(path));
        }
        else
            Console.Error.WriteLine(Read<TextBlock>(audio, "status").Text);
        if (integerScalingSmoke)
            await SetUpIntegerScalingSmokeTest();
        if (fullScreenSmoke)
            await EnterFullScreenForSmokeTest();
        if (integerScalingSmoke)
            await ExpectViewportScale(integerScaling: true);
        if (audioControlsSmoke)
        {
            _ = VerifyAudioControls(audio);
            return;
        }
        if (gamepadSmoke)
        {
            await VerifyGamepad();
            return;
        }
        if (keyboardBindingsSmoke)
        {
            await VerifyKeyboardBindings();
            return;
        }
        if (inputLatencyProbe)
        {
            try
            {
                machine.SetPacing(pacedControl);
                machine.Start();
                await InputLatencyProbe.Measure(window, machine, Read<object>(window, "display"),
                    TimeSpan.FromSeconds(inputWarmupSeconds));
                window.Close();
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(exception);
                ((IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!).Shutdown(1);
            }
            return;
        }

        var timeout = Stopwatch.StartNew();
        var poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        poll.Tick += async (_, _) =>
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
                startFrames = ReadFrames();
                startAudio = ReadAudio(audio);
            }
            if (trial is null || observation.MasterTransitions < start.MasterTransitions + (ulong)measuredEdges)
            {
                if (trial is not null && controllerSmoke)
                    ExerciseController(observation.MasterTransitions);
                return;
            }

            poll.Stop();
            machine.Pause();
            if (controllerSmoke)
                VerifyController();
            Call(window, "RefreshVideo");
            Call(window, "RefreshPresentation");
            var end = machine.GetPerformanceSnapshot();
            var endFrames = ReadFrames();
            var endAudio = ReadAudio(audio);
            if (fullScreenSmoke)
            {
                if (endFrames.Recorded <= startFrames.Recorded)
                    throw new InvalidOperationException("Avalonia did not record any full-screen game frames.");
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.F11 });
                await ExpectWindowState(WindowState.Maximized);
                Console.Error.WriteLine("Full-screen shortcuts, window restoration, game frames and controller input verified.");
                if (integerScalingSmoke)
                {
                    await ExpectViewportScale(integerScaling: true);
                    Console.Error.WriteLine($"Integer scaling and resize verified at {window.RenderScaling:P0} display scaling, including the small viewport calculation.");
                }
            }
            trial.Report(scenario, end.MasterTransitions - start.MasterTransitions,
                $"frames={end.GeneratedFrames - start.GeneratedFrames};submitted={endFrames.Submitted - startFrames.Submitted}"
                + $";drawLists={endFrames.Recorded - startFrames.Recorded}"
                + $";videoDrops={endFrames.Dropped - startFrames.Dropped};omitted={endFrames.Omitted - startFrames.Omitted}"
                + $";cpuCycles={end.CpuCycles - start.CpuCycles};ppuDots={end.PpuDots - start.PpuDots}"
                + $";pcm={endAudio.Samples - startAudio.Samples};dacDrops={endAudio.DacDrops - startAudio.DacDrops}"
                + $";pcmSkipped={endAudio.SkippedSamples - startAudio.SkippedSamples};audioOverruns={endAudio.Overruns - startAudio.Overruns}"
                + $";audioStreamShortfalls={endAudio.Shortfalls - startAudio.Shortfalls}"
                + $";estimatedMissingAudioSamples={endAudio.EstimatedMissing - startAudio.EstimatedMissing}"
                + $";peakAudioInputSamples={audio.GetType().GetProperty("PeakAudioQueuedSamples")!.GetValue(audio)}");
            Console.Error.WriteLine(Read<TextBlock>(audio, "status").Text);
            Console.Error.WriteLine(Read<TextBlock>(window, "presentationLoss").Text);
            window.Close();
        };
        machine.SetPacing(pacedControl);
        machine.Start();
        poll.Start();
    }

    private void MeasureDelivery(object audio, long windowOpened)
    {
        machine.SetPacing(pacedControl);
        DeliverySample powerOn = Sample();
        var opening = new DeliveryWindow(powerOn);
        DeliveryWindow? sustained = null;
        ulong warmupEdge = powerOn.Machine.MasterTransitions +
            (ulong)(deliveryWarmupSeconds * NtscTiming.NativeMasterTransitionsPerSecond);
        double? firstFrameMs = null;
        var poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        poll.Tick += (_, _) =>
        {
            DeliverySample sample = Sample();
            if (sample.Machine.PowerState != MachinePowerState.Running)
            {
                poll.Stop();
                Console.Error.WriteLine($"Delivery benchmark stopped at edge {sample.Machine.MasterTransitions}.");
                ((IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!).Shutdown(1);
                return;
            }

            double elapsedSeconds = Stopwatch.GetElapsedTime(powerOn.Timestamp, sample.Timestamp).TotalSeconds;
            if (firstFrameMs is null && sample.Submitted != powerOn.Submitted)
                firstFrameMs = elapsedSeconds * 1_000;
            if (elapsedSeconds < 5)
            {
                opening.Observe(sample);
                return;
            }
            if (sample.Machine.MasterTransitions >= warmupEdge && sustained is null)
                sustained = new DeliveryWindow(sample);
            if (!opening.Reported)
            {
                string startup = FormattableString.Invariant(
                    $"windowOpenedMs={Stopwatch.GetElapsedTime(managedStart, windowOpened).TotalMilliseconds:F1};readyToRunMs={Stopwatch.GetElapsedTime(managedStart, powerOn.Timestamp).TotalMilliseconds:F1};firstFrameObservedMs={firstFrameMs:F1}");
                opening.Report("startup", sample, startup);
            }
            if (sustained is null)
                return;
            if (sustained.ElapsedSeconds(sample) < measuredEdges)
            {
                sustained.Observe(sample);
                return;
            }
            poll.Stop();
            sustained.Report("sustained", sample, $"warmupSimulatedSeconds={deliveryWarmupSeconds}");
            window.Close();
        };
        machine.Start();
        poll.Start();

        DeliverySample Sample()
        {
            var snapshot = machine.GetPerformanceSnapshot();
            long timestamp = Stopwatch.GetTimestamp();
            var frames = ReadFrames();
            var counters = ReadAudio(audio);
            object? output = Read<object?>(audio, "audioOutput");
            int? queued = output is null ? null : (int)output.GetType().GetMethod("QueuedSamples", Private)!.Invoke(output, null)!;
            return new(timestamp, snapshot, frames.Submitted, frames.Recorded, frames.Dropped, frames.Omitted,
                counters.Samples, counters.DacDrops, counters.SkippedSamples, counters.Overruns,
                counters.Shortfalls, counters.EstimatedMissing, queued);
        }
    }

    private (ulong Submitted, ulong Recorded, ulong Dropped, ulong Omitted) ReadFrames()
    {
        object display = Read<object>(window, "display");
        Type type = display.GetType();
        return ((ulong)type.GetProperty("SubmittedFrames")!.GetValue(display)!,
            (ulong)type.GetProperty("RecordedFrames")!.GetValue(display)!,
            Read<ulong>(window, "droppedVideoFrames"), Read<ulong>(window, "omittedDisplayFrames"));
    }

    private static (long Samples, ulong DacDrops, ulong SkippedSamples, ulong Overruns, ulong Shortfalls, ulong EstimatedMissing)
        ReadAudio(object audio)
    {
        return (Read<long>(audio, "submittedSamples"), ReadCounter("DroppedDacRecords"), ReadCounter("SkippedPcmSamples"),
            ReadCounter("AudioQueueOverruns"), ReadCounter("AudioStreamShortfalls"), ReadCounter("EstimatedMissingAudioSamples"));

        ulong ReadCounter(string name) => (ulong)audio.GetType().GetProperty(name)!.GetValue(audio)!;
    }

    private void ExerciseController(ulong edge)
    {
        if (controllerPressEdge == 0 && edge >= start.MasterTransitions + 1_000_000)
        {
            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right });
            controllerPressEdge = edge;
        }
        else if (controllerPressEdge != 0 && !controllerReleased && edge >= controllerPressEdge + 1_500_000)
        {
            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Right });
            controllerReleased = true;
        }
    }

    private void VerifyController()
    {
        IReadOnlyList<ScheduledInput> inputs = machine.GetInputSchedule();
        if (inputs is not [var press, var release] || press.ControllerPort != 1 || release.ControllerPort != 1 ||
            press.Buttons != ControllerButtons.Right || release.Buttons != ControllerButtons.None ||
            press.TargetEdge >= release.TargetEdge || release.TargetEdge > machine.GetState().Edge)
            throw new InvalidOperationException("The game window did not admit and apply both keyboard transitions.");
        IReadOnlyList<byte> buttons = machine.InspectPhysicalMemory(MemoryRegion.Wram, 0x80, 2).Bytes;
        if (buttons[0] != 0 || (buttons[1] & 1) == 0)
            throw new InvalidOperationException("The running ROM did not read Right and its release from the controller port.");
        Console.Error.WriteLine($"The running ROM read player 1 Right and its release. Input edges {press.TargetEdge} and {release.TargetEdge}.");
    }

    private async Task VerifyGamepad()
    {
        try
        {
            if (Read<object?>(window, "gamepad") is null)
                throw new InvalidOperationException(Read<TextBlock>(window, "message").Text);

            machine.SetPacing(pacedControl);
            machine.Start();
            window.Activate();
            var expected = new List<ControllerButtons>();
            using (var pad = new VirtualGamepad())
            {
                pad.Press(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT);
                pad.Press(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST);
                await ExpectPadState(ControllerButtons.Right | ControllerButtons.B);
                await WaitFor(() => ReadButtonHistory() == 0x41, "The ROM did not read Right and B.");
                window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Right });
            }
            await ExpectPadState(ControllerButtons.Right);
            window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Right });
            await ExpectPadState(ControllerButtons.None);

            using (var pad = new VirtualGamepad())
            {
                pad.Press(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH);
                await ExpectPadState(ControllerButtons.A);
                await WaitFor(() => ReadButtonHistory() == 0xC1, "The ROM did not read A after reconnecting.");

                var otherWindow = new Window { Title = "Gamepad focus test", Width = 240, Height = 160 };
                otherWindow.Show(window);
                try
                {
                    otherWindow.Activate();
                    await ExpectPadState(ControllerButtons.None);
                    if (window.IsActive)
                        throw new InvalidOperationException("The game window kept focus.");
                    await Task.Delay(100);
                    if (machine.GetInputSchedule().Count != expected.Count)
                        throw new InvalidOperationException("The game window accepted gamepad input while inactive.");
                }
                finally
                {
                    otherWindow.Close();
                }
                window.Activate();
                await ExpectPadState(ControllerButtons.A);

                pad.Press(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK);
                pad.Press(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START);
                pad.Press(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP);
                pad.Press(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN);
                pad.Press(SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT);
                await ExpectPadState(ControllerButtons.A | ControllerButtons.Select | ControllerButtons.Start
                    | ControllerButtons.Up | ControllerButtons.Down | ControllerButtons.Left);
                await WaitFor(() => ReadButtonHistory() == 0xFF, "The ROM did not read all mapped buttons.");
            }
            await ExpectPadState(ControllerButtons.None);
            await WaitFor(() => machine.InspectPhysicalMemory(MemoryRegion.Wram, 0x80, 1).Bytes[0] == 0,
                "The ROM did not read a neutral controller after disconnect.");

            Console.Error.WriteLine("SDL gamepad hotplug, mapped buttons, shared keyboard input, focus and disconnect release verified.");
            window.Close();

            byte ReadButtonHistory() => machine.InspectPhysicalMemory(MemoryRegion.Wram, 0x81, 1).Bytes[0];

            async Task ExpectPadState(ControllerButtons buttons)
            {
                expected.Add(buttons);
                await WaitFor(() => machine.GetInputSchedule().Count >= expected.Count,
                    $"Player 1 did not receive {buttons}. Window active: {window.IsActive}.");
                IReadOnlyList<ScheduledInput> actual = machine.GetInputSchedule();
                if (actual.Any(input => input.ControllerPort != 1) || !actual.Select(input => input.Buttons).SequenceEqual(expected))
                    throw new InvalidOperationException($"Unexpected controller states: {string.Join(", ", actual.Select(input => input.Buttons))}.");
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            ((IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!).Shutdown(1);
        }

        static async Task WaitFor(Func<bool> ready, string error)
        {
            var timeout = Stopwatch.StartNew();
            while (!ready())
            {
                if (timeout.Elapsed >= TimeSpan.FromSeconds(5))
                    throw new InvalidOperationException(error);
                await Task.Delay(10);
            }
        }
    }

    private async Task VerifyKeyboardBindings()
    {
        var desktop = (IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!;
        try
        {
            machine.SetPacing(pacedControl);
            machine.Start();
            var header = (StackPanel)((DockPanel)window.Content!).Children[0];
            var toolbar = header.Children.OfType<WrapPanel>().First();
            var settings = toolbar.Children.OfType<Button>().Single(button => Equals(button.Content, "Keyboard…"));
            Press(window, Key.Right);
            Window dialog = OpenEditor();
            var choices = Read<Dictionary<ControllerButtons, Button>>(dialog, "buttons");
            Click(choices[ControllerButtons.A]);
            Press(dialog, Key.X);
            if (!Read<TextBlock>(dialog, "message").Text!.Contains("already assigned", StringComparison.Ordinal))
                throw new InvalidOperationException("The editor accepted a duplicate binding.");
            Press(dialog, Key.F11);
            if (!Read<TextBlock>(dialog, "message").Text!.Contains("F11", StringComparison.Ordinal))
                throw new InvalidOperationException("The editor accepted the fullscreen shortcut.");
            Press(dialog, Key.K);
            Click(EditorButton(dialog, "Save"));
            await WaitFor(() => File.Exists(keyboardSettings), "The editor did not save the binding.");
            string saved = File.ReadAllText(keyboardSettings);

            Press(window, Key.Z);
            Release(window, Key.Z);
            Press(window, Key.K);
            await WaitFor(() => (machine.InspectPhysicalMemory(MemoryRegion.Wram, 0x81, 1).Bytes[0] & 0x80) != 0,
                "The ROM did not read A from the remapped key.");
            Release(window, Key.K);
            if (!machine.GetInputSchedule().Select(input => input.Buttons)
                .SequenceEqual([ControllerButtons.Right, ControllerButtons.None, ControllerButtons.A, ControllerButtons.None]))
                throw new InvalidOperationException("The window did not use the new A binding and release.");

            dialog = OpenEditor();
            Click(EditorButton(dialog, "Restore defaults"));
            Click(EditorButton(dialog, "Cancel"));
            await Task.Delay(50);
            if (File.ReadAllText(keyboardSettings) != saved || !KeySummary(window).Contains("A K", StringComparison.Ordinal))
                throw new InvalidOperationException("Cancel changed the applied keyboard bindings.");

            VerifyReloaded("A K");

            dialog = OpenEditor();
            Click(EditorButton(dialog, "Restore defaults"));
            Click(EditorButton(dialog, "Save"));
            await WaitFor(() => KeySummary(window).Contains("A Z", StringComparison.Ordinal) && File.ReadAllText(keyboardSettings) != saved,
                "Restore defaults did not save the default binding.");
            File.WriteAllText(keyboardSettings, "{\"A\":\"K\"}");
            VerifyReloaded("A Z");
            Console.Error.WriteLine("Keyboard remap, held-key release, duplicate and shortcut checks, ROM input, cancel, reload and default recovery verified.");
            window.Close();

            void VerifyReloaded(string expected)
            {
                var reopened = (Window)Activator.CreateInstance(window.GetType(), [null, keyboardSettings, desktopSettings])!;
                try
                {
                    if (!KeySummary(reopened).Contains(expected, StringComparison.Ordinal))
                        throw new InvalidOperationException($"A new window did not restore the binding {expected}.");
                }
                finally { reopened.Close(); }
            }

            Window OpenEditor()
            {
                Click(settings);
                return desktop.Windows.Single(candidate => candidate.Title == "Player 1 keyboard");
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            desktop.Shutdown(1);
        }
        finally
        {
            File.Delete(keyboardSettings);
        }

        static string KeySummary(Window owner) => Read<TextBlock>(owner, "keyboardSummary").Text!;
        static Button EditorButton(Window dialog, string label) => ((StackPanel)dialog.Content!).Children
            .OfType<StackPanel>().Single().Children.OfType<Button>().Single(button => Equals(button.Content, label));
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static void Press(Window owner, Key key) => owner.RaiseEvent(new KeyEventArgs { Key = key, RoutedEvent = InputElement.KeyDownEvent });
        static void Release(Window owner, Key key) => owner.RaiseEvent(new KeyEventArgs { Key = key, RoutedEvent = InputElement.KeyUpEvent });

        static async Task WaitFor(Func<bool> ready, string error)
        {
            var timeout = Stopwatch.StartNew();
            while (!ready())
            {
                if (timeout.Elapsed >= TimeSpan.FromSeconds(5))
                    throw new InvalidOperationException(error);
                await Task.Delay(10);
            }
        }
    }

    private async Task VerifyDesktopPreferences()
    {
        try
        {
            Window edited = CreateWindow();
            edited.Show(window);
            edited.Width = 936;
            edited.Height = 785;
            await WaitFor(() => edited.ClientSize.Width >= 933 && edited.ClientSize.Height >= 782,
                "The normal window size did not update.");
            Size expectedSize = edited.ClientSize;
            object audio = Read<object>(edited, "audioControls");
            Read<Slider>(audio, "volume").Value = 43;
            Read<CheckBox>(audio, "mute").IsChecked = true;
            Read<ComboBox>(edited, "speed").SelectedIndex = 2;
            IntegerScaling(edited).IsChecked = true;
            edited.WindowState = WindowState.Maximized;
            await WaitFor(() => edited.WindowState == WindowState.Maximized, "The window did not maximize.");
            edited.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.F11 });
            await WaitFor(() => edited.WindowState == WindowState.FullScreen, "The window did not enter fullscreen.");
            edited.Close();

            Window restored = CreateWindow();
            object restoredAudio = Read<object>(restored, "audioControls");
            if (restored.Width != expectedSize.Width || restored.Height != expectedSize.Height
                || IntegerScaling(restored).IsChecked != true
                || Read<Slider>(restoredAudio, "volume").Value != 43 || Read<CheckBox>(restoredAudio, "mute").IsChecked != true
                || Read<NesMachine>(restored, "machine").GetControlSnapshot().TargetMasterEdgesPerSecond != NtscTiming.NativeMasterTransitionsPerSecond / 2)
                throw new InvalidOperationException($"Desktop preferences did not round-trip. Expected size {expectedSize}, "
                    + $"restored {restored.Width}×{restored.Height} {restored.WindowState}. Saved file: {File.ReadAllText(desktopSettings)}");
            restored.Show(window);
            await WaitFor(() => restored.WindowState == WindowState.Maximized, "The restored window did not maximize.");
            restored.WindowState = WindowState.Normal;
            await WaitFor(() => restored.WindowState == WindowState.Normal && restored.ClientSize == expectedSize,
                "Leaving maximized mode did not restore the saved normal size.");
            restored.Close();

            File.WriteAllText(desktopSettings, "{\"Volume\":200,\"Speed\":-2,\"Width\":1,\"Height\":-3,\"IntegerScaling\":true}");
            Window recovered = CreateWindow();
            if (recovered.Width != 820 || recovered.Height != 730 || recovered.WindowState != WindowState.Normal
                || IntegerScaling(recovered).IsChecked != true || Read<ComboBox>(recovered, "speed").SelectedIndex != 1
                || Read<Slider>(Read<object>(recovered, "audioControls"), "volume").Value != 100)
                throw new InvalidOperationException("Invalid desktop preferences did not recover field by field.");
            recovered.Close();

            Console.Error.WriteLine("Volume, mute, speed, scaling, normal size, maximized state and default recovery verified.");
            window.Close();
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            ((IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!).Shutdown(1);
        }

        Window CreateWindow() => (Window)Activator.CreateInstance(window.GetType(), [null, keyboardSettings, desktopSettings])!;
        static CheckBox IntegerScaling(Window owner) => ((StackPanel)((DockPanel)owner.Content!).Children[0]).Children
            .OfType<WrapPanel>().SelectMany(panel => panel.Children.OfType<CheckBox>())
            .Single(checkBox => Equals(checkBox.Content, "Integer scaling"));

        static async Task WaitFor(Func<bool> ready, string error)
        {
            var timeout = Stopwatch.StartNew();
            while (!ready())
            {
                if (timeout.Elapsed >= TimeSpan.FromSeconds(5))
                    throw new InvalidOperationException(error);
                await Task.Delay(10);
            }
        }
    }

    private async Task EnterFullScreenForSmokeTest()
    {
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.F11 });
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.F11 });
        await ExpectWindowState(WindowState.Normal);
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.F11 });
        await ExpectWindowState(WindowState.FullScreen);
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
        await ExpectWindowState(WindowState.Normal);

        window.WindowState = WindowState.Maximized;
        await ExpectWindowState(WindowState.Maximized);
        var page = (DockPanel)window.Content!;
        var header = (StackPanel)page.Children[0];
        header.Children.OfType<WrapPanel>()
            .SelectMany(panel => panel.Children.OfType<Button>())
            .Single(button => Equals(button.Content, "Full screen"))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await ExpectWindowState(WindowState.FullScreen);
    }

    private async Task SetUpIntegerScalingSmokeTest()
    {
        var page = (DockPanel)window.Content!;
        var header = (StackPanel)page.Children[0];
        var viewport = (Border)page.Children[^1];
        var toggle = header.Children.OfType<WrapPanel>()
            .SelectMany(panel => panel.Children.OfType<CheckBox>())
            .Single(checkBox => Equals(checkBox.Content, "Integer scaling"));
        if (toggle.IsChecked != false)
            throw new InvalidOperationException("The game window did not default to fit scaling.");

        MethodInfo destination = viewport.GetType().GetMethod("GetIntegerDestination", BindingFlags.Static | BindingFlags.NonPublic)!;
        if (!Equals(destination.Invoke(null, [new Size(900, 700), 1.25]), new Rect(178 / 1.25, 77 / 1.25, 768 / 1.25, 720 / 1.25))
            || destination.Invoke(null, [new Size(200, 500), 1.25]) is not null)
            throw new InvalidOperationException("Integer scaling should center the largest whole scale in display pixels and fall back below 1×.");

        machine.StepEdges(WarmupEdges);
        Call(window, "RefreshVideo");
        Call(window, "RefreshPresentation");
        await ExpectViewportScale(integerScaling: false);
        toggle.IsChecked = true;
        await ExpectViewportScale(integerScaling: true);
        Size previousSize = viewport.Bounds.Size;
        window.Width += 61;
        window.Height += 109;
        await ExpectViewportScale(integerScaling: true, previousSize);
        toggle.IsChecked = false;
        await ExpectViewportScale(integerScaling: false);
        toggle.IsChecked = true;
    }

    private async Task ExpectViewportScale(bool integerScaling, Size? previousSize = null)
    {
        var viewport = (Border)((DockPanel)window.Content!).Children[^1];
        var timeout = Stopwatch.StartNew();
        while (!MatchesScale())
        {
            if (timeout.Elapsed >= TimeSpan.FromSeconds(3))
                throw new InvalidOperationException($"Unexpected image bounds {viewport.Child!.Bounds} in viewport {viewport.Bounds}.");
            await Task.Delay(10);
        }

        bool MatchesScale()
        {
            if (!viewport.IsArrangeValid || viewport.Bounds.Width <= 0 || viewport.Bounds.Height <= 0
                || viewport.Bounds.Size == previousSize)
                return false;
            Rect image = viewport.Child!.Bounds;
            double dpiScale = window.RenderScaling;
            double viewportWidth = Math.Round(viewport.Bounds.Width * dpiScale);
            double viewportHeight = Math.Round(viewport.Bounds.Height * dpiScale);
            double fit = Math.Min(viewportWidth / VideoFrame.Width, viewportHeight / VideoFrame.Height);
            if (!integerScaling || fit < 1)
                return Math.Abs(image.Width * dpiScale - VideoFrame.Width * fit) <= 1
                    && Math.Abs(image.Height * dpiScale - VideoFrame.Height * fit) <= 1;

            double scale = Math.Floor(fit);
            double expectedWidth = VideoFrame.Width * scale;
            double expectedHeight = VideoFrame.Height * scale;
            return Close(image.Width * dpiScale, expectedWidth) && Close(image.Height * dpiScale, expectedHeight)
                && Close(image.X * dpiScale, Math.Floor((viewportWidth - expectedWidth) / 2))
                && Close(image.Y * dpiScale, Math.Floor((viewportHeight - expectedHeight) / 2));
        }

        static bool Close(double actual, double expected) => Math.Abs(actual - expected) < 0.001;
    }

    private async Task ExpectWindowState(WindowState expected)
    {
        var page = (DockPanel)window.Content!;
        bool fullScreen = expected == WindowState.FullScreen;
        var timeout = Stopwatch.StartNew();
        while (window.WindowState != expected || page.Children[0].IsVisible == fullScreen
            || page.Children[1].IsVisible == fullScreen || (page.Margin == default) != fullScreen)
        {
            if (timeout.Elapsed >= TimeSpan.FromSeconds(3))
                throw new InvalidOperationException($"The game window did not transition to {expected}. Current state is {window.WindowState}.");
            await Task.Delay(10);
        }
    }

    private async Task VerifyAudioControls(object audio)
    {
        try
        {
            if (scenario != "game")
                throw new InvalidOperationException("The audio-controls smoke test uses live audio in game mode.");

            Call(window, "ToggleRun");
            await WaitForPlayback();
            var volume = Read<Slider>(audio, "volume");
            var mute = Read<CheckBox>(audio, "mute");
            volume.Value = 40;
            ExpectGain(0.4f);
            mute.IsChecked = true;
            ExpectGain(0);
            volume.Value = 65;
            ExpectGain(0);
            mute.IsChecked = false;
            ExpectGain(0.65f);
            Call(window, "ToggleRun");
            if (machine.GetState().PowerState != MachinePowerState.Paused)
                throw new InvalidOperationException("The console did not pause.");
            ExpectClearedPlayback();

            var speed = Read<ComboBox>(window, "speed");
            long previousSamples = ReadAudio(audio).Samples;
            speed.SelectedIndex = 2;
            Call(window, "ToggleRun");
            ulong resumedAt = machine.GetState().Edge;
            await Task.Delay(250);
            if (machine.GetState().Edge <= resumedAt || ReadAudio(audio).Samples != previousSamples)
                throw new InvalidOperationException("Half speed should advance emulation with live audio muted.");
            ExpectClearedPlayback();

            speed.SelectedIndex = 1;
            await WaitForPlayback();
            Call(window, "ResetConsole");
            ExpectClearedPlayback();
            if (machine.GetInputSchedule().LastOrDefault()?.Kind != MachineInputKind.WarmReset)
                throw new InvalidOperationException("The console did not queue a warm reset.");
            await WaitForPlayback();

            ObservationReader<VideoFrame> oldVideo = Read<ObservationReader<VideoFrame>>(window, "video");
            Call(window, "TogglePower");
            if (machine.GetState().PowerState != MachinePowerState.Off || Read<object?>(audio, "audioOutput") is not null)
                throw new InvalidOperationException("Power-off should close the SDL stream.");
            if (!oldVideo.ReadAvailable().Closed || await oldVideo.WaitToReadAsync())
                throw new InvalidOperationException("Power-off should close the video reader.");
            Call(window, "TogglePower");
            if (Read<ObservationReader<VideoFrame>>(window, "video") == oldVideo)
                throw new InvalidOperationException("A fresh session should open a new video reader.");
            ExpectGain(0.65f);
            Console.Error.WriteLine("Native audio, volume, mute, pause, half speed, resume, warm reset and power cycle verified.");
            window.Close();
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            ((IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!).Shutdown(1);
        }

        bool DeviceRunning() => Read<object?>(audio, "audioOutput") is object output && Read<bool>(output, "running");

        void ExpectGain(float expected)
        {
            object? output = Read<object?>(audio, "audioOutput");
            float? actual = (float?)output?.GetType().GetProperty("Gain")!.GetValue(output);
            if (actual != expected)
                throw new InvalidOperationException($"Expected SDL gain {expected}, got {actual}.");
        }

        void ExpectClearedPlayback()
        {
            if (DeviceRunning() || Read<object?>(audio, "playback") is not null)
                throw new InvalidOperationException("The game window left live playback active.");
        }

        async Task WaitForPlayback()
        {
            var timeout = Stopwatch.StartNew();
            while (!DeviceRunning() && timeout.Elapsed < TimeSpan.FromSeconds(5))
                await Task.Delay(10);
            if (!DeviceRunning())
                throw new InvalidOperationException("SDL did not start live playback.");
        }
    }

    private static T Read<T>(object target, string field) => (T)target.GetType().GetField(field, Private)!.GetValue(target)!;
    private static void Call(object target, string method, params object[] args) =>
        target.GetType().GetMethod(method, Private)!.Invoke(target, args);
}
