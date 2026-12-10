using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;

namespace Diabolical.Services;

/// <summary>
/// Grabs a screen region as an in-memory PNG. Shared by ScreenCaptureService (main
/// capture-and-save flow) and QuickCopyService (throwaway lookup flow) — both drag-select
/// via the same overlay and need identical pixel-capture logic.
///
/// Captures larger than <see cref="MaxLongEdge"/> are downscaled before they go to any
/// vision provider. On a high-res display (e.g. 5120x2160 at 150%) a tooltip crop is
/// easily 1800px tall; vision token cost grows with pixel count, so the full-size image
/// made local Ollama runs slow and could crowd the prompt out of its context window.
/// The tooltip text stays readable at this size.
/// </summary>
internal static class ScreenRegionCapture
{
    public const int MaxLongEdge = 1280;

    public static byte[] Capture(Int32Rect region)
    {
        using var bitmap = new Bitmap(region.Width, region.Height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(new Point(region.X, region.Y), Point.Empty, new Size(region.Width, region.Height));
        }

        var (width, height) = FitWithin(region.Width, region.Height, MaxLongEdge);
        if (width == region.Width && height == region.Height)
        {
            return ToPng(bitmap);
        }

        using var scaled = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(scaled))
        using (var attributes = new ImageAttributes())
        {
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            graphics.CompositingQuality = CompositingQuality.HighQuality;
            graphics.SmoothingMode = SmoothingMode.HighQuality;
            // Mirror edge pixels instead of blending in transparent black at the border.
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            graphics.DrawImage(bitmap, new Rectangle(0, 0, width, height),
                0, 0, bitmap.Width, bitmap.Height, GraphicsUnit.Pixel, attributes);
        }

        return ToPng(scaled);
    }

    /// <summary>
    /// Scales (width, height) down proportionally so the long edge is at most
    /// <paramref name="maxLongEdge"/>. Smaller images are returned unchanged, never upscaled.
    /// </summary>
    internal static (int Width, int Height) FitWithin(int width, int height, int maxLongEdge)
    {
        var longEdge = Math.Max(width, height);
        if (longEdge <= maxLongEdge)
        {
            return (width, height);
        }

        var scale = (double)maxLongEdge / longEdge;
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }

    private static byte[] ToPng(Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }
}
