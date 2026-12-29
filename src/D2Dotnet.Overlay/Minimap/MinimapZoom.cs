namespace D2Dotnet.Overlay.Minimap;

/// <summary>
/// How much of the ground the minimap shows: as much as the whole way ahead takes, the character in the middle, so it draws near as they come nearer; never nearer than
/// <see cref="Nearest"/> nor farther than <see cref="Farthest"/>. It glides from one to the other, and starts anew in every level.
/// </summary>
internal sealed class MinimapZoom
{
    /// <summary>The least the map shows, in subtiles one way and the other from top to bottom: what is near them, large. With no way ahead it is this too.</summary>
    public const float Nearest = 160;

    /// <summary>The most it shows: a way across the widest levels; beyond it their walls could not be told apart.</summary>
    public const float Farthest = 1600;

    // How much of the map from its middle to its edge the way may take: the level's name is at the top, what the marks mean at the bottom.
    private const float High = 0.78f, Wide = 0.9f;

    // How fast it glides: out quickly, for the way to be seen as it is set; in slowly.
    private static readonly TimeSpan Out = TimeSpan.FromMilliseconds(250), In = TimeSpan.FromSeconds(1);

    private AreaId? _area;
    private DateTime _at;
    private float _shown = Nearest;

    /// <summary>What it shows now, of a map <paramref name="aspect"/> times as wide as high, the character at <paramref name="me"/> in <paramref name="area"/> and <paramref name="ways"/> the steps ahead.</summary>
    public float Next(AreaId area, Point me, IEnumerable<Point> ways, float aspect, DateTime now)
    {
        var wanted = Of(me, ways, aspect);
        var left = Math.Abs(Math.Log(wanted / _shown));
        if (_area != area || left < 0.01)
            _shown = wanted;
        else
            _shown *= (float)Math.Exp(Math.Log(wanted / _shown) * (1 - Math.Exp(-Math.Max(0, (now - _at).TotalSeconds) / (wanted > _shown ? Out : In).TotalSeconds)));
        (_area, _at) = (area, now);
        return _shown;
    }

    /// <summary>What shows all of <paramref name="ways"/> from <paramref name="me"/>, within the two ends.</summary>
    public static float Of(Point me, IEnumerable<Point> ways, float aspect)
    {
        var most = Nearest;
        foreach (var step in ways)
        {
            var (x, y) = (step.X - me.X, step.Y - me.Y);
            // (The ground is seen two wide to one high.)
            most = Math.Max(most, Math.Max(2 * Math.Abs(x + y) / High, 4 * Math.Abs(x - y) / (aspect * Wide)));
        }

        return Math.Min(most, Farthest);
    }
}
