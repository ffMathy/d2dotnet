using System.Drawing;
using Point = D2Dotnet.Point;

namespace D2Dotnet.Overlay.Minimap;

/// <summary>What of the ground the minimap shows.</summary>
/// <param name="Middle">What is in its middle, in world subtiles.</param>
/// <param name="Shown">How much, in subtiles one way and the other from top to bottom.</param>
internal readonly record struct MinimapFrame(PointF Middle, float Shown);

/// <summary>
/// What of the ground the minimap shows: while the character follows a way, that way from where they stand to its end, in the middle and as large as it goes with both ends in sight;
/// else what is round them. Never nearer than <see cref="Nearest"/> nor farther than <see cref="Farthest"/>. It glides from one to the other, and starts anew in every level.
/// </summary>
internal sealed class MinimapZoom
{
    /// <summary>The least the map shows, in subtiles one way and the other from top to bottom: what is near them, large. With no way ahead it is this too.</summary>
    public const float Nearest = 100;

    /// <summary>The most it shows: a way across the widest levels; beyond it their walls could not be told apart.</summary>
    public const float Farthest = 1600;

    // How much of the map the way may take: the level's name is at the top, what the marks mean at the bottom.
    internal const float High = 0.8f, Wide = 0.92f;

    // How fast it glides: out quickly, for the way to be seen as it is set; in slowly.
    private static readonly TimeSpan Out = TimeSpan.FromMilliseconds(250), In = TimeSpan.FromSeconds(1);

    private AreaId? _area;
    private DateTime _at;
    private MinimapFrame _frame;

    /// <summary>What it shows now, of a map <paramref name="aspect"/> times as wide as high, the character at <paramref name="me"/> in <paramref name="area"/> and <paramref name="ways"/> the steps ahead.</summary>
    public MinimapFrame Next(AreaId area, Point me, IEnumerable<Point> ways, float aspect, DateTime now)
    {
        var wanted = Of(me, ways, aspect);
        if (_area != area)
        {
            _frame = wanted;
        }
        else
        {
            var since = Math.Max(0, (now - _at).TotalSeconds);
            float Glided(TimeSpan over) => (float)(1 - Math.Exp(-since / over.TotalSeconds));
            var (shown, middle) = (_frame.Shown, _frame.Middle);
            shown = Math.Abs(Math.Log(wanted.Shown / shown)) < 0.01 ? wanted.Shown : shown * (float)Math.Pow(wanted.Shown / shown, Glided(wanted.Shown > shown ? Out : In));
            var (dx, dy) = (wanted.Middle.X - middle.X, wanted.Middle.Y - middle.Y);
            middle = Math.Abs(dx) + Math.Abs(dy) < 0.5 ? wanted.Middle : new PointF(middle.X + dx * Glided(Out), middle.Y + dy * Glided(Out));
            _frame = new MinimapFrame(WithInSight(me, middle, shown, aspect), shown);
        }

        (_area, _at) = (area, now);
        return _frame;
    }

    /// <summary>What shows all of <paramref name="ways"/> and <paramref name="me"/>, as large as it goes within the two ends.</summary>
    public static MinimapFrame Of(Point me, IEnumerable<Point> ways, float aspect)
    {
        // (The ground is seen from its corner, two wide to one high: x - y goes to the right, x + y down.)
        var (right, down) = (me.X - me.Y, me.X + me.Y);
        var (left, most, top, bottom) = (right, right, down, down);
        foreach (var step in ways)
        {
            (right, down) = (step.X - step.Y, step.X + step.Y);
            (left, most, top, bottom) = (Math.Min(left, right), Math.Max(most, right), Math.Min(top, down), Math.Max(bottom, down));
        }

        var shown = Math.Clamp(Math.Max((bottom - top) / High, 2 * (most - left) / (aspect * Wide)), Nearest, Farthest);
        return new MinimapFrame(WithInSight(me, World((left + most) / 2f, (top + bottom) / 2f), shown, aspect), shown);
    }

    // The middle moved as little as keeps the character in sight: on a way longer than the most it shows, and while it glides after them.
    private static PointF WithInSight(Point me, PointF middle, float shown, float aspect)
    {
        var (high, wide) = (shown * High / 2, shown * aspect * Wide / 4);
        var (right, down) = (me.X - me.Y, me.X + me.Y);
        var (atRight, atDown) = (middle.X - middle.Y, middle.X + middle.Y);
        var (x, y) = (Math.Clamp(atRight, right - wide, right + wide), Math.Clamp(atDown, down - high, down + high));
        return x == atRight && y == atDown ? middle : World(x, y);
    }

    private static PointF World(float right, float down) => new((down + right) / 2, (down - right) / 2);
}
