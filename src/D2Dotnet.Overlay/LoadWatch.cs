namespace D2Dotnet.Overlay;

/// <summary>
/// Whether the game is loading an area. Its loading flag alone does not say so: the game sets it for a moment at each
/// teleport too, and an overlay that believed it would flicker at each (14 December 2026, in the Durance of Hate). A load is the flag up without a break for <see cref="Least"/> while the character stays where the character is: the loads of that
/// day's runs took 2 to 13 seconds, and a teleport moves them at once. The flag with
/// another level read, far from where the character was, or with none, is a load from its first moment: no teleport does that.
/// </summary>
internal sealed class LoadWatch
{
    /// <summary>The least the flag is up before it is a load.</summary>
    public static TimeSpan Least { get; } = TimeSpan.FromMilliseconds(500);

    // Farther than any teleport or step over the border of two levels.
    private const int Far = 60;

    private DateTime? _since;
    private (AreaId Area, Point At)? _stood;
    private Point? _at;

    /// <summary>Whether a load is under way at <paramref name="now"/>, with the game's flag, the level read and where the character is (null when not read) as they are then.</summary>
    public bool IsLoading(bool flag, AreaId? area, Point? at, DateTime now)
    {
        var elsewhere = area is AreaId.None || area is { } read && at is { } spot && _stood is { } before && read != before.Area && spot.DistanceTo(before.At) > Far;
        if (!flag && area is { } level && level != AreaId.None && at is { } here)
            _stood = (level, here);
        var moved = at is not null && _at is not null && at != _at;
        _at = at ?? _at;
        if (!flag)
            _since = null;
        else if (_since is null || moved)
            _since = now;
        return _since is { } since && (elsewhere || now - since >= Least);
    }
}
