using System.Collections.Immutable;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using D2Dotnet.Data;

namespace D2Dotnet.Overlay;

// Their items as pictures where the game's inventory has them (the ItemsView says where), and the game's tooltip of the one
// the user's pointer is on. The parts are drawn once into pictures that are only copied each frame, until something on
// them, the window or the room for them changes; the tooltip likewise.
public sealed partial class OverlayRenderer
{
    // The game's silhouettes in empty slots, by its number for the place of the body.
    private static readonly ImmutableArray<string> Silhouettes = ["", "headarmor", "amulet", "chestarmor", "weapon", "shield", "ring", "ring", "belt", "boots", "glove", "weapon", "shield"];

    private static readonly Color Lines = Color.FromArgb(150, 92, 76, 58), Lacking = Color.FromArgb(150, 110, 0, 0), Pointed = Color.FromArgb(255, 0, 62, 0);

    private readonly Dictionary<ItemPicture, Bitmap> _itemPictures = [];
    private readonly List<(Bitmap Picture, System.Drawing.Point At)> _panels = [];
    private readonly Dictionary<string, float> _widths = new(StringComparer.Ordinal);
    private readonly Bitmap _ruler = new(1, 1, PixelFormat.Format32bppPArgb);
    private (ItemsPanelModel? Items, IReadOnlyList<WishGoal> Wishes, double Scale, IReadOnlyList<KeyValuePair<ItemPanel, Rectangle>> Places)? _drawn;
    private (ItemSpot Spot, Size Window, Bitmap Picture, System.Drawing.Point At)? _tip;
    private ItemsView? _view;
    private double _viewScale = 1;
    private ItemSpot? _pointed;

    /// <summary>The game's own pictures of its panels and slots; null: plain frames.</summary>
    internal InterfaceArt? Art { get; init; }

    /// <summary>Where the user's pointer is in the window (its pixels), or null when it is not over it.</summary>
    internal System.Drawing.Point? Pointer { get; set; }

    /// <summary>The view last drawn.</summary>
    internal ItemsView? View => _view;

    /// <summary>The tooltip last drawn, or null for none.</summary>
    internal Tooltip? Tip { get; private set; }

    /// <summary>How many pictures of parts and tooltips were made so far: what a frame costs, the rest of it is copied.</summary>
    internal int Made { get; private set; }

    /// <summary>True when the pointer at <paramref name="pointer"/> is on something else than when last drawn.</summary>
    internal bool IsElsewhere(System.Drawing.Point? pointer) => !Equals(SpotAt(pointer), _pointed);

    private ItemSpot? SpotAt(System.Drawing.Point? pointer) =>
        pointer is { } at ? _view?.At(new PointF((float)(at.X / _viewScale), (float)(at.Y / _viewScale))) : null;

    private void DrawItems(Graphics g, OverlayLayout layout, OverlayScene scene, Color gold)
    {
        var (items, wishes) = (scene.Items, scene.Wishes);
        (_view, _viewScale, _pointed, Tip) = (null, layout.Scale, null, null);
        if (items is null && wishes.Count == 0)
            return;
        var view = _view = ItemsView.Of(layout, items, wishes, WidthOf);
        if (_drawn is not { } last || last.Scale != layout.Scale || !Equals(last.Items, items) || !last.Wishes.SequenceEqual(wishes) || !last.Places.SequenceEqual(view.Panels))
        {
            ForgetPanels();
            foreach (var (panel, box) in view.Panels)
                _panels.Add((Drawn(box, layout.Scale, p => DrawPanel(p, view, panel, box, items, gold)), Corner(box, layout.Scale)));
            _drawn = (items, wishes, layout.Scale, [.. view.Panels]);
        }

        var state = g.Save();
        g.ResetTransform();
        foreach (var (picture, at) in _panels)
            Copy(g, picture, at);
        g.Restore(state);

        _pointed = SpotAt(Pointer);
        if (_pointed is not { } spot)
            return;
        if (spot.Subject is ItemIcon icon)
            DrawIcon(g, view, spot.Box, icon, spot.Panel, pointed: true);
        g.ResetTransform();
        DrawTip(g, spot, layout);
        g.Restore(state);
        g.ScaleTransform((float)layout.Scale, (float)layout.Scale);
    }

    private static System.Drawing.Point Corner(Rectangle box, double scale) => new((int)Math.Round(box.X * scale), (int)Math.Round(box.Y * scale));

    private static void Copy(Graphics g, Bitmap picture, System.Drawing.Point at)
    {
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(picture, new Rectangle(at, picture.Size), 0, 0, picture.Width, picture.Height, GraphicsUnit.Pixel);
    }

    // A part drawn into a picture of its own, in the layout's units from the window's corner.
    private Bitmap Drawn(Rectangle box, double scale, Action<Graphics> draw)
    {
        Made++;
        var picture = new Bitmap((int)Math.Ceiling(box.Width * scale) + 1, (int)Math.Ceiling(box.Height * scale) + 1, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(picture);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var corner = Corner(box, scale);
        g.TranslateTransform(-corner.X, -corner.Y);
        g.ScaleTransform((float)scale, (float)scale);
        draw(g);
        return picture;
    }

    private void DrawPanel(Graphics g, ItemsView view, ItemPanel panel, Rectangle box, ItemsPanelModel? items, Color gold)
    {
        if (panel == ItemPanel.Wishes)
        {
            DrawWishes(g, view, box, gold);
            return;
        }

        if (panel == ItemPanel.Belt)
        {
            for (var x = 0; x < ItemsView.BeltColumns; x++)
            {
                for (var y = 1; y < items!.BeltRows; y++)
                    DrawCell(g, view.BeltCell(y * ItemsView.BeltColumns + x));
            }
        }
        else
        {
            DrawGround(g, view, panel, box, items!, gold);
        }

        if (panel == ItemPanel.Bag && view.Stash.Width > 0)
        {
            using var ground = new SolidBrush(Color.FromArgb(170, 12, 10, 8));
            using var edge = new Pen(Lines);
            g.FillRectangle(ground, view.Stash);
            g.DrawRectangle(edge, view.Stash.X, view.Stash.Y, view.Stash.Width - 1, view.Stash.Height - 1);
            Write(g, $"Stash: {items!.Stash.Sum(s => s.Count)} items", gold, view.Stash.X + 6, view.Stash.Y + (view.Stash.Height - view.Row) / 2, view.Zoom);
        }

        foreach (var spot in view.Spots.Where(s => s.Panel == panel))
        {
            if (spot.Subject is ItemIcon icon)
                DrawIcon(g, view, spot.Box, icon, panel, pointed: false);
        }
    }

    // The game's own panel with its empty slots, under a row with whose it is.
    private void DrawGround(Graphics g, ItemsView view, ItemPanel panel, Rectangle box, ItemsPanelModel items, Color gold)
    {
        using (var head = new SolidBrush(Color.FromArgb(190, 12, 10, 8)))
            g.FillRectangle(head, box.X, box.Y, box.Width, view.Row);
        Write(g, panel switch { ItemPanel.Bag => "In their bag (not worn)", ItemPanel.Mercenary => "Worn by the mercenary", _ => "Worn by them" }, gold, box.X + 6, box.Y, view.Zoom);
        var part = ItemsView.InGame(panel);
        var room = view.Place(panel, part);
        if (Art?.Of(panel == ItemPanel.Mercenary ? "panel/hireling/hirelingpanel" : "panel/inventory/background") is { } ground)
        {
            // (The small pictures are half the size of the layouts.)
            using var see = new ImageAttributes();
            see.SetColorMatrix(new ColorMatrix { Matrix33 = 0.9f });
            g.DrawImage(BitmapOf(ground), [room.Location, new PointF(room.Right, room.Y), new PointF(room.X, room.Bottom)], new RectangleF(part.X / 2f, part.Y / 2f, part.Width / 2f, part.Height / 2f), GraphicsUnit.Pixel, see);
        }
        else
        {
            using var plain = new SolidBrush(Color.FromArgb(200, 20, 18, 16));
            g.FillRectangle(plain, room);
        }

        if (panel == ItemPanel.Bag)
        {
            if (Art is null)
            {
                for (var i = 0; i < ItemsView.Columns * ItemsView.Rows; i++)
                    DrawCell(g, view.Cells(i % ItemsView.Columns, i / ItemsView.Columns));
            }

            return;
        }

        var (slots, worn) = panel == ItemPanel.Mercenary ? (ItemsView.MercenarySlots, items.Mercenary) : (ItemsView.Slots, items.Worn);
        foreach (var (place, inGame) in slots)
        {
            var slot = view.Place(panel, inGame);
            // (The second weapons' slots are ours, between the game's own: it keeps them behind a tab.)
            if (Art is null || place > 10)
                DrawCell(g, slot);
            if (worn.All(i => i.X != place) && Art?.Of($"panel/inventory/inventory_paperdoll_{Silhouettes[place]}") is { } empty)
                DrawPicture(g, empty, slot, view.Cell / 49);
            if (place is 11 or 12)
                Write(g, "2nd", Color.FromArgb(150, 145, 130), slot.X + 3, slot.Y + 1, view.Zoom * 0.8f);
        }
    }

    private static void DrawCell(Graphics g, RectangleF cell)
    {
        using var ground = new SolidBrush(Color.FromArgb(190, 8, 8, 8));
        using var edge = new Pen(Lines, 0.8f);
        g.FillRectangle(ground, cell);
        g.DrawRectangle(edge, cell.X, cell.Y, cell.Width, cell.Height);
    }

    // An item in its cells: the ground in its quality's colour as the game's is blue (red where who has it cannot use it,
    // green under the pointer), its picture whole, what is in its sockets, how many it is.
    private void DrawIcon(Graphics g, ItemsView view, RectangleF box, ItemIcon item, ItemPanel panel, bool pointed)
    {
        var inside = RectangleF.Inflate(box, -0.7f, -0.7f);
        var tone = item.About.Tone == ItemTone.Plain ? Color.FromArgb(40, 40, 150) : TipWords.ColourOf(item.About.Tone);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var ground = new SolidBrush(pointed ? Pointed : item.IsLacking ? Lacking : Color.FromArgb(46, tone)))
            g.FillRectangle(ground, inside);
        if (item.About.Tone != ItemTone.Plain)
        {
            using var edge = new Pen(Color.FromArgb(200, tone), 1.2f);
            g.DrawRectangle(edge, inside.X, inside.Y, inside.Width, inside.Height);
        }

        // (As large as in the game, smaller only where its place is: one worn in the second set.)
        var state = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var room = box;
        if (item.Picture is { } picture)
            room = DrawPicture(g, picture, box, (panel == ItemPanel.Belt ? box.Height / Math.Max(1, item.Height) : view.Cell) / 49);
        else
            Write(g, item.About.Name, TipWords.ColourOf(item.About.Tone), box.X + 2, box.Y + 1, view.Zoom * 0.7f);
        var places = ItemsView.Sockets(item.About.Sockets, item.Width, item.Height);
        var side = Math.Min(view.Cell * 0.5f, room.Width / Math.Max(1, item.Width) * 0.6f);
        for (var i = 0; i < places.Count; i++)
        {
            var at = new RectangleF(box.X + box.Width * places[i].X / item.Width - side / 2, box.Y + box.Height * places[i].Y / item.Height - side / 2, side, side);
            if (Art?.Of("panel/gemsocket") is { } socket)
            {
                DrawPicture(g, socket, at, side / socket.Width);
            }
            else
            {
                using var hole = new SolidBrush(Color.FromArgb(170, 0, 0, 0));
                g.FillEllipse(hole, at);
            }

            if (i < item.Socketed.Count && item.Socketed[i] is { } filling)
                DrawPicture(g, filling, at, side / filling.Width);
        }

        g.Restore(state);
        if (item.Count > 1)
        {
            var count = item.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Write(g, count, Color.White, box.Right - WidthOf(count) * view.Zoom - 2, box.Bottom - view.Row + 2, view.Zoom);
        }

        if (panel == ItemPanel.Belt || item.About.IsIdentified)
            return;
        Write(g, "?", Color.FromArgb(252, 70, 70), box.X + 3, box.Y + 1, view.Zoom);
    }

    private void DrawWishes(Graphics g, ItemsView view, Rectangle box, Color gold)
    {
        using (var ground = new SolidBrush(Color.FromArgb(185, 12, 10, 8)))
            g.FillRectangle(ground, box);
        using (var edge = new Pen(Lines))
            g.DrawRectangle(edge, box.X, box.Y, box.Width - 1, box.Height - 1);
        Write(g, "What the character is after", gold, box.X + 6 * view.Zoom, box.Y + 3 * view.Zoom, view.Zoom);
        foreach (var row in view.Wishes)
        {
            foreach (var (at, text) in row.Name)
                Write(g, text, TipWords.ColourOf(row.Goal.Tone), at.X, at.Y, view.Zoom);
            foreach (var (place, part, had) in row.Parts)
            {
                var inside = RectangleF.Inflate(place, -1, -1);
                using (var ground = new SolidBrush(had ? Color.FromArgb(120, 20, 100, 20) : Color.FromArgb(120, 110, 0, 0)))
                    g.FillRectangle(ground, inside);
                if (part.Picture is { } picture)
                    DrawPicture(g, picture, inside, Math.Min(inside.Width / picture.Width, inside.Height / picture.Height));
                else
                    Write(g, "?", Color.White, place.X + place.Width / 3, place.Y, view.Zoom);
            }
        }
    }

    private void DrawTip(Graphics g, ItemSpot spot, OverlayLayout layout)
    {
        if (_tip is not { } tip || !tip.Spot.Equals(spot) || tip.Window != layout.Window)
        {
            Made++;
            _tip?.Picture.Dispose();
            var scale = (float)layout.Scale;
            var made = Tooltip.Over(new RectangleF(spot.Box.X * scale, spot.Box.Y * scale, spot.Box.Width * scale, spot.Box.Height * scale), layout.Window, TipWords.Of(spot.Subject), _letters.Width);
            var picture = new Bitmap(made.Box.Width, made.Box.Height, PixelFormat.Format32bppPArgb);
            using (var ink = Graphics.FromImage(picture))
            {
                ink.Clear(Color.FromArgb(191, 0, 0, 0));
                using var edge = new Pen(Color.FromArgb(68, 68, 68));
                ink.DrawRectangle(edge, 0, 0, made.Box.Width - 1, made.Box.Height - 1);
                foreach (var rule in made.Rules)
                    ink.DrawLine(edge, 0, rule, made.Box.Width, rule);
                ink.SmoothingMode = SmoothingMode.AntiAlias;
                ink.PixelOffsetMode = PixelOffsetMode.HighQuality;
                foreach (var piece in made.Pieces)
                {
                    using var brush = new SolidBrush(piece.Ink);
                    _letters.Draw(ink, piece.Text, brush, piece.X, piece.Y, made.Em);
                }
            }

            _tip = tip = (spot, layout.Window, picture, made.Box.Location);
            _tipShown = made;
        }

        Tip = _tipShown;
        Copy(g, tip.Picture, tip.At);
    }

    private Tooltip? _tipShown;

    // Small text with a shadow under it, as it stands on pictures.
    private void Write(Graphics g, string text, Color colour, float x, float y, float zoom)
    {
        using var font = new Font(_small.FontFamily, _small.Size * zoom, _small.Style, GraphicsUnit.Pixel);
        using var shade = new SolidBrush(Color.FromArgb(220, 0, 0, 0));
        using var ink = new SolidBrush(colour);
        g.DrawString(text, font, shade, x + 1, y + 1, StringFormat.GenericTypographic);
        g.DrawString(text, font, ink, x, y, StringFormat.GenericTypographic);
    }

    private float WidthOf(string text)
    {
        if (_widths.TryGetValue(text, out var width))
            return width;
        using var g = Graphics.FromImage(_ruler);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        return _widths[text] = g.MeasureString(text, _small, PointF.Empty, StringFormat.GenericTypographic).Width + 1;
    }

    // In the middle of its room at the given size, smaller where it would not fit: where it is.
    private RectangleF DrawPicture(Graphics g, ItemPicture picture, RectangleF room, float size)
    {
        var by = Math.Min(size, Math.Min(room.Width / picture.Width, room.Height / picture.Height));
        var (width, height) = (picture.Width * by, picture.Height * by);
        var at = new RectangleF(room.X + (room.Width - width) / 2, room.Y + (room.Height - height) / 2, width, height);
        g.DrawImage(BitmapOf(picture), at, new RectangleF(0, 0, picture.Width, picture.Height), GraphicsUnit.Pixel);
        return at;
    }

    private Bitmap BitmapOf(ItemPicture picture)
    {
        if (_itemPictures.TryGetValue(picture, out var known))
            return known;
        return _itemPictures[picture] = ToBitmap(picture);
    }

    /// <summary>The game's picture as a bitmap.</summary>
    internal static Bitmap ToBitmap(ItemPicture picture)
    {
        var bitmap = new Bitmap(picture.Width, picture.Height, PixelFormat.Format32bppArgb);
        var data = bitmap.LockBits(new Rectangle(System.Drawing.Point.Empty, bitmap.Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        var pixels = picture.Pixels.ToArray();
        for (var i = 0; i < pixels.Length; i += 4)
            (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
        Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
        bitmap.UnlockBits(data);
        return bitmap;
    }

    private void ForgetPanels()
    {
        foreach (var (picture, _) in _panels)
            picture.Dispose();
        _panels.Clear();
        _drawn = null;
    }

    private void DisposeItems()
    {
        ForgetPanels();
        _tip?.Picture.Dispose();
        foreach (var picture in _itemPictures.Values)
            picture.Dispose();
        _itemPictures.Clear();
        _ruler.Dispose();
        _letters.Dispose();
    }
}
