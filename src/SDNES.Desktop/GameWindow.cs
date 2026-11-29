using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SDNES.Cartridges;
using SDNES.Observation;
using SDNES.Presentation;

namespace SDNES.Desktop;

internal sealed class GameWindow : Window
{
    private readonly NesMachine machine = new();
    private readonly GameDisplay display = new();
    private readonly TextBlock cartridgeLabel = new() { Text = "No cartridge loaded" };
    private readonly TextBlock machineStatus = new();
    private readonly GameAudioControls audioControls;
    private readonly GamePerformanceReadout performance = new();
    private readonly TextBlock presentationLoss = new() { IsVisible = false, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock controllerStatus = new() { Text = "Player 1 · No buttons held" };
    private readonly TextBlock keyboardSummary = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock message = new() { TextWrapping = TextWrapping.Wrap };
    private readonly DispatcherTimer refresh = new() { Interval = TimeSpan.FromMilliseconds(8) };
    private readonly Button load = new() { Content = "Load cartridge…" };
    private readonly Button keyboard = new() { Content = "Keyboard…" };
    private readonly Button power;
    private readonly Button run;
    private readonly Button reset;
    private readonly Button stepCpu;
    private readonly Button stepDot;
    private readonly ComboBox speed = new()
    {
        ItemsSource = new[] { "Uncapped", "Native NTSC", "Half speed", "Quarter speed", "Custom pacing" },
        SelectedIndex = 1
    };
    private readonly GamePaletteControls paletteControls;
    private readonly string keyboardPreferencePath;
    private readonly string desktopPreferencePath;
    private readonly DesktopPreferences startupPreferences;
    private KeyboardBindings keyboardBindings;
    private ObservationReader<VideoFrame>? video;
    private GameControllerInput? controller;
    private LiveGamepadInput? gamepad;
    private ControllerButtons keyboardButtons;
    private ControllerButtons gamepadButtons;
    private ulong droppedVideoFrames;
    private ulong omittedDisplayFrames;
    private (MachinePowerState Power, bool Cartridge, double? Pacing)? displayedControls;
    private (ulong Video, ulong Omitted, ulong Dac, ulong Pcm, ulong Queue, ulong Shortfalls) displayedLoss;
    private WindowState windowedState = WindowState.Normal;
    private Size normalWindowSize;
    private int selectedSpeed;
    private bool showingPacing;
    private bool closed;

    public GameWindow(string? initialImage, string? keyboardPreferencePath = null, string? desktopPreferencePath = null)
    {
        Title = "SD-NES-Turbo";
        MinWidth = DesktopPreferences.MinimumWidth;
        MinHeight = DesktopPreferences.MinimumHeight;
        this.desktopPreferencePath = desktopPreferencePath ?? DesktopSettings.PathFor("desktop.json");
        try
        {
            startupPreferences = DesktopPreferences.Load(this.desktopPreferencePath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            startupPreferences = new DesktopPreferences();
            message.Text = $"Using default desktop preferences. {exception.Message}";
        }
        Width = startupPreferences.Width;
        Height = startupPreferences.Height;
        normalWindowSize = new Size(Width, Height);
        selectedSpeed = startupPreferences.Speed;
        this.keyboardPreferencePath = keyboardPreferencePath ?? DesktopSettings.PathFor("keyboard.json");
        try
        {
            keyboardBindings = KeyboardBindings.Load(this.keyboardPreferencePath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            keyboardBindings = KeyboardBindings.Defaults();
            message.Text = $"Using default keyboard bindings. {exception.Message}";
        }
        ShowKeyboardSummary();

        power = MakeButton("Power on", TogglePower);
        run = MakeButton("Run", ToggleRun);
        reset = MakeButton("Reset", ResetConsole);
        stepCpu = MakeButton("Step CPU", () => machine.StepCpuCycle());
        stepDot = MakeButton("Step PPU", () => machine.StepPpuDot());
        load.Click += PickCartridge;
        machine.SetPacing(PacingForSpeed(selectedSpeed));

        speed.SelectionChanged += (_, _) =>
        {
            if (!showingPacing && speed.SelectedIndex is >= 0 and < 4)
            {
                selectedSpeed = speed.SelectedIndex;
                ApplyControl(() => machine.SetPacing(PacingForSpeed(selectedSpeed)));
            }
        };
        var toolbar = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        var fullScreen = new Button { Content = "Full screen" };
        ToolTip.SetTip(fullScreen, "Press F11 to toggle full screen. Press Esc to return.");
        fullScreen.Click += (_, _) => ToggleFullScreen();
        var integerScaling = new CheckBox { Content = "Integer scaling", IsChecked = startupPreferences.IntegerScaling };
        ToolTip.SetTip(integerScaling, "Use an exact whole-number pixel scale whenever it fits.");
        keyboard.GotFocus += (_, _) => ReleaseKeyboard();
        keyboard.Click += async (_, _) => await EditKeyboardBindings();
        foreach (Control control in new Control[] { load, power, run, reset, stepCpu, stepDot, speed, fullScreen, integerScaling, keyboard })
            toolbar.Children.Add(control);

        var page = new DockPanel { Margin = new Thickness(16) };
        var header = new StackPanel { Spacing = 8, Margin = new Thickness(0, 0, 0, 12) };
        header.Children.Add(cartridgeLabel);
        header.Children.Add(toolbar);
        paletteControls = new GamePaletteControls(this, message);
        paletteControls.PaletteChanged += () => display.Recolor(paletteControls.SelectedPalette);
        paletteControls.GotFocus += (_, _) => ReleaseKeyboard();
        header.Children.Add(paletteControls);
        DockPanel.SetDock(header, Dock.Top);
        page.Children.Add(header);

        var footer = new StackPanel { Spacing = 4, Margin = new Thickness(0, 12, 0, 0) };
        footer.Children.Add(machineStatus);
        footer.Children.Add(performance);
        footer.Children.Add(keyboardSummary);
        footer.Children.Add(controllerStatus);
        audioControls = new GameAudioControls(this, machine, startupPreferences.Volume, startupPreferences.Muted);
        audioControls.GotFocus += (_, _) => ReleaseKeyboard();
        footer.Children.Add(audioControls);
        footer.Children.Add(presentationLoss);
        footer.Children.Add(message);
        DockPanel.SetDock(footer, Dock.Bottom);
        page.Children.Add(footer);
        var screen = new GameViewport { Background = Brushes.Black, Child = display.View, UseLayoutRounding = true };
        screen.SetIntegerScaling(startupPreferences.IntegerScaling);
        integerScaling.IsCheckedChanged += (_, _) => screen.SetIntegerScaling(integerScaling.IsChecked == true);
        ScalingChanged += (_, _) => screen.InvalidateArrange();
        screen.PointerPressed += (_, _) => display.View.Focus();
        page.Children.Add(screen);
        Content = page;

        PropertyChanged += (_, change) =>
        {
            if (change.Property == ClientSizeProperty && WindowState == WindowState.Normal
                && ClientSize.Width >= MinWidth && ClientSize.Height >= MinHeight)
                normalWindowSize = ClientSize;
            if (change.Property != WindowStateProperty)
                return;
            if (WindowState is WindowState.Normal or WindowState.Maximized)
                windowedState = WindowState;
            bool isFullScreen = WindowState == WindowState.FullScreen;
            header.IsVisible = footer.IsVisible = !isFullScreen;
            page.Margin = isFullScreen ? default : new Thickness(16);
            if (isFullScreen)
                display.View.Focus();
        };
        AddHandler(KeyDownEvent, HandleKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, HandleKeyUp, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => UpdateController(ControllerButtons.None, ControllerButtons.None, "Released all");
        Opened += (_, _) =>
        {
            if (startupPreferences.Maximized)
            {
                // Establish the normal bounds with the window manager first.
                Dispatcher.Post(() =>
                {
                    if (!closed)
                        WindowState = WindowState.Maximized;
                }, DispatcherPriority.Background);
            }
            if (!string.IsNullOrWhiteSpace(initialImage))
                ApplyControl(() =>
                {
                    using FileStream stream = File.OpenRead(initialImage);
                    LoadCartridge(stream, Path.GetFileName(initialImage));
                });
            try
            {
                gamepad = new LiveGamepadInput();
            }
            catch (Exception exception) when (exception is InvalidOperationException or DllNotFoundException
                or BadImageFormatException or EntryPointNotFoundException)
            {
                if (string.IsNullOrEmpty(message.Text))
                    message.Text = $"Gamepad input unavailable · {exception.Message}";
            }
            refresh.Start();
        };
        refresh.Tick += (_, _) => RefreshPresentation();
        Closed += (_, _) =>
        {
            closed = true;
            refresh.Stop();
            SaveDesktopPreferences(integerScaling.IsChecked == true);
            gamepad?.Dispose();
            ClosePresentation();
            machine.Dispose();
        };
        ShowMachineState(machine.GetControlSnapshot());
    }

    private Button MakeButton(string label, Action action)
    {
        var button = new Button { Content = label };
        button.Click += (_, _) => ApplyControl(action);
        return button;
    }

    private static double? PacingForSpeed(int preset) => preset switch
    {
        1 => NtscTiming.NativeMasterTransitionsPerSecond,
        2 => NtscTiming.NativeMasterTransitionsPerSecond / 2,
        3 => NtscTiming.NativeMasterTransitionsPerSecond / 4,
        _ => null
    };

    private void SaveDesktopPreferences(bool integerScaling)
    {
        var preferences = new DesktopPreferences
        {
            Volume = audioControls.Volume,
            Muted = audioControls.Muted,
            Speed = selectedSpeed,
            IntegerScaling = integerScaling,
            Width = normalWindowSize.Width,
            Height = normalWindowSize.Height,
            Maximized = windowedState == WindowState.Maximized
        };
        if (preferences == startupPreferences)
            return;

        try
        {
            DesktopSettings.WriteJson(desktopPreferencePath, preferences);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Could not save desktop preferences. {0}", exception.Message);
        }
    }

    private async void PickCartridge(object? sender, RoutedEventArgs args)
    {
        load.IsEnabled = false;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Load a local NROM cartridge",
                FileTypeFilter = [new FilePickerFileType("NES cartridge") { Patterns = ["*.nes"] }]
            });
            if (closed || files.Count == 0)
                return;

            using IStorageFile file = files[0];
            await using Stream stream = await file.OpenReadAsync();
            if (!closed)
                LoadCartridge(stream, file.Name);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            message.Text = exception.Message;
        }
        finally
        {
            load.IsEnabled = true;
            if (!closed)
                ShowMachineState(machine.GetControlSnapshot());
        }
    }

    private void LoadCartridge(Stream stream, string name)
    {
        NromCartridge cartridge = CartridgeImageLoader.Load(stream);
        machine.PowerOff();
        ClosePresentation();
        machine.InsertCartridge(cartridge);
        cartridgeLabel.Text = $"{name} · {cartridge.Variant} · {cartridge.Mirroring} mirroring";
        message.Text = "";
        PowerOn();
    }

    private void TogglePower()
    {
        if (machine.GetState().PowerState == MachinePowerState.Off)
            PowerOn();
        else
        {
            machine.PowerOff();
            ClosePresentation();
        }
    }

    private void PowerOn()
    {
        machine.PowerOn();
        video = machine.OpenVideoFrameReader(3);
        PresentVideo(video);
        controller = new GameControllerInput(machine, 1);
        audioControls.OpenSession();
    }

    private void ToggleRun()
    {
        if (machine.GetState().PowerState == MachinePowerState.Running)
        {
            machine.Pause();
            audioControls.ClearLiveAudio();
        }
        else
            machine.Start();
    }

    private void ResetConsole()
    {
        machine.QueueReset();
        audioControls.ClearLiveAudio();
    }

    private void RefreshPresentation()
    {
        MachineControlSnapshot snapshot = machine.GetControlSnapshot();
        if (gamepad is not null && IsActive
            && snapshot.State.PowerState is MachinePowerState.Running or MachinePowerState.Paused)
            UpdateController(keyboardButtons, gamepad.Poll(), "Gamepad");

        audioControls.Refresh(snapshot);
        ShowPresentationLoss();
        ShowMachineState(snapshot);
    }

    private void RefreshVideo()
    {
        if (video is not null)
        {
            ObservationBatch<VideoFrame> batch = video.ReadAvailable();
            droppedVideoFrames = batch.DroppedCount;
            IReadOnlyList<VideoFrame> frames = batch.Records;
            if (frames.Count != 0)
            {
                omittedDisplayFrames += (ulong)(frames.Count - 1);
                display.SubmitFrame(frames[^1], paletteControls.SelectedPalette);
            }
        }
    }

    private async void PresentVideo(ObservationReader<VideoFrame> reader)
    {
        while (await reader.WaitToReadAsync())
        {
            // Even when the runner keeps the buffer full, allow rendering and
            // input before draining another batch.
            await Dispatcher.Yield(DispatcherPriority.Background);
            if (video != reader)
                return;
            RefreshVideo();
        }
    }

    private void ShowPresentationLoss()
    {
        var currentLoss = (droppedVideoFrames, omittedDisplayFrames, audioControls.DroppedDacRecords,
            audioControls.SkippedPcmSamples, audioControls.AudioQueueOverruns, audioControls.AudioStreamShortfalls);
        if (currentLoss == displayedLoss)
            return;
        displayedLoss = currentLoss;

        var losses = new List<string>();
        if (droppedVideoFrames != 0)
            losses.Add($"Video frames dropped {droppedVideoFrames:N0}");
        if (omittedDisplayFrames != 0)
            losses.Add($"Display frames omitted {omittedDisplayFrames:N0}");
        if (audioControls.DroppedDacRecords != 0)
            losses.Add($"DAC records dropped {audioControls.DroppedDacRecords:N0}");
        if (audioControls.SkippedPcmSamples != 0)
            losses.Add($"Stale PCM samples skipped {audioControls.SkippedPcmSamples:N0}");
        if (audioControls.AudioQueueOverruns != 0)
            losses.Add($"Audio queue overruns {audioControls.AudioQueueOverruns:N0}");
        if (audioControls.AudioStreamShortfalls != 0)
            losses.Add($"Audio stream shortfalls {audioControls.AudioStreamShortfalls:N0}");
        presentationLoss.Text = string.Join(" · ", losses);
        presentationLoss.IsVisible = losses.Count != 0;
    }

    private void ShowMachineState(MachineControlSnapshot snapshot)
    {
        MachineState state = snapshot.State;
        if (state.PowerState == MachinePowerState.Faulted && WindowState == WindowState.FullScreen)
            ToggleFullScreen();
        performance.Refresh(machine, snapshot);
        var controls = (state.PowerState, snapshot.CartridgeInserted, snapshot.TargetMasterEdgesPerSecond);
        if (displayedControls == controls)
            return;
        displayedControls = controls;

        bool paused = state.PowerState == MachinePowerState.Paused;
        bool running = state.PowerState == MachinePowerState.Running;
        power.IsEnabled = snapshot.CartridgeInserted;
        power.Content = state.PowerState == MachinePowerState.Off ? "Power on" : "Power off";
        run.IsEnabled = paused || running;
        run.Content = running ? "Pause" : "Run";
        reset.IsEnabled = paused || running;
        stepCpu.IsEnabled = stepDot.IsEnabled = paused;
        showingPacing = true;
        speed.SelectedIndex = snapshot.TargetMasterEdgesPerSecond switch
        {
            null => 0,
            NtscTiming.NativeMasterTransitionsPerSecond => 1,
            NtscTiming.NativeMasterTransitionsPerSecond / 2 => 2,
            NtscTiming.NativeMasterTransitionsPerSecond / 4 => 3,
            _ => 4
        };
        showingPacing = false;
        machineStatus.Text = state.Fault is MachineFault fault
            ? $"Fault at edge {fault.AttemptedEdge:N0} · {fault.Access} · address {fault.Address:X4} · known mask {fault.KnownMask:X2}"
            : "";
        machineStatus.IsVisible = state.Fault is not null;
    }

    private void ApplyControl(Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException
            or UnauthorizedAccessException or InvalidOperationException)
        {
            message.Text = exception.Message;
        }
        ShowMachineState(machine.GetControlSnapshot());
    }

    private void ToggleFullScreen()
    {
        if (WindowState == WindowState.FullScreen)
        {
            WindowState = windowedState;
            return;
        }
        WindowState = WindowState.FullScreen;
    }

    private void HandleKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.F11 && args.KeyModifiers == KeyModifiers.None)
        {
            args.Handled = true;
            return;
        }
        if (args.Key == Key.Escape && WindowState == WindowState.FullScreen)
        {
            ToggleFullScreen();
            args.Handled = true;
            return;
        }
        ControllerButtons button = keyboardBindings.ButtonFor(args.Key);
        if (controller is null || keyboard.IsKeyboardFocusWithin || paletteControls.HasKeyboardFocus
            || audioControls.HasKeyboardFocus || button == ControllerButtons.None)
            return;
        if ((keyboardButtons & button) == 0)
            UpdateController(keyboardButtons | button, gamepadButtons, $"{button} pressed");
        args.Handled = true;
    }

    private void HandleKeyUp(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.F11 && args.KeyModifiers == KeyModifiers.None)
        {
            ToggleFullScreen();
            args.Handled = true;
            return;
        }
        ControllerButtons button = keyboardBindings.ButtonFor(args.Key);
        if ((keyboardButtons & button) != 0)
        {
            UpdateController(keyboardButtons & ~button, gamepadButtons, $"{button} released");
            args.Handled = true;
        }
    }

    private void ReleaseKeyboard() => UpdateController(ControllerButtons.None, gamepadButtons, "Keyboard released");

    private async Task EditKeyboardBindings()
    {
        ReleaseKeyboard();
        var dialog = new KeyboardBindingsWindow(keyboardBindings);
        KeyboardBindings? selected = await dialog.ShowDialog<KeyboardBindings?>(this);
        if (closed)
            return;
        display.View.Focus();
        if (selected is null)
            return;

        keyboardBindings = selected;
        ShowKeyboardSummary();
        try
        {
            keyboardBindings.Save(keyboardPreferencePath);
            message.Text = "";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            message.Text = $"Keyboard bindings applied for this window. {exception.Message}";
        }
    }

    private void ShowKeyboardSummary()
    {
        string KeyLabel(ControllerButtons button) => KeyboardBindings.Label(keyboardBindings.KeyFor(button));
        keyboardSummary.Text = $"Player 1 · ↑ {KeyLabel(ControllerButtons.Up)}  ↓ {KeyLabel(ControllerButtons.Down)}"
            + $"  ← {KeyLabel(ControllerButtons.Left)}  → {KeyLabel(ControllerButtons.Right)}"
            + $"  A {KeyLabel(ControllerButtons.A)}  B {KeyLabel(ControllerButtons.B)}"
            + $"  Start {KeyLabel(ControllerButtons.Start)}  Select {KeyLabel(ControllerButtons.Select)}";
    }

    private void UpdateController(ControllerButtons keyboard, ControllerButtons pad, string transition)
    {
        ControllerButtons previous = keyboardButtons | gamepadButtons;
        keyboardButtons = keyboard;
        gamepadButtons = pad;
        ControllerButtons current = keyboard | pad;
        if (closed || controller is not GameControllerInput input || previous == current)
            return;

        try
        {
            ShowControllerInput(input.SetButtons(current), transition);
        }
        catch (InvalidOperationException exception)
        {
            message.Text = exception.Message;
        }
    }

    private void ClosePresentation()
    {
        keyboardButtons = gamepadButtons = ControllerButtons.None;
        controllerStatus.Text = "Player 1 · No buttons held";
        controller = null;
        video?.Dispose();
        video = null;
        audioControls.CloseSession();
        droppedVideoFrames = omittedDisplayFrames = 0;
        ShowPresentationLoss();
        display.Clear();
    }

    private void ShowControllerInput(ScheduledInput input, string transition)
    {
        string held = input.Buttons == ControllerButtons.None ? "No buttons held" : input.Buttons.ToString();
        controllerStatus.Text = $"Player 1 · {held} · {transition} queued for edge {input.TargetEdge:N0}";
    }
}
