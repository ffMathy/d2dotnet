using D2Dotnet;
using D2Dotnet.Game;
using D2Dotnet.Automation.World;

/// <summary>
/// Where a unit is clicked. Stage 18 of docs/architecture.md moved the two ways into the library: through the game's
/// memory (<see cref="MemoryUnitTargeter"/>, was <c>Interact</c>) with the hook in, else searched for on the screen
/// (<see cref="ScreenSearchTargeter"/>, was <c>Click</c>'s search). These are the forwarders the bot's callers still use
/// (deleted at stage 69).
/// </summary>
internal sealed class ClickTargets(Bot bot)
{
    private ScreenSearchTargeter? _onScreen;

    // The search on the screen: the bot's targeter without the hook. With the hook in, one of its own, made only for a
    // click asked for on the screen (the corpse's last try); the provider never registers one beside a hook.
    private ScreenSearchTargeter Search => bot.Targeter as ScreenSearchTargeter ?? (_onScreen ??= bot.NewScreenSearch());

    /// <summary>
    /// Clicks the unit once the game says it is under the cursor at its kind's point; learns the point first (one
    /// search) when the known one is not on it. False when the unit could not be found under the cursor at all.
    /// </summary>
    /// <param name="key">The unit's kind ("Object:64", "Warp:14", "Item", "Corpse").</param>
    /// <param name="type">The unit type the game reports when hovered.</param>
    /// <param name="id">The unit.</param>
    /// <param name="position">Where it is (world subtiles).</param>
    /// <param name="dataPoint">The kind's point from the game data, or null when it has none.</param>
    /// <param name="fallback">Where to start the search, in original pixels from the spot.</param>
    /// <param name="onScreen">
    /// Found on the screen even with the hooks (the hovered unit written over took no effect on the Worldstone Keep's
    /// entrance: three clicks, still on Arreat Summit).
    /// </param>
    public bool Click(string key, UnitType type, UnitId id, Point position, (int X, int Y)? dataPoint, (int X, int Y) fallback,
        bool onScreen = false)
    {
        // With the hooks in the game: no point needed at all. The unit is made the game's hovered unit (written into
        // its memory over and over while the click goes) and the game acts on it wherever the cursor is. (The targeter
        // clicks through memory exactly when the hook is in: AddUnitTargeting and Bot.Targeter, stage 19.)
        if (bot.Targeter is MemoryUnitTargeter && !onScreen)
        {
            Interact(type, id, position);
            return true;
        }

        return Search.Search(new UnitRef(type, id, position, key, dataPoint, fallback), onScreen);
    }

    /// <summary>
    /// Clicks the unit through the game's memory (see <see cref="MemoryUnitTargeter"/>). Andariel's door, 32 subtiles
    /// off, opened this way with nothing under the cursor.
    /// </summary>
    public void Interact(UnitType type, UnitId id, Point position, bool right = false, (int X, int Y)? aim = null) =>
        SyncBridge.Run(() => InteractAsync(type, id, position, right, aim));

    /// <summary>The click of <see cref="Interact"/>, awaited (stage 63: for the library's seams, which await it).</summary>
    public Task InteractAsync(UnitType type, UnitId id, Point position, bool right = false, (int X, int Y)? aim = null,
        CancellationToken cancellationToken = default)
    {
        var memory = bot.Targeter as MemoryUnitTargeter ?? throw new InvalidOperationException("No hooks in the game.");
        (bot.Input as RecordedGameInput)?.Targeted(type, id);
        return memory.InteractAsync(new UnitRef(type, id, position), right ? MouseButton.Right : MouseButton.Left, aim, cancellationToken);
    }
}
