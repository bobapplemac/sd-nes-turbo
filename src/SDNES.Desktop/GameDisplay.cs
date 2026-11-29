using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SDNES.Observation;
using SDNES.Presentation;

namespace SDNES.Desktop;

internal sealed class GameDisplay : IImage
{
    private VideoFrame? currentFrame;
    private WriteableBitmap? bitmap;
    private ulong lastRecordedSubmission;

    public GameDisplay() => RenderOptions.SetBitmapInterpolationMode(View, BitmapInterpolationMode.None);

    public Image View { get; } = new() { Stretch = Stretch.Uniform, Focusable = true };
    public ulong SubmittedFrames { get; private set; }
    public ulong RecordedFrames { get; private set; }
    Size IImage.Size => bitmap?.Size ?? default;

    // The desktop benchmark times these two UI-thread stages.
    public event Action<VideoFrame>? FrameSubmitted;
    public event Action<VideoFrame>? FrameRecorded;

    public void SubmitFrame(VideoFrame frame, NesRgbPalette palette)
    {
        currentFrame = frame;
        Recolor(palette);
        SubmittedFrames++;
        FrameSubmitted?.Invoke(frame);
    }

    public unsafe void Recolor(NesRgbPalette palette)
    {
        if (currentFrame is not VideoFrame frame)
            return;

        ReadOnlySpan<VideoPixel> pixels = frame.Pixels;
        bitmap ??= new WriteableBitmap(new PixelSize(VideoFrame.Width, VideoFrame.Height),
            new Vector(96, 96), PixelFormats.Bgra8888, AlphaFormat.Opaque);
        using (ILockedFramebuffer framebuffer = bitmap.Lock())
        {
            for (int y = 0; y < VideoFrame.Height; y++)
            {
                var row = new Span<uint>((byte*)framebuffer.Address + y * framebuffer.RowBytes, VideoFrame.Width);
                ReadOnlySpan<VideoPixel> source = pixels.Slice(y * VideoFrame.Width, VideoFrame.Width);
                for (int x = 0; x < row.Length; x++)
                    row[x] = palette.ToOpaqueArgb(source[x].PaletteCode, source[x].Emphasis);
            }
        }
        View.Source = this;
        View.InvalidateVisual();
    }

    void IImage.Draw(DrawingContext context, Rect source, Rect destination)
    {
        if (bitmap is null)
            return;
        context.DrawImage(bitmap, source, destination);
        if (lastRecordedSubmission != SubmittedFrames)
        {
            lastRecordedSubmission = SubmittedFrames;
            RecordedFrames++;
            FrameRecorded?.Invoke(currentFrame!);
        }
    }

    public void Clear()
    {
        currentFrame = null;
        View.Source = null;
        bitmap?.Dispose();
        bitmap = null;
        SubmittedFrames = RecordedFrames = lastRecordedSubmission = 0;
    }
}
