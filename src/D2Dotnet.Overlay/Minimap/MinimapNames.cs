using System.Drawing;

namespace D2Dotnet.Overlay.Minimap;

/// <summary>A name written on the minimap.</summary>
/// <param name="Text">The name.</param>
/// <param name="Kind">What it is the name of, for its colour.</param>
/// <param name="Box">Where it is written.</param>
/// <param name="Of">The middle of what it names.</param>
/// <param name="IsAway">True when it had to go somewhere else than beside what it names: a line leads there.</param>
internal readonly record struct MinimapName(string Text, MinimapKind Kind, RectangleF Box, PointF Of, bool IsAway);

/// <summary>
/// Where the names go on the minimap: things of the same name standing together share one, and every name in sight is written at least once, moved up or down where another
/// is in its place.
/// </summary>
internal static class MinimapNames
{
    // What stands within this of another of its name, in the marks' units, is of the same group.
    private const float Together = 45;

    // How far from what it names a name starts.
    private const float Beside = 8;

    /// <summary>The names of <paramref name="marks"/> on a map of <paramref name="size"/>, none over <paramref name="taken"/> or another.</summary>
    /// <param name="marks">What is marked, the ones on top last.</param>
    /// <param name="at">Where a world position is on the map.</param>
    /// <param name="measure">How large a name is.</param>
    /// <param name="size">The map's size.</param>
    /// <param name="unit">The marks' size.</param>
    /// <param name="taken">Where nothing is written.</param>
    public static IReadOnlyList<MinimapName> Of(IReadOnlyList<MinimapMark> marks, Func<Point, PointF> at, Func<string, SizeF> measure, Size size, float unit, IReadOnlyList<RectangleF> taken)
    {
        var middle = new PointF(size.Width / 2f, size.Height / 2f);
        var whole = new RectangleF(0, 0, size.Width, size.Height);
        var groups = marks.Where(m => m.Name is not null).Select(m => (m.Name, m.Kind, At: at(m.At))).Where(m => whole.Contains(m.At))
            .GroupBy(m => m.Name!, StringComparer.Ordinal)
            .SelectMany(same => Groups([.. same.Select(m => (m.Kind, m.At))], Together * unit).Select(g => (Name: same.Key, g.Kind, g.Bounds))
                .OrderByDescending(g => g.Kind).ThenBy(g => Far(g.Bounds, middle)).Select((g, i) => (g.Name, g.Kind, g.Bounds, IsFirst: i == 0)))
            // (Each name once before any is written again; the ones on top and the nearest first.)
            .OrderByDescending(g => g.IsFirst).ThenByDescending(g => g.Kind).ThenBy(g => Far(g.Bounds, middle));
        var written = new List<MinimapName>();
        foreach (var (name, kind, bounds, isFirst) in groups)
        {
            var room = measure(name);
            var of = Middle(bounds);
            var places = Places(bounds, room, size, unit);
            foreach (var (box, isAway) in isFirst ? places : places.Where(p => !p.IsAway))
            {
                if (!whole.Contains(box) || taken.Any(t => t.IntersectsWith(box)) || written.Exists(w => w.Box.IntersectsWith(box)))
                    continue;
                written.Add(new MinimapName(name, kind, box, of, isAway));
                break;
            }
        }

        return written;
    }

    // To the right of them, to the left, over them, under them; then the nearest free row at either side.
    private static IEnumerable<(RectangleF Box, bool IsAway)> Places(RectangleF of, SizeF room, Size size, float unit)
    {
        var (x, y) = (Middle(of).X - room.Width / 2, Middle(of).Y - room.Height / 2);
        var (right, left) = (of.Right + Beside * unit, of.Left - Beside * unit - room.Width);
        yield return (new RectangleF(new PointF(right, y), room), false);
        yield return (new RectangleF(new PointF(left, y), room), false);
        var across = Math.Clamp(x, 0, Math.Max(0, size.Width - room.Width));
        yield return (new RectangleF(new PointF(across, of.Top - Beside * unit - room.Height), room), false);
        yield return (new RectangleF(new PointF(across, of.Bottom + Beside * unit), room), false);
        var (atRight, atLeft) = (Math.Clamp(right, 0, Math.Max(0, size.Width - room.Width)), Math.Clamp(left, 0, Math.Max(0, size.Width - room.Width)));
        for (var off = room.Height; off < size.Height; off += room.Height)
        {
            foreach (var row in (float[])[y - off, y + off])
            {
                yield return (new RectangleF(new PointF(atRight, row), room), true);
                yield return (new RectangleF(new PointF(atLeft, row), room), true);
            }
        }
    }

    // Those that stand together, each within reach of the next.
    private static IEnumerable<(MinimapKind Kind, RectangleF Bounds)> Groups(List<(MinimapKind Kind, PointF At)> left, float reach)
    {
        while (left.Count > 0)
        {
            var group = new List<(MinimapKind Kind, PointF At)> { left[^1] };
            left.RemoveAt(left.Count - 1);
            for (var i = 0; i < group.Count; i++)
            {
                var from = group[i].At;
                group.AddRange(left.Where(IsNear));
                left.RemoveAll(IsNear);
                bool IsNear((MinimapKind Kind, PointF At) other) => Math.Abs(other.At.X - from.X) <= reach && Math.Abs(other.At.Y - from.Y) <= reach;
            }

            var (l, t) = (group.Min(m => m.At.X), group.Min(m => m.At.Y));
            yield return (group.Max(m => m.Kind), RectangleF.FromLTRB(l, t, group.Max(m => m.At.X), group.Max(m => m.At.Y)));
        }
    }

    private static PointF Middle(RectangleF box) => new(box.X + box.Width / 2, box.Y + box.Height / 2);

    private static float Far(RectangleF box, PointF from) => Math.Abs(Middle(box).X - from.X) + Math.Abs(Middle(box).Y - from.Y);
}
