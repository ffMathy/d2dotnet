using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using D2Dotnet.Data;

namespace D2Dotnet.Overlay;

/// <summary>
/// The picture of the pointer: the game's own gauntlet from its files, as large as the game has it at the window's height;
/// a plain arrow, as large as Windows' own, when it cannot be read.
/// </summary>
/// <param name="Image">The picture.</param>
/// <param name="Tip">The point of it that points.</param>
internal sealed record PointerPicture(Bitmap Image, System.Drawing.Point Tip) : IDisposable
{
    /// <summary>The gauntlet's name in the game's interface pictures (the pointing hand; the first of its turns).</summary>
    public const string Gauntlet = "cursor/protate";

    // The game's cursor read off the running game on 14 December 2026: 88 by 82 pixels, its tip at (1, 8), in a window 1387
    // high. Its files have it for one 2160 high.
    private const float GameHeight = 2160, TipX = 1 / 88f, TipY = 8 / 82f;

    /// <summary>The picture for a window <paramref name="height"/> pixels high on a screen of <paramref name="dpi"/>, of <paramref name="art"/> when there is one.</summary>
    public static PointerPicture Of(ItemPicture? art, int height, int dpi)
    {
        if (art is null)
            return Arrow(dpi / 96f);
        // (The small pictures are half the size of the game's own.)
        var scale = 2 * Math.Max(height, 480) / GameHeight;
        var size = new Size((int)Math.Round(art.Width * scale), (int)Math.Round(art.Height * scale));
        var image = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        using var whole = OverlayRenderer.ToBitmap(art);
        using var g = Graphics.FromImage(image);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using var edges = new ImageAttributes();
        edges.SetWrapMode(WrapMode.TileFlipXY);
        g.DrawImage(whole, new Rectangle(System.Drawing.Point.Empty, size), 0, 0, whole.Width, whole.Height, GraphicsUnit.Pixel, edges);
        return new PointerPicture(image, new System.Drawing.Point((int)Math.Round(size.Width * TipX), (int)Math.Round(size.Height * TipY)));
    }

    private static PointerPicture Arrow(float scale)
    {
        PointF[] shape = [new(0, 0), new(0, 17), new(4, 13.3f), new(6.8f, 19.5f), new(9.4f, 18.3f), new(6.7f, 12.3f), new(12, 12)];
        var image = new Bitmap((int)Math.Ceiling(15 * scale), (int)Math.Ceiling(22 * scale), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(image);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(1, 1);
        g.ScaleTransform(scale, scale);
        g.FillPolygon(Brushes.White, shape);
        using var line = new Pen(Color.Black, 1) { LineJoin = LineJoin.Round };
        g.DrawPolygon(line, shape);
        return new PointerPicture(image, new System.Drawing.Point(1, 1));
    }

    /// <inheritdoc/>
    public void Dispose() => Image.Dispose();
}
