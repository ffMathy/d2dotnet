using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using D2Dotnet.Automation.World;
using D2Dotnet.Maps;

namespace D2Dotnet.Overlay.Minimap;

/// <summary>Draws a <see cref="MinimapScene"/>: the map, the character on it, their paths and all that is marked on it.</summary>
internal sealed class MinimapRenderer : IDisposable
{
    // (The game is seen through it.)
    private static readonly Color Dark = Color.FromArgb(150, 11, 11, 16);
    private readonly Dictionary<MapLevel, Task<MinimapGround>> _grounds = new(ReferenceEqualityComparer.Instance);
    private readonly FontFamily? _text, _title;

    /// <summary>A renderer that writes in <paramref name="text"/> and <paramref name="title"/> (Segoe UI and Georgia without).</summary>
    public MinimapRenderer(FontFamily? text = null, FontFamily? title = null) => (_text, _title) = (text, title);

    /// <summary>Done once every ground asked for so far is made: each is made off the drawing's thread, and drawn from the next frame on.</summary>
    internal Task GroundsMade => Task.WhenAll(_grounds.Values);

    /// <summary>Draws <paramref name="scene"/> on <paramref name="g"/>, a surface of <paramref name="size"/>, its marks and words <paramref name="unit"/> times their usual size.</summary>
    public void Draw(Graphics g, Size size, MinimapScene scene, float unit)
    {
        g.Clear(Dark);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        var me = scene.Me;
        // From the ground's pictures to the map's pixels.
        var frame = scene.Frame ?? new MinimapFrame(new PointF(me.X, me.Y), MinimapZoom.Nearest);
        var scale = size.Height / (frame.Shown * MinimapGround.Scale / 2);
        var middle = MinimapGround.Flat(frame.Middle.X + 0.5, frame.Middle.Y + 0.5);
        PointF At(Point world)
        {
            var flat = MinimapGround.Flat(world.X + 0.5, world.Y + 0.5);
            return new PointF((flat.X - middle.X) * scale + size.Width / 2f, (flat.Y - middle.Y) * scale + size.Height / 2f);
        }

        DrawGround(g, size, scene, middle, scale);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        DrawPaths(g, scene, At, unit);
        foreach (var mark in scene.Marks)
            DrawMark(g, mark.Kind, At(mark.At), unit);
        DrawCharacter(g, At(me), unit);
        var title = DrawLegend(g, size, scene, unit);
        DrawNames(g, size, scene, At, unit, title);
        g.SmoothingMode = SmoothingMode.Default;
    }

    private void DrawGround(Graphics g, Size size, MinimapScene scene, PointF middle, float scale)
    {
        if (scene.Level is not { } level)
            return;
        var shown = scene.Beside.Append(level).ToList();
        // Only the levels in sight are kept: a picture is some 10 to 30 MB.
        foreach (var gone in _grounds.Keys.Where(k => !shown.Contains(k)).ToList())
        {
            Drop(_grounds[gone]);
            _grounds.Remove(gone);
        }

        g.InterpolationMode = InterpolationMode.Bilinear;
        g.PixelOffsetMode = PixelOffsetMode.HighSpeed;
        using var dim = new ImageAttributes();
        dim.SetColorMatrix(new ColorMatrix { Matrix33 = 0.4f });
        foreach (var at in shown)
        {
            // (A wide level takes some tenths of a second: the overlay is not held up for it.)
            if (!_grounds.TryGetValue(at, out var made))
                _grounds[at] = made = DetachedStart.Run(() => Task.Run(() => MinimapGround.Of(at)));
            if (!made.IsCompletedSuccessfully)
                continue;
            var ground = made.Result;
            // Only the part in sight is drawn.
            var corner = ground.Corner;
            var left = middle.X - corner.X - size.Width / 2f / scale;
            var top = middle.Y - corner.Y - size.Height / 2f / scale;
            var part = RectangleF.Intersect(new RectangleF(left, top, size.Width / scale, size.Height / scale), new RectangleF(0, 0, ground.Picture.Width, ground.Picture.Height));
            if (part.Width <= 0 || part.Height <= 0)
                continue;
            var to = new RectangleF((part.X - left) * scale, (part.Y - top) * scale, part.Width * scale, part.Height * scale);
            // (Drawn smaller than half, every other line of the ground would be lost.)
            var picture = scale < 0.6 ? ground.Half : ground.Picture;
            if (picture == ground.Half)
                part = new RectangleF(part.X / 2, part.Y / 2, part.Width / 2, part.Height / 2);
            g.DrawImage(picture, [to.Location, new PointF(to.Right, to.Top), new PointF(to.Left, to.Bottom)], part, GraphicsUnit.Pixel, ReferenceEquals(at, level) ? null : dim);
        }
    }

    private static void DrawPaths(Graphics g, MinimapScene scene, Func<Point, PointF> at, float unit)
    {
        if (scene.Walk.Count > 1)
        {
            var walk = scene.Walk.Select(at).ToArray();
            using var glow = new Pen(Color.FromArgb(60, 255, 255, 255), 6 * unit) { LineJoin = LineJoin.Round };
            using var line = new Pen(Color.FromArgb(245, 245, 240), 1.8f * unit) { DashPattern = [3, 2], LineJoin = LineJoin.Round };
            g.DrawLines(glow, walk);
            g.DrawLines(line, walk);
            using var end = new Pen(Color.FromArgb(245, 245, 240), 2 * unit);
            var (x, y, r) = (walk[^1].X, walk[^1].Y, 5 * unit);
            g.DrawLine(end, x - r, y - r, x + r, y + r);
            g.DrawLine(end, x - r, y + r, x + r, y - r);
        }

        if (scene.Teleports.Count > 1)
        {
            var hops = scene.Teleports.Select(at).ToArray();
            using var glow = new Pen(Color.FromArgb(70, 170, 120, 255), 7 * unit) { LineJoin = LineJoin.Round };
            using var line = new Pen(Color.FromArgb(185, 140, 255), 2 * unit);
            using var landing = new SolidBrush(Color.FromArgb(215, 185, 255));
            g.DrawLines(glow, hops);
            g.DrawLines(line, hops);
            for (var i = 1; i < hops.Length; i++)
                g.FillPolygon(landing, Diamond(hops[i], (i == hops.Length - 1 ? 6 : 4) * unit));
        }
    }

    private static PointF[] Diamond(PointF at, float r) => [new(at.X, at.Y - r), new(at.X + r, at.Y), new(at.X, at.Y + r), new(at.X - r, at.Y)];

    private static void Dot(Graphics g, PointF at, float r, Color fill)
    {
        using var brush = new SolidBrush(fill);
        using var rim = new Pen(Color.FromArgb(200, 0, 0, 0), Math.Max(1, r / 4));
        g.FillEllipse(brush, at.X - r, at.Y - r, 2 * r, 2 * r);
        g.DrawEllipse(rim, at.X - r, at.Y - r, 2 * r, 2 * r);
    }

    private static Color ColourOf(MinimapKind kind) => kind switch
    {
        MinimapKind.Exit => Color.FromArgb(255, 110, 90),
        MinimapKind.Waypoint => Color.FromArgb(120, 200, 255),
        MinimapKind.Chest => Color.FromArgb(225, 175, 80),
        MinimapKind.Shrine => Color.FromArgb(90, 230, 190),
        MinimapKind.Portal => Color.FromArgb(80, 140, 255),
        MinimapKind.Npc => Color.FromArgb(235, 235, 225),
        MinimapKind.Friend => Color.FromArgb(110, 215, 110),
        MinimapKind.Champion => Color.FromArgb(130, 130, 255),
        MinimapKind.Unique => Color.FromArgb(255, 200, 60),
        _ => Color.FromArgb(235, 60, 50),
    };

    private static void DrawMark(Graphics g, MinimapKind kind, PointF at, float unit)
    {
        var colour = ColourOf(kind);
        using var brush = new SolidBrush(colour);
        using var pen = new Pen(colour, 2 * unit);
        switch (kind)
        {
            case MinimapKind.Exit:
                g.DrawEllipse(pen, at.X - 6 * unit, at.Y - 6 * unit, 12 * unit, 12 * unit);
                break;
            case MinimapKind.Portal:
                g.DrawEllipse(pen, at.X - 4 * unit, at.Y - 7 * unit, 8 * unit, 14 * unit);
                break;
            case MinimapKind.Waypoint:
                g.FillPolygon(brush, Diamond(at, 7 * unit));
                break;
            case MinimapKind.Shrine:
                // A cross on a foot, as a shrine stands.
                g.DrawLine(pen, at.X, at.Y - 7 * unit, at.X, at.Y + 6 * unit);
                g.DrawLine(pen, at.X - 4 * unit, at.Y - 3 * unit, at.X + 4 * unit, at.Y - 3 * unit);
                g.DrawLine(pen, at.X - 4 * unit, at.Y + 6 * unit, at.X + 4 * unit, at.Y + 6 * unit);
                break;
            case MinimapKind.Chest:
                g.FillRectangle(brush, at.X - 3 * unit, at.Y - 2 * unit, 6 * unit, 4.5f * unit);
                break;
            case MinimapKind.Unique:
                Dot(g, at, 5.5f * unit, colour);
                break;
            case MinimapKind.Champion:
                Dot(g, at, 4.5f * unit, colour);
                break;
            default:
                Dot(g, at, 3.2f * unit, colour);
                break;
        }
    }

    private static void DrawCharacter(Graphics g, PointF at, float unit)
    {
        using var ring = new Pen(Color.FromArgb(90, 190, 255), 2 * unit);
        g.DrawEllipse(ring, at.X - 8 * unit, at.Y - 8 * unit, 16 * unit, 16 * unit);
        Dot(g, at, 4 * unit, Color.FromArgb(235, 248, 255));
    }

    private void DrawNames(Graphics g, Size size, MinimapScene scene, Func<Point, PointF> at, float unit, RectangleF title)
    {
        using var font = Small(unit);
        using var shade = new SolidBrush(Color.FromArgb(150, 11, 11, 16));
        var legend = new RectangleF(0, size.Height - 24 * unit, size.Width, 24 * unit);
        foreach (var name in MinimapNames.Of(scene.Marks, at, text => g.MeasureString(text, font), size, unit, [title, legend]))
        {
            var colour = ColourOf(name.Kind);
            if (name.IsAway)
            {
                using var lead = new Pen(Color.FromArgb(130, colour), unit);
                g.DrawLine(lead, name.Of, new PointF(Math.Clamp(name.Of.X, name.Box.Left, name.Box.Right), Math.Clamp(name.Of.Y, name.Box.Top, name.Box.Bottom)));
            }

            using var text = new SolidBrush(colour);
            g.FillRectangle(shade, name.Box);
            g.DrawString(name.Text, font, text, name.Box.Location);
        }
    }

    // The level's name at the top (where, is told), and at the bottom what each mark in sight means.
    private RectangleF DrawLegend(Graphics g, Size size, MinimapScene scene, float unit)
    {
        using var title = _title is null ? new Font("Georgia", 13 * unit, FontStyle.Bold, GraphicsUnit.Pixel) : new Font(_title, 13 * unit, GraphicsUnit.Pixel);
        using var font = Small(unit);
        using var gold = new SolidBrush(Color.FromArgb(224, 184, 90));
        using var text = new SolidBrush(Color.FromArgb(205, 200, 190));
        var name = scene.Level is null ? $"{scene.Name}: its map is being made" : scene.Name;
        var at = new PointF(8 * unit, 6 * unit);
        g.DrawString(name, title, gold, at);
        var x = 14 * unit;
        var y = size.Height - 14 * unit;
        foreach (var kind in scene.Marks.Select(m => m.Kind).Distinct())
        {
            var word = Word(kind);
            // (What does not fit is left out: the marks nearest a fight are drawn largest anyway.)
            if (x + 7 * unit + g.MeasureString(word, font).Width > size.Width)
                break;
            DrawMark(g, kind, new PointF(x, y), unit * 0.8f);
            g.DrawString(word, font, text, x + 7 * unit, y - 7 * unit);
            x += g.MeasureString(word, font).Width + 20 * unit;
        }

        return new RectangleF(at, g.MeasureString(name, title));
    }

    private Font Small(float unit) => _text is null ? new Font("Segoe UI", 9.5f * unit, GraphicsUnit.Pixel) : new Font(_text, 10 * unit, GraphicsUnit.Pixel);

    private static void Drop(Task<MinimapGround> ground) =>
        ground.ContinueWith(made => made.Result.Dispose(), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

    private static string Word(MinimapKind kind) => kind switch
    {
        MinimapKind.Npc => "Townsman",
        MinimapKind.Friend => "Ally",
        _ => kind.ToString(),
    };

    /// <summary>Lets the levels' pictures go.</summary>
    public void Dispose()
    {
        foreach (var ground in _grounds.Values)
            Drop(ground);
        _grounds.Clear();
    }
}
