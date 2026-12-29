using System.Drawing;
using System.Drawing.Imaging;
using D2Dotnet.Overlay.Minimap;

namespace D2Dotnet.Overlay;

// The minimap in the window's top right corner. It is drawn into a picture of its own, made again when something on it moved (ten times a second at most), and only copied in the
// frames between.
public sealed partial class OverlayRenderer
{
    // How high the map is, in the cards' units.
    internal const int MapHeight = 290;

    private MinimapRenderer? _map;
    private Bitmap? _mapPicture;
    private MinimapScene? _mapDrawn;
    private bool _mapWhole;

    /// <summary>True while the ground of the map last drawn is still being made: the frame is to be drawn again, though nothing on it changed.</summary>
    internal bool IsMapUnfinished => _mapDrawn is not null && !_mapWhole;

    private void DrawMap(Graphics g, OverlayLayout layout, OverlayScene scene, Color gold)
    {
        if (scene.Map is not { } map || layout.Place(OverlaySide.Right, MapHeight, MapHeight) is not { } box)
            return;
        var size = new Size((int)Math.Round(box.Width * layout.Scale), (int)Math.Round(box.Height * layout.Scale));
        _map ??= new MinimapRenderer(_small.FontFamily, _title.FontFamily);
        if (_mapPicture?.Size != size)
        {
            _mapPicture?.Dispose();
            (_mapPicture, _mapDrawn) = (new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb), null);
        }

        // (Until its ground is made, each frame tries again.)
        if (!_mapWhole || !map.SameAs(_mapDrawn))
        {
            _mapWhole = _map.GroundsMade.IsCompleted;
            using var on = Graphics.FromImage(_mapPicture);
            _map.Draw(on, size, map, (float)layout.Scale * 1.25f);
            _mapWhole &= _map.GroundsMade.IsCompleted;
            _mapDrawn = map;
        }

        var state = g.Save();
        g.ResetTransform();
        Copy(g, _mapPicture, Corner(box, layout.Scale));
        g.Restore(state);
        using var border = new Pen(Color.FromArgb(120, 150, 120, 70));
        using var crest = new Pen(Color.FromArgb(200, gold), 2f);
        g.DrawRectangle(border, box);
        g.DrawLine(crest, box.X + 1, box.Y + 1, box.Right - 1, box.Y + 1);
    }
}
