using DexX.Core.Models;
using DexX.Input.Models;

namespace DexX.Input.Transform;

public readonly record struct DisplayRect(double X, double Y, double Width, double Height)
{
    public bool Contains(double px, double py) =>
        Width > 0 && Height > 0 && px >= X && px <= X + Width && py >= Y && py <= Y + Height;
}

/// <summary>
/// Bidirectional coordinate transform between host viewport pixels, normalized [0..1] profile
/// coordinates, and Android stream pixel coordinates across Fit, 1:1, and Stretch modes.
/// </summary>
public static class ViewportTransform
{
    public static DisplayRect ComputeDisplayRect(
        double viewportWidth,
        double viewportHeight,
        int streamWidth,
        int streamHeight,
        DisplayScaleMode mode)
    {
        if (viewportWidth <= 0 || viewportHeight <= 0 || streamWidth <= 0 || streamHeight <= 0)
        {
            return new DisplayRect(0, 0, 0, 0);
        }

        if (mode == DisplayScaleMode.Stretch)
        {
            return new DisplayRect(0, 0, viewportWidth, viewportHeight);
        }

        if (mode == DisplayScaleMode.NativeOneToOne)
        {
            var x = (viewportWidth - streamWidth) / 2.0;
            var y = (viewportHeight - streamHeight) / 2.0;
            return new DisplayRect(x, y, streamWidth, streamHeight);
        }

        // Fit preserving exact aspect ratio (default, FR-032).
        var scaleX = viewportWidth / streamWidth;
        var scaleY = viewportHeight / streamHeight;
        var scale = Math.Min(scaleX, scaleY);
        var w = streamWidth * scale;
        var h = streamHeight * scale;
        return new DisplayRect((viewportWidth - w) / 2.0, (viewportHeight - h) / 2.0, w, h);
    }

    public static bool TryViewportToNormalized(
        double viewportX,
        double viewportY,
        DisplayRect activeRect,
        out NormalizedPoint normalized)
    {
        if (!activeRect.Contains(viewportX, viewportY))
        {
            normalized = new NormalizedPoint(0, 0);
            return false;
        }

        var nx = (viewportX - activeRect.X) / activeRect.Width;
        var ny = (viewportY - activeRect.Y) / activeRect.Height;
        normalized = new NormalizedPoint(Math.Clamp(nx, 0.0, 1.0), Math.Clamp(ny, 0.0, 1.0));
        return true;
    }

    public static (double X, double Y) NormalizedToViewport(NormalizedPoint point, DisplayRect activeRect)
    {
        var clamped = point.Clamp();
        return (activeRect.X + clamped.X * activeRect.Width, activeRect.Y + clamped.Y * activeRect.Height);
    }

    public static (int X, int Y) NormalizedToDevice(NormalizedPoint point, int deviceWidth, int deviceHeight)
    {
        var clamped = point.Clamp();
        if (deviceWidth <= 0 || deviceHeight <= 0)
        {
            return (0, 0);
        }

        var dx = (int)Math.Round(clamped.X * (deviceWidth - 1));
        var dy = (int)Math.Round(clamped.Y * (deviceHeight - 1));
        return (Math.Clamp(dx, 0, deviceWidth - 1), Math.Clamp(dy, 0, deviceHeight - 1));
    }

    public static NormalizedPoint DeviceToNormalized(int deviceX, int deviceY, int deviceWidth, int deviceHeight)
    {
        if (deviceWidth <= 1 || deviceHeight <= 1)
        {
            return new NormalizedPoint(0, 0);
        }

        return new NormalizedPoint(
            Math.Clamp((double)deviceX / (deviceWidth - 1), 0.0, 1.0),
            Math.Clamp((double)deviceY / (deviceHeight - 1), 0.0, 1.0));
    }
}
