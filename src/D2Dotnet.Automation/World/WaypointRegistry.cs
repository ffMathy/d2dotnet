using D2Dotnet.Automation.Persistence;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.World;

// Stage 32 of the architecture's migration (.claude/rules/roles-and-registration.md): the SampleBot's waypoint knowledge (Bot.Waypoints.cs:
// KnownWaypoints, HasWaypoint, HasBeenInAct, WaypointsOf, RememberWaypoint and the forgetting of one that
// did not take them; Bot.cs:551-618 before the split), moved verbatim with its comments over the IWaypointStore
// (waypoints-<character>[-<difficulty>].txt). The record is kept per difficulty, loaded again when the difficulty read
// changes, as it was.

/// <summary>
/// The waypoints the character has: what memory says (it can miss them: Reign of the Warlock does not list the
/// activated ones), and what the bot saw their activate or use, kept per difficulty.
/// </summary>
/// <remarks>
/// Default <see cref="WaypointRegistry"/>, over the <see cref="D2Dotnet.Automation.Persistence.IWaypointStore"/>.
/// Register one of your own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/WorldRoles.cs" region="IWaypointRegistry"/></example>
public interface IWaypointRegistry
{
    /// <summary>The waypoints on record for <paramref name="player"/> on the difficulty played (the bot's own record).</summary>
    IReadOnlySet<AreaId> Known(MainPlayer player);

    /// <summary>True when the character has the waypoint: in memory's list, or activated or used by the bot before.</summary>
    bool Has(MainPlayer player, AreaId area);

    /// <summary>
    /// True once the character has been in <paramref name="act"/>: the character stands in it or a later one (<paramref name="current"/>), or
    /// the bot has a waypoint of it on record (towns are recorded on every visit).
    /// </summary>
    bool HasBeenInAct(ActId act, ActId current);

    /// <summary>The waypoint areas of the act, its town's left out.</summary>
    IReadOnlyList<AreaId> WaypointsOf(ActId act);

    /// <summary>Records the waypoint (kept in the store at once).</summary>
    void Remember(AreaId area);

    /// <summary>Takes the waypoint off the record (it did not take them: not activated after all); true when it was on it.</summary>
    bool Forget(AreaId area);
}

/// <summary><see cref="IWaypointRegistry"/> over an <see cref="IWaypointStore"/>, per character and difficulty.</summary>
public sealed class WaypointRegistry : IWaypointRegistry
{
    private readonly GameReader _reader;
    private readonly GameDatabase _data;
    private readonly IWaypointStore _store;
    private readonly Func<MainPlayer> _player;

    // ---- The waypoints the character has: what memory says (it can miss them), and what the bot saw ----

    private HashSet<AreaId>? _knownWaypoints;
    private Difficulty? _knownWaypointsOf;

    /// <summary>A registry of the waypoints read from and kept in <paramref name="store"/>.</summary>
    /// <param name="reader">The difficulty played (the record is per difficulty).</param>
    /// <param name="data">The levels' acts and waypoint columns.</param>
    /// <param name="store">Where the record is kept between runs.</param>
    /// <param name="player">Their read (their name, for the store).</param>
    public WaypointRegistry(GameReader reader, GameDatabase data, IWaypointStore store, Func<MainPlayer> player)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(player);
        (_reader, _data, _store, _player) = (reader, data, store, player);
    }

    // The difficulty the waypoints file is kept for (waypoints-<character>[-<difficulty>].txt, BotStores.Waypoints).
    private Difficulty WaypointsDifficulty() => _reader.ReadMapContext()?.Difficulty ?? Difficulty.Normal;

    private HashSet<AreaId> KnownWaypoints(MainPlayer player)
    {
        // (Per difficulty: Nightmare's waypoints are not Normal's.)
        var difficulty = _reader.ReadMapContext()?.Difficulty;
        if (_knownWaypoints is not null && _knownWaypointsOf == difficulty)
            return _knownWaypoints;
        _knownWaypointsOf = difficulty;
        _knownWaypoints = [.. _store.Load(player.Name, WaypointsDifficulty())];
        return _knownWaypoints;
    }

    /// <inheritdoc/>
    public IReadOnlySet<AreaId> Known(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return KnownWaypoints(player);
    }

    /// <inheritdoc/>
    public bool Has(MainPlayer player, AreaId area)
    {
        ArgumentNullException.ThrowIfNull(player);
        return area.IsTown() || player.AvailableWaypoints.Contains(area) || KnownWaypoints(player).Contains(area);
    }

    /// <inheritdoc/>
    /// <remarks>The way on to an act is not taken again to come back to it.</remarks>
    public bool HasBeenInAct(ActId act, ActId current) =>
        current >= act || KnownWaypoints(_player()).Any(w => _data.Levels.Find(w)?.Act is { } a && a >= act);

    /// <inheritdoc/>
    public IReadOnlyList<AreaId> WaypointsOf(ActId act) =>
        _data.Levels.Where(l => l.Act == act && l.Waypoint < 255 && !l.Id.IsTown()).Select(l => l.Id).ToList();

    /// <inheritdoc/>
    public void Remember(AreaId area)
    {
        var player = _player();
        if (!KnownWaypoints(player).Add(area))
            return;
        _store.Save(player.Name, WaypointsDifficulty(), KnownWaypoints(player));
    }

    /// <inheritdoc/>
    public bool Forget(AreaId area)
    {
        if (_knownWaypoints?.Remove(area) != true)
            return false;
        _store.Save(_player().Name, WaypointsDifficulty(), _knownWaypoints);
        return true;
    }
}
