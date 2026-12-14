namespace D2Dotnet.Overlay;

/// <summary>
/// When the overlay shows a pointer of its own, and where: where the user's is, while it is over the game and Windows shows
/// none there (the game hides it), so there are never two.
/// </summary>
internal sealed class PointerShow
{
    /// <summary>
    /// How long Windows' own is gone before ours comes: the game sets a new one twice a second (its gauntlet turns), and
    /// one that is gone between two is no hidden one.
    /// </summary>
    public static TimeSpan Least { get; } = TimeSpan.FromMilliseconds(40);

    private DateTime? _since;

    /// <summary>Where ours is at <paramref name="now"/>, on the screen; null for none.</summary>
    public System.Drawing.Point? Where(PointerLook look, DateTime now)
    {
        if (look.At is null || look.IsShown)
        {
            _since = null;
            return null;
        }

        _since ??= now;
        return now - _since >= Least ? look.At : null;
    }
}
