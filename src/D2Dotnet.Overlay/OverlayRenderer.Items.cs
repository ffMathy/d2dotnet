using System.Drawing;
using D2Dotnet.Game;

namespace D2Dotnet.Overlay;

// The items card: what she carries and wears, with what each gives.
public sealed partial class OverlayRenderer
{
    private const int ItemPad = 12, ItemRow = 17, ItemInner = OverlayLayout.CardWidth - 2 * ItemPad;

    // A line of the card: a heading, an item's name (with its base beside it) or what it gives, with its height.
    private sealed record ItemText(string Text, string Beside, Color Ink, int Height, bool Heading = false, bool Specs = false, Color? BesideInk = null);

    // Under the skills: carried things first, then the belt, then what she wears. What does not fit at the window's size is
    // told in fewer words first (each item's stats on one line, then what she wears as a list of names), and cut with "and N more" last.
    private void DrawItems(Graphics g, OverlayLayout layout, OverlayScene scene, Color gold)
    {
        if (scene.Items is not { IsEmpty: false } items)
            return;
        var whole = ItemsText(g, items, gold, specLines: 9, wornSpecs: true);
        var least = 2 * ItemPad + 22 + 5 * ItemRow;
        if (layout.Place(OverlaySide.Right, HeightOf(whole), least) is not { } box)
            return;
        var lines = whole;
        foreach (var (specLines, wornSpecs) in new[] { (2, true), (1, true), (1, false) })
        {
            if (HeightOf(lines) <= box.Height)
                break;
            lines = ItemsText(g, items, gold, specLines, wornSpecs);
        }

        // (Told shorter it may need less than the place it was given.)
        box = box with { Height = Math.Min(box.Height, HeightOf(lines)) };
        Panel(g, box, gold);
        using var cut = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter };
        using var wrap = new StringFormat { Trimming = StringTrimming.EllipsisWord };
        using (var brush = new SolidBrush(gold))
            g.DrawString(items.Stashed > 0 ? $"Items · {items.Stashed} in the stash" : "Items", _title, brush, new RectangleF(box.X + ItemPad, box.Y + ItemPad - 2, ItemInner, 22), cut);
        var y = box.Y + ItemPad + 20;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var more = lines.Skip(i).Count(l => l is { Heading: false, Specs: false });
            // (Room kept for "and N more" until the last line.)
            if (y + line.Height + (i < lines.Count - 1 ? ItemRow : 0) > box.Bottom - ItemPad + 4 && HeightOf(lines) > box.Height)
            {
                using var dim = new SolidBrush(Color.FromArgb(160, 150, 130));
                if (more > 0)
                    g.DrawString($"and {more} more", _small, dim, box.X + ItemPad, y);
                return;
            }

            using var ink = new SolidBrush(line.Ink);
            var at = new RectangleF(box.X + ItemPad, y, ItemInner, line.Height);
            g.DrawString(line.Text, _small, ink, at, line.Specs ? wrap : cut);
            if (line.Beside.Length > 0)
            {
                using var beside = new SolidBrush(line.BesideInk ?? Color.FromArgb(150, 145, 130));
                var from = g.MeasureString(line.Text, _small).Width;
                if (from < ItemInner - 40)
                    g.DrawString(line.Beside, _small, beside, new RectangleF(at.X + from, y, ItemInner - from, line.Height), cut);
            }

            y += line.Height;
        }
    }

    private static int HeightOf(List<ItemText> lines) => ItemPad + 20 + lines.Sum(l => l.Height) + ItemPad - 4;

    private List<ItemText> ItemsText(Graphics g, ItemsPanelModel items, Color gold, int specLines, bool wornSpecs)
    {
        var lines = new List<ItemText>();
        var (heading, plain, specs) = (Color.FromArgb(200, gold), Color.FromArgb(225, 220, 205), Color.FromArgb(150, 165, 215));
        int Wrapped(string text, int most)
        {
            var measured = g.MeasureString(text, _small, ItemInner).Height;
            return (int)Math.Ceiling(Math.Min(measured, _small.GetHeight(96) * most + 2));
        }

        void Add(ItemLine item, bool withSpecs)
        {
            // (Little to tell goes beside the name: "Grand Charm +27 to Life".)
            var beside = item.Base.Length > 0 && withSpecs ? $"{item.Base} · {item.Specs}" : item.Specs;
            if (withSpecs && item.Specs.Length > 0 && g.MeasureString(item.Name, _small).Width + g.MeasureString(beside, _small).Width <= ItemInner)
            {
                lines.Add(new ItemText(item.Name, beside, ColourOf(item), ItemRow, BesideInk: specs));
                return;
            }

            lines.Add(new ItemText(item.Name, item.Base, ColourOf(item), ItemRow));
            if (withSpecs && item.Specs.Length > 0)
                lines.Add(new ItemText(item.Specs, "", specs, Wrapped(item.Specs, specLines), Specs: true));
        }

        void Together(string title, IReadOnlyList<string> things)
        {
            if (things.Count == 0)
                return;
            var text = title + string.Join(", ", things);
            lines.Add(new ItemText(text, "", plain, Wrapped(text, Math.Max(2, specLines)), Specs: true));
        }

        if (items.Carried.Count + items.Plain.Count > 0)
            lines.Add(new ItemText("Carried", "", heading, ItemRow + 2, Heading: true));
        foreach (var item in items.Carried)
            Add(item, withSpecs: true);
        Together("", items.Plain);
        Together("Belt: ", items.Belt);
        if (!wornSpecs)
        {
            Together("Worn: ", [.. items.Worn.Select(w => w.Name)]);
            return lines;
        }

        if (items.Worn.Count > 0)
            lines.Add(new ItemText("Worn", "", heading, ItemRow + 2, Heading: true));
        foreach (var item in items.Worn)
            Add(item, withSpecs: true);
        return lines;
    }

    // The colour the game writes an item's name in.
    private static Color ColourOf(ItemLine item) => item switch
    {
        { IsRuneword: true } or { Quality: ItemQuality.Unique } => Color.FromArgb(214, 196, 140),
        { Quality: ItemQuality.Magic } => Color.FromArgb(135, 150, 255),
        { Quality: ItemQuality.Rare } => Color.FromArgb(250, 240, 110),
        { Quality: ItemQuality.Set } => Color.FromArgb(80, 225, 90),
        { Quality: ItemQuality.Crafted } => Color.FromArgb(255, 175, 60),
        _ => Color.FromArgb(235, 230, 215),
    };
}
