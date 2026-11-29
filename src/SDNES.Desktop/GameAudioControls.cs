using System.Diagnostics;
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
    private readonly StackPanel volumeControls = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly Slider volume = new()
    {
        Maximum = 100,
        Value = 100,
        SmallChange = 5,
        LargeChange = 10,
        Width = 108,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly CheckBox mute = new() { Content = "Mute", VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private NtscAudioPlayback? playback;
    private LiveAudioOutput? audioOutput;
    private NtscWaveRecording? recording;
    private string? recordingName;
    private string? liveStatus;
    private string? recordingError;
    private long submittedSamples;
    private ulong readerDacDrops;
    private ulong closedStreamShortfalls;
    private ulong closedEstimatedMissingSamples;
    private int closedPeakQueuedSamples;
    private long lastStatusUpdate;
    private MachinePowerState lastShownPower;
    private bool choosingDestination;
    private bool closed;

    public GameAudioControls(Window window, NesMachine machine, double savedVolume, bool savedMute)
    {
        this.window = window;
        this.machine = machine;
        volume.Value = savedVolume;
        mute.IsChecked = savedMute;
        Spacing = 4;

        var controls = new WrapPanel { ItemSpacing = 6, LineSpacing = 4 };
        controls.Children.Add(new TextBlock { Text = "Audio", VerticalAlignment = VerticalAlignment.Center });
        AutomationProperties.SetName(mode, "Audio output mode");
        AutomationProperties.SetName(volume, "Live playback volume");
        controls.Children.Add(mode);
        volumeControls.Children.Add(new TextBlock { Text = "Volume", VerticalAlignment = VerticalAlignment.Center });
        volumeControls.Children.Add(volume);
        volumeControls.Children.Add(mute);
        controls.Children.Add(volumeControls);
        controls.Children.Add(record);
        controls.Children.Add(stop);
        Children.Add(controls);
        Children.Add(status);

        mode.SelectionChanged += (_, _) => ChangeMode();
        volume.ValueChanged += (_, _) => UpdatePlaybackGain();
        mute.IsCheckedChanged += (_, _) => UpdatePlaybackGain();
        record.Click += async (_, _) => await PickRecordingDestination();
        stop.Click += (_, _) => { recording?.Stop(); ShowStatus(machine.GetState().PowerState); };
        window.Closed += (_, _) => closed = true;
        ShowStatus(MachinePowerState.Off);
    }

    private AudioMode SelectedMode => (AudioMode)mode.SelectedIndex;
    public double Volume => volume.Value;
    public bool Muted => mute.IsChecked == true;
    private float PlaybackGain => mute.IsChecked == true ? 0 : (float)(volume.Value / volume.Maximum);
    public bool HasKeyboardFocus => IsKeyboardFocusWithin || mode.IsDropDownOpen;
    public ulong DroppedDacRecords { get; private set; }
    public ulong SkippedPcmSamples { get; private set; }
    public ulong AudioQueueOverruns { get; private set; }
    public ulong AudioStreamShortfalls => closedStreamShortfalls + (audioOutput?.StreamShortfalls ?? 0);
    public ulong EstimatedMissingAudioSamples => closedEstimatedMissingSamples + (audioOutput?.EstimatedMissingSamples ?? 0);
    public int PeakAudioQueuedSamples => audioOutput?.PeakQueuedSamples ?? closedPeakQueuedSamples;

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

    public void Refresh(MachineControlSnapshot snapshot)
    {
        recording?.RecordAvailable();
        MachinePowerState power = snapshot.State.PowerState;
        bool nativeSpeed = snapshot.TargetMasterEdgesPerSecond is double target
            && Math.Abs(target - NtscTiming.NativeMasterTransitionsPerSecond) < 1;
        if (audioOutput is LiveAudioOutput output)
        {
            if (power == MachinePowerState.Running && nativeSpeed)
                PlayAvailableAudio(output, snapshot.State);
            else if (playback is not null)
                ClearLiveAudio();
        }
        if (power == lastShownPower && Stopwatch.GetElapsedTime(lastStatusUpdate) < TimeSpan.FromMilliseconds(120))
            return;
        if (audioOutput is not null)
        {
            liveStatus = nativeSpeed ? $"Live audio · {submittedSamples:N0} PCM samples submitted" :
                "Live audio available at Native NTSC speed";
        }
        ShowStatus(power);
    }

    private void PlayAvailableAudio(LiveAudioOutput output, MachineState watermark)
    {
        try
        {
            playback ??= new NtscAudioPlayback(machine, capacity: 4096);
            AudioPlaybackBatch pcm = playback.ReadAvailable(watermark);
            DroppedDacRecords += pcm.DroppedCount - readerDacDrops;
            readerDacDrops = pcm.DroppedCount;
            SkippedPcmSamples += pcm.SkippedBacklogSamples;
            if (pcm.Discontinuity)
                output.Clear();
            if (pcm.Samples.Count != 0)
            {
                submittedSamples += output.EnqueueSamples(pcm.Samples, out bool overflow);
                if (overflow)
                    AudioQueueOverruns++;
            }
        }
        catch (InvalidOperationException exception)
        {
            ReportLiveFailure(exception);
        }
    }

    private void ShowStatus(MachinePowerState power)
    {
        lastShownPower = power;
        lastStatusUpdate = Stopwatch.GetTimestamp();
        bool wavSelected = SelectedMode == AudioMode.WaveRecording;
        bool recordingActive = recording is { Finished: false };
        volumeControls.IsVisible = SelectedMode == AudioMode.Live;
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
        try
        {
            audioOutput = new LiveAudioOutput();
            audioOutput.Gain = PlaybackGain;
            liveStatus = "Live audio ready";
        }
        catch (Exception exception) when (exception is InvalidOperationException or DllNotFoundException
            or BadImageFormatException or EntryPointNotFoundException)
        {
            ReportLiveFailure(exception);
        }
    }

    private void UpdatePlaybackGain()
    {
        if (audioOutput is not LiveAudioOutput output)
            return;
        try
        {
            output.Gain = PlaybackGain;
        }
        catch (InvalidOperationException exception)
        {
            ReportLiveFailure(exception);
            ShowStatus(machine.GetState().PowerState);
        }
    }

    public void ClearLiveAudio()
    {
        playback?.Dispose();
        playback = null;
        readerDacDrops = 0;
        try { audioOutput?.Clear(); }
        catch (InvalidOperationException exception) { ReportLiveFailure(exception); }
    }

    private void CloseLiveAudio(bool resetCounters = true)
    {
        playback?.Dispose();
        playback = null;
        if (audioOutput is not null)
        {
            audioOutput.Dispose();
            closedStreamShortfalls += audioOutput.StreamShortfalls;
            closedEstimatedMissingSamples += audioOutput.EstimatedMissingSamples;
            closedPeakQueuedSamples = audioOutput.PeakQueuedSamples;
        }
        audioOutput = null;
        liveStatus = null;
        readerDacDrops = 0;
        if (!resetCounters)
            return;

        submittedSamples = 0;
        closedStreamShortfalls = DroppedDacRecords = SkippedPcmSamples = AudioQueueOverruns = 0;
        closedEstimatedMissingSamples = 0;
        closedPeakQueuedSamples = 0;
    }

    private void ReportLiveFailure(Exception exception)
    {
        CloseLiveAudio(resetCounters: false);
        liveStatus = $"Live audio unavailable. {exception.Message}";
    }
}
