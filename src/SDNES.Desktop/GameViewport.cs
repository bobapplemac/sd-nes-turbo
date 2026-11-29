using Avalonia;
using Avalonia.Controls;
using SDNES.Observation;

namespace SDNES.Desktop;

internal sealed class GameViewport : Border
{
    private bool integerScaling;

    public void SetIntegerScaling(bool enabled)
    {
        integerScaling = enabled;
        InvalidateArrange();
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (integerScaling && Child is Control image)
        {
            double renderScale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            if (GetIntegerDestination(finalSize, renderScale) is Rect destination)
            {
                image.Arrange(destination);
                return finalSize;
            }
        }
        return base.ArrangeOverride(finalSize);
    }

    private static Rect? GetIntegerDestination(Size viewport, double renderScale)
    {
        // Layout is rounded by Avalonia. Work in physical pixels so the
        // origin and magnification stay integral at fractional desktop DPI.
        double width = Math.Round(viewport.Width * renderScale);
        double height = Math.Round(viewport.Height * renderScale);
        double factor = Math.Floor(Math.Min(width / VideoFrame.Width, height / VideoFrame.Height));
        if (factor < 1)
            return null;

        double imageWidth = VideoFrame.Width * factor;
        double imageHeight = VideoFrame.Height * factor;
        double left = Math.Floor((width - imageWidth) / 2);
        double top = Math.Floor((height - imageHeight) / 2);
        return new Rect(left / renderScale, top / renderScale, imageWidth / renderScale, imageHeight / renderScale);
    }
}
