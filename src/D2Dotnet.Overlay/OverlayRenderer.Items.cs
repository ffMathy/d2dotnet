using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using D2Dotnet.Data;

namespace D2Dotnet.Overlay;

// Her items as cards in the columns the window leaves free, in pages that turn by themselves. The pages are laid out once
// and the one shown drawn once, into pictures that are only copied each frame: until an item, the window or the free room changes.
public sealed partial class OverlayRenderer
{
    // How much of the window's width stays free in the middle: less in a town, where nobody fights.
    private const double MiddleInTown = 0.26, MiddleOutside = 0.5;
    private const int LeastColumn = 130, ItemHeading = 28;

    private readonly Dictionary<ItemPicture, Bitmap> _itemPictures = [];
    private readonly List<(Bitmap Picture, System.Drawing.Point At)> _shown = [];
    private readonly Bitmap _ruler = new(1, 1, PixelFormat.Format32bppPArgb);
    private (ItemsPanelModel Items, IReadOnlyList<WishGoal> Wishes, double Scale, IReadOnlyList<Rectangle> Columns)? _laidOut;
    private IReadOnlyList<IReadOnlyList<PlacedCard>> _pages = [];
    private (Font Text, Font Name, double Zoom)? _cardFonts;
    private int _page = -1, _drawnPage = -1;
    private DateTime _turned;

    /// <summary>The page of her items shown.</summary>
    internal int ItemPage => _page;

    /// <summary>The pages her items took when last laid out.</summary>
    internal IReadOnlyList<IReadOnlyList<PlacedCard>> ItemPages => _pages;

    private void DrawItems(Graphics g, OverlayLayout layout, OverlayScene scene, Color gold)
    {
        var (items, wishes) = (scene.Items ?? new ItemsPanelModel(), scene.Wishes);
        if (items.IsEmpty && wishes.Count == 0)
            return;
        var measures = CardMeasures.For(layout.Scale);
        var columns = layout.Columns(measures.Width, measures.Between, LeastColumn, scene.InTown ? MiddleInTown : MiddleOutside);
        var heading = (int)(ItemHeading * measures.Zoom);
        if (_laidOut is not { } last || last.Scale != layout.Scale || !last.Items.Equals(items) || !last.Wishes.SequenceEqual(wishes) || !last.Columns.SequenceEqual(columns))
        {
            _laidOut = (items, wishes, layout.Scale, columns);
            var measure = Measure(measures, layout.Scale);
            _pages = CardPages.Arrange([.. WishCards.Of(wishes, measure, measures), .. ItemCards.Of(items, measure, measures)], columns, measures, heading);
            _drawnPage = -1;
        }

        if (_pages.Count == 0)
            return;
        if (_page < 0 || _page >= _pages.Count)
            (_page, _turned) = (0, scene.Now);
        else if (scene.Now - _turned >= CardPages.TimeFor(_pages[_page]))
            (_page, _turned) = ((_page + 1) % _pages.Count, scene.Now);
        if (_drawnPage != _page)
            DrawPage(_pages[_page], measures, layout.Scale);

        var state = g.Save();
        g.ResetTransform();
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        foreach (var (picture, at) in _shown)
            g.DrawImage(picture, new Rectangle(at, picture.Size), 0, 0, picture.Width, picture.Height, GraphicsUnit.Pixel);
        g.Restore(state);
        DrawItemHeading(g, new Rectangle(columns[0].X, columns[0].Y, measures.Width, heading - measures.Between / 2), items, scene.Now, measures, layout.Scale, gold);
    }

    // "Items, page 2 of 4", with the time passed of the page as a thin line under it.
    private void DrawItemHeading(Graphics g, Rectangle bar, ItemsPanelModel items, DateTime now, CardMeasures measures, double scale, Color gold)
    {
        var fonts = FontsOf(measures);
        var measure = Measure(measures, scale);
        using var ink = new SolidBrush(gold);
        using var dim = new SolidBrush(Color.FromArgb(190, 180, 155));
        using var back = new SolidBrush(Color.FromArgb(170, 12, 10, 8));
        g.FillRectangle(back, bar);
        g.DrawString("Items", fonts.Text, ink, bar.X + measures.Pad, bar.Y + 2, StringFormat.GenericTypographic);
        if (items.Stashed > 0)
            g.DrawString($"{items.Stashed} in the stash", fonts.Text, dim, bar.X + 2 * measures.Pad + measure("Items", CardFont.Text), bar.Y + 2, StringFormat.GenericTypographic);
        if (_pages.Count < 2)
            return;
        var page = $"page {_page + 1} of {_pages.Count}";
        g.DrawString(page, fonts.Text, ink, bar.Right - measures.Pad - measure(page, CardFont.Text), bar.Y + 2, StringFormat.GenericTypographic);
        var passed = Math.Clamp((now - _turned) / CardPages.TimeFor(_pages[_page]), 0, 1);
        g.FillRectangle(ink, bar.X, bar.Bottom - 2, (float)(bar.Width * passed), 2);
    }

    // The page's cards, a picture to a card.
    private void DrawPage(IReadOnlyList<PlacedCard> page, CardMeasures measures, double scale)
    {
        ForgetPage();
        _drawnPage = _page;
        foreach (var card in page)
        {
            var at = new System.Drawing.Point((int)Math.Round(card.Box.X * scale), (int)Math.Round(card.Box.Y * scale));
            var picture = new Bitmap((int)Math.Ceiling(card.Box.Width * scale), (int)Math.Ceiling(card.Box.Height * scale), PixelFormat.Format32bppPArgb);
            _shown.Add((picture, at));
            using var g = Graphics.FromImage(picture);
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.ScaleTransform((float)scale, (float)scale);
            DrawCard(g, card, measures);
        }
    }

    private void DrawCard(Graphics g, PlacedCard placed, CardMeasures measures)
    {
        var (card, fonts) = (placed.Card, FontsOf(measures));
        var box = new Rectangle(0, 0, placed.Box.Width, placed.Box.Height);
        using (var ground = new LinearGradientBrush(box, Color.FromArgb(205, 17, 14, 12), Color.FromArgb(190, 9, 8, 8), 90f))
            g.FillRectangle(ground, box);
        // (A breath of its colour behind the name.)
        var band = new Rectangle(0, 0, box.Width, measures.Line(CardFont.Name) + measures.Pad);
        using (var glow = new LinearGradientBrush(band, Color.FromArgb(42, card.Edge), Color.FromArgb(0, card.Edge), 90f) { WrapMode = WrapMode.TileFlipXY })
            g.FillRectangle(glow, band);
        using (var edge = new Pen(Color.FromArgb(150, card.Edge)))
            g.DrawRectangle(edge, 0.5f, 0.5f, box.Width - 1.5f, box.Height - 1.5f);

        var pictured = placed.IsFirst && card.Picture is not null;
        if (pictured)
            DrawPicture(g, card.Picture!, new Rectangle(new System.Drawing.Point(measures.Pad, measures.Pad), measures.Picture));
        var y = measures.Pad;
        foreach (var line in placed.Lines)
        {
            if (line.Pieces.Count == 0)
            {
                using var rule = new Pen(Color.FromArgb(70, card.Edge));
                var from = pictured && y + line.Height < measures.Pad + measures.Picture.Height ? measures.Picture.Width + 2 * measures.Pad : measures.Pad;
                g.DrawLine(rule, from, y + line.Height / 2, box.Width - measures.Pad, y + line.Height / 2);
            }

            foreach (var piece in line.Pieces)
            {
                var x = piece.X;
                if (piece.Picture is { } icon)
                {
                    DrawPicture(g, icon, new Rectangle((int)x, y, measures.Icon, measures.Icon));
                    x += measures.Icon + measures.Pad / 3;
                }

                using var ink = new SolidBrush(piece.Ink);
                g.DrawString(piece.Text, line.Font == CardFont.Name ? fonts.Name : fonts.Text, ink, x, y, StringFormat.GenericTypographic);
            }

            y += line.Height;
        }
    }

    // Whole in the middle of the room it has.
    private void DrawPicture(Graphics g, ItemPicture picture, Rectangle room)
    {
        if (!_itemPictures.TryGetValue(picture, out var bitmap))
            _itemPictures[picture] = bitmap = BitmapOf(picture);
        var by = Math.Min(room.Width / (float)picture.Width, room.Height / (float)picture.Height);
        var (width, height) = (picture.Width * by, picture.Height * by);
        g.DrawImage(bitmap, new RectangleF(room.X + (room.Width - width) / 2, room.Y + (room.Height - height) / 2, width, height),
            new RectangleF(0, 0, picture.Width, picture.Height), GraphicsUnit.Pixel);
    }

    private static Bitmap BitmapOf(ItemPicture picture)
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

    // Widths as the cards' pictures draw them: at the same scale, with the same fitting to pixels.
    internal TextWidth Measure(CardMeasures measures, double scale)
    {
        var fonts = FontsOf(measures);
        return (text, font) =>
        {
            using var g = Graphics.FromImage(_ruler);
            using var format = new StringFormat(StringFormat.GenericTypographic);
            format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.ScaleTransform((float)scale, (float)scale);
            return g.MeasureString(text, font == CardFont.Name ? fonts.Name : fonts.Text, System.Drawing.PointF.Empty, format).Width;
        };
    }

    private (Font Text, Font Name) FontsOf(CardMeasures measures)
    {
        if (_cardFonts is not { } fonts || fonts.Zoom != measures.Zoom)
        {
            _cardFonts?.Text.Dispose();
            _cardFonts?.Name.Dispose();
            fonts = (Pixels(CardMeasures.TextSize), Pixels(16), measures.Zoom);
            _cardFonts = fonts;
        }

        return (fonts.Text, fonts.Name);

        Font Pixels(double size) => new(_small.FontFamily, (float)(size * measures.Zoom), FontStyle.Regular, GraphicsUnit.Pixel);
    }

    private void ForgetPage()
    {
        foreach (var (picture, _) in _shown)
            picture.Dispose();
        _shown.Clear();
        _drawnPage = -1;
    }

    private void DisposeItems()
    {
        ForgetPage();
        foreach (var picture in _itemPictures.Values)
            picture.Dispose();
        _itemPictures.Clear();
        _cardFonts?.Text.Dispose();
        _cardFonts?.Name.Dispose();
        _ruler.Dispose();
    }
}
