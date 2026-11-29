using System.Diagnostics;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using SDNES.Presentation;

namespace SDNES.Desktop;

internal sealed class GameAudioControls : StackPanel
{
    private enum AudioMode { Disabled, Live, WaveRecording }

    private readonly Window window;
    private readonly NesMachine machine;
    private readonly ComboBox mode = new()
    {
        ItemsSource = new[] { "Disabled", "Live host audio", "WAV recording" },
        SelectedIndex = (int)AudioMode.Live
    };
    private readonly Button record = new() { Content = "Start recording…" };
    private readonly Button stop = new() { Content = "Stop recording" };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private NtscAudioPlayback? playback;
    private WindowsAudioOutput? windowsAudio;
    private NtscWaveRecording? recording;
    private string? recordingName;
    private string? liveStatus;
    private string? recordingError;
    private long submittedSamples;
    private long lastStatusUpdate;
    private MachinePowerState lastShownPower;
    private bool choosingDestination;
    private bool closed;

    public GameAudioControls(Window window, NesMachine machine)
    {
        this.window = window;
        this.machine = machine;
        Spacing = 4;

        var controls = new WrapPanel { ItemSpacing = 6, LineSpacing = 4 };
        controls.Children.Add(new TextBlock { Text = "Audio", VerticalAlignment = VerticalAlignment.Center });
        AutomationProperties.SetName(mode, "Audio output mode");
        controls.Children.Add(mode);
        controls.Children.Add(record);
        controls.Children.Add(stop);
        Children.Add(controls);
        Children.Add(status);

        mode.SelectionChanged += (_, _) => ChangeMode();
        record.Click += async (_, _) => await PickRecordingDestination();
        stop.Click += (_, _) => { recording?.Stop(); ShowStatus(machine.GetState().PowerState); };
        window.Closed += (_, _) => closed = true;
        ShowStatus(MachinePowerState.Off);
    }

    private AudioMode SelectedMode => (AudioMode)mode.SelectedIndex;
    public bool HasKeyboardFocus => IsKeyboardFocusWithin || mode.IsDropDownOpen;
    public ulong DroppedDacRecords { get; private set; }
    public ulong SkippedPcmSamples { get; private set; }
    public ulong AudioQueueOverruns { get; private set; }

    private void ChangeMode()
    {
        recording?.Stop();
        CloseLiveAudio();
        MachinePowerState power = machine.GetState().PowerState;
        OpenLiveAudio(power);
        ShowStatus(power);
    }

    public void OpenSession()
    {
        OpenLiveAudio(MachinePowerState.Paused);
        ShowStatus(MachinePowerState.Paused);
    }

    public void CloseSession()
    {
        recording?.Stop();
        CloseLiveAudio();
        ShowStatus(MachinePowerState.Off);
    }

    private async Task PickRecordingDestination()
    {
        Guid session = machine.GetState().SessionId;
        choosingDestination = true;
        recordingError = null;
        record.IsEnabled = false;
        try
        {
            using IStorageFile? file = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Choose a WAV recording destination",
                SuggestedFileName = "sd-nes.wav",
                DefaultExtension = "wav",
                ShowOverwritePrompt = true,
                FileTypeChoices = [new FilePickerFileType("PCM WAV audio") { Patterns = ["*.wav"] }]
            });
            if (closed || file is null || SelectedMode != AudioMode.WaveRecording)
                return;

            MachineState state = machine.GetState();
            if (state.SessionId != session || state.PowerState is not (MachinePowerState.Paused or MachinePowerState.Running))
                throw new InvalidOperationException("The machine session ended while choosing the recording destination.");

            Stream stream = await file.OpenWriteAsync();
            try
            {
                if (!closed && SelectedMode == AudioMode.WaveRecording && machine.GetState().SessionId == session)
                {
                    StartRecording(stream, file.Name);
                    return;
                }
            }
            catch
            {
                stream.Dispose();
                throw;
            }
            stream.Dispose();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
        {
            recordingError = $"Could not start WAV recording. {exception.Message}";
        }
        finally
        {
            choosingDestination = false;
            if (!closed)
                ShowStatus(machine.GetState().PowerState);
        }
    }

    private void StartRecording(Stream destination, string name)
    {
        recording = new NtscWaveRecording(machine, destination);
        recordingName = name;
        recordingError = null;
    }

    public void Refresh(MachinePowerState power)
    {
        recording?.RecordAvailable();
        if (OperatingSystem.IsWindows() && playback is not null && windowsAudio is not null)
        {
            AudioPlaybackBatch pcm = playback.ReadAvailable();
            DroppedDacRecords = pcm.DroppedCount;
            SkippedPcmSamples += pcm.SkippedBacklogSamples;
            if (pcm.Discontinuity)
                ClearLiveAudio();
            if (power == MachinePowerState.Running && pcm.Samples.Count != 0 && windowsAudio is not null)
            {
                try
                {
                    if (windowsAudio.EnqueueSamples(pcm.Samples))
                        AudioQueueOverruns++;
                    submittedSamples += pcm.Samples.Count;
                }
                catch (Exception exception) when (exception is NAudio.MmException or InvalidOperationException)
                {
                    ReportLiveFailure(exception);
                }
            }
        }
        if (power == lastShownPower && Stopwatch.GetElapsedTime(lastStatusUpdate) < TimeSpan.FromMilliseconds(120))
            return;
        if (windowsAudio is not null && submittedSamples != 0)
            liveStatus = $"Live audio · {submittedSamples:N0} PCM samples submitted";
        ShowStatus(power);
    }

    private void ShowStatus(MachinePowerState power)
    {
        lastShownPower = power;
        lastStatusUpdate = Stopwatch.GetTimestamp();
        bool wavSelected = SelectedMode == AudioMode.WaveRecording;
        bool recordingActive = recording is { Finished: false };
        record.IsVisible = stop.IsVisible = wavSelected;
        record.IsEnabled = wavSelected && !recordingActive && !choosingDestination
            && power is MachinePowerState.Paused or MachinePowerState.Running;
        stop.IsEnabled = recordingActive;

        if (recording is NtscWaveRecording current && (wavSelected || current.IncompleteReason is not null))
        {
            string stage = recordingActive ? "Recording WAV" : current.IncompleteReason is not null ? "Incomplete WAV" : "Saved WAV";
            status.Text = $"{stage} · {recordingName} · {current.RecordedDuration.TotalSeconds:0.000###} simulated s · {current.FileBytes:N0} bytes"
                + (current.IncompleteReason is string failure ? $" · {failure}" : "");
            if (wavSelected && recordingError is not null)
                status.Text += $"\n{recordingError}";
            return;
        }

        status.Text = SelectedMode switch
        {
            AudioMode.Live => liveStatus ?? "Live audio · waiting for power on",
            AudioMode.WaveRecording => recordingError ?? "WAV · mono, 16-bit PCM, 48 kHz",
            _ => "Audio disabled"
        };
    }

    private void OpenLiveAudio(MachinePowerState power)
    {
        if (SelectedMode != AudioMode.Live || power is not (MachinePowerState.Running or MachinePowerState.Paused))
            return;
        if (!OperatingSystem.IsWindows())
        {
            liveStatus = "Live device audio is available on Windows in this build.";
            return;
        }
        try
        {
            windowsAudio = new WindowsAudioOutput();
            playback = new NtscAudioPlayback(machine, capacity: 4096);
            liveStatus = "Live Windows audio ready";
        }
        catch (Exception exception) when (exception is NAudio.MmException or InvalidOperationException)
        {
            ReportLiveFailure(exception);
        }
    }

    public void ClearLiveAudio()
    {
        if (OperatingSystem.IsWindows() && windowsAudio is not null)
        {
            try { windowsAudio.Clear(); }
            catch (Exception exception) when (exception is NAudio.MmException or InvalidOperationException)
            {
                ReportLiveFailure(exception);
            }
        }
    }

    private void CloseLiveAudio()
    {
        playback?.Dispose();
        playback = null;
        if (OperatingSystem.IsWindows())
            windowsAudio?.Dispose();
        windowsAudio = null;
        liveStatus = null;
        submittedSamples = 0;
        DroppedDacRecords = SkippedPcmSamples = AudioQueueOverruns = 0;
    }

    [SupportedOSPlatform("windows")]
    private void ReportLiveFailure(Exception exception)
    {
        CloseLiveAudio();
        liveStatus = $"Live audio unavailable. {exception.Message}";
    }
}
