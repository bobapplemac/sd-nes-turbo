using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using SDNES;
using SDNES.Observation;

internal static class InputLatencyProbe
{
    private const int Transitions = 80;

    public static async Task Measure(Window window, NesMachine machine, object display, TimeSpan warmup)
    {
        var submitted = display.GetType().GetEvent("FrameSubmitted")!;
        var recorded = display.GetType().GetEvent("FrameRecorded")!;
        VideoFrame? latestFrame = null;
        long submittedAt = 0;
        long previousDraw = 0;
        long inputAt = 0;
        long firstMatchingSubmission = 0;
        byte expectedEmphasis = 0;
        TaskCompletionSource<(double InputToSubmit, double InputToDraw)>? response = null;
        var inputToSubmit = new List<double>(Transitions);
        var inputToDraw = new List<double>(Transitions);
        var submitToDraw = new List<double>();
        var drawIntervals = new List<double>();
        bool measuring = false;
        Action<VideoFrame> onSubmission = ObserveSubmission;
        Action<VideoFrame> onRecording = ObserveRecording;
        submitted.AddEventHandler(display, onSubmission);
        recorded.AddEventHandler(display, onRecording);
        try
        {
            await Task.Delay(warmup);
            if (previousDraw == 0)
                throw new InvalidOperationException("No game frame reached Avalonia during warmup.");

            previousDraw = 0;
            ulong firstEdge = machine.GetPerformanceSnapshot().MasterTransitions;
            long measurementStart = Stopwatch.GetTimestamp();
            measuring = true;
            var jitter = new Random(40);
            for (int index = 0; index < Transitions; index++)
            {
                // Vary the input's phase relative to the emulated and host frames.
                await Task.Delay(jitter.Next(14, 48));
                bool pressed = index % 2 == 0;
                expectedEmphasis = pressed ? (byte)1 : (byte)0;
                firstMatchingSubmission = 0;
                response = new(TaskCreationOptions.RunContinuationsAsynchronously);
                inputAt = Stopwatch.GetTimestamp();
                window.RaiseEvent(new KeyEventArgs
                {
                    Key = Key.Z,
                    RoutedEvent = pressed ? InputElement.KeyDownEvent : InputElement.KeyUpEvent
                });
                var timing = await response.Task.WaitAsync(TimeSpan.FromSeconds(3));
                inputToSubmit.Add(timing.InputToSubmit);
                inputToDraw.Add(timing.InputToDraw);
                response = null;
            }

            ulong lastEdge = machine.GetPerformanceSnapshot().MasterTransitions;
            TimeSpan duration = Stopwatch.GetElapsedTime(measurementStart);
            IReadOnlyList<ScheduledInput> schedule = machine.GetInputSchedule();
            if (schedule.Count != Transitions || schedule.Where((input, index) => input.ControllerPort != 1
                || input.Buttons != (index % 2 == 0 ? ControllerButtons.A : ControllerButtons.None)).Any())
                throw new InvalidOperationException("Player 1 did not receive all alternating A presses and releases.");

            Report("key event to updated frame submission", inputToSubmit);
            Report("key event to updated draw list", inputToDraw);
            Report("frame submission to draw list", submitToDraw);
            Report("interval between recorded game frames", drawIntervals);
            Console.WriteLine(FormattableString.Invariant(
                $"equivalent transitions per second,{(lastEdge - firstEdge) / duration.TotalSeconds:F0}"));
        }
        finally
        {
            submitted.RemoveEventHandler(display, onSubmission);
            recorded.RemoveEventHandler(display, onRecording);
        }

        void ObserveSubmission(VideoFrame frame)
        {
            submittedAt = Stopwatch.GetTimestamp();
            latestFrame = frame;
            if (response is not null && firstMatchingSubmission == 0 && frame.Pixels[^1].Emphasis == expectedEmphasis)
                firstMatchingSubmission = submittedAt;
        }

        void ObserveRecording(VideoFrame frame)
        {
            long now = Stopwatch.GetTimestamp();
            if (measuring && ReferenceEquals(frame, latestFrame))
            {
                submitToDraw.Add(ElapsedMilliseconds(submittedAt, now));
                if (previousDraw != 0)
                    drawIntervals.Add(ElapsedMilliseconds(previousDraw, now));
                if (firstMatchingSubmission != 0 && frame.Pixels[^1].Emphasis == expectedEmphasis)
                    response?.TrySetResult((ElapsedMilliseconds(inputAt, firstMatchingSubmission), ElapsedMilliseconds(inputAt, now)));
            }
            previousDraw = now;
        }
    }

    private static double ElapsedMilliseconds(long from, long to) => Stopwatch.GetElapsedTime(from, to).TotalMilliseconds;

    private static void Report(string measure, List<double> values)
    {
        values.Sort();
        Console.WriteLine(FormattableString.Invariant(
            $"{measure},n={values.Count},median_ms={Percentile(0.5):F2},p95_ms={Percentile(0.95):F2},max_ms={values[^1]:F2}"));

        double Percentile(double fraction) => values[(int)Math.Ceiling(values.Count * fraction) - 1];
    }
}
