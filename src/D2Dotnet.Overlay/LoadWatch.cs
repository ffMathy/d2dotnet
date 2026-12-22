namespace D2Dotnet.Overlay;

/// <summary>
/// Whether the game is loading an area. Its loading flag alone does not say so: the game sets it for a moment at each
/// teleport too, and a panel that believed it called the level the character played in "loading" (14 December 2026, in the Durance of
/// Hate). A load is the flag up without a break for <see cref="Least"/> while the character stays where the character is: the loads of that
/// day's runs took 2 to 13 seconds, and a teleport moves them at once.
/// </summary>
internal sealed class LoadWatch
{
    /// <summary>The least the flag is up before it is a load.</summary>
    public static TimeSpan Least { get; } = TimeSpan.FromMilliseconds(500);

    private DateTime? _since;
    private Point? _at;

    /// <summary>Whether a load is under way at <paramref name="now"/>, with the game's flag and where the character is (null when not read) as they are then.</summary>
    public bool IsLoading(bool flag, Point? at, DateTime now)
    {
        var moved = at is not null && _at is not null && at != _at;
        _at = at ?? _at;
        if (!flag)
            _since = null;
        else if (_since is null || moved)
            _since = now;
        return _since is { } since && now - since >= Least;
    }
}
