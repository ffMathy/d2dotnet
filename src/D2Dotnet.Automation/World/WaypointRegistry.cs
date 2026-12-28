using D2Dotnet.Automation.Learned;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.World;

// Stage 32 of the architecture's migration (.claude/rules/roles-and-registration.md): the SampleBot's waypoint knowledge (Bot.Waypoints.cs:
// KnownWaypoints, HasWaypoint, HasBeenInAct, WaypointsOf, RememberWaypoint and the forgetting of one that
// did not take them; Bot.cs:551-618 before the split). They are read from the save the game holds in its memory.

/// <summary>
/// The waypoints the character has: what the game says of the ones they have, in the save it holds ready too, and what the bot saw
/// them activate or use while it runs, for each difficulty.
/// </summary>
/// <remarks>
/// Default <see cref="WaypointRegistry"/>, over <see cref="GameReader.ReadSave"/>.
/// Register one of your own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/WorldRoles.cs" region="IWaypointRegistry"/></example>
public interface IWaypointRegistry
{
    /// <summary>The waypoints on record for <paramref name="player"/> on the difficulty played.</summary>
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

    /// <summary>Records the waypoint.</summary>
    void Remember(AreaId area);

    /// <summary>Takes the waypoint off the record (it did not take them: not activated after all); true when it was on it.</summary>
    bool Forget(AreaId area);
}

/// <summary><see cref="IWaypointRegistry"/> over the save the game holds in its memory, for each character and difficulty.</summary>
public sealed class WaypointRegistry : IWaypointRegistry
{
    private readonly GameReader _reader;
    private readonly GameDatabase _data;
    private readonly Func<MainPlayer> _player;

    // What the bot saw them take since it started, and those that did not take them, whatever the game says.
    private readonly PerCharacter<HashSet<AreaId>> _seen, _refused;

    /// <summary>A registry of the waypoints read through <paramref name="reader"/>.</summary>
    /// <param name="reader">The save, and the difficulty played.</param>
    /// <param name="data">The levels' acts and waypoint columns.</param>
    /// <param name="player">Who plays.</param>
    public WaypointRegistry(GameReader reader, GameDatabase data, Func<MainPlayer> player)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(player);
        (_reader, _data, _player) = (reader, data, player);
        (_seen, _refused) = (new(() => null), new(() => null));
    }

    private Difficulty Played() => _reader.ReadMapContext()?.Difficulty ?? Difficulty.Normal;

    private HashSet<AreaId> KnownWaypoints(MainPlayer player)
    {
        // (Per difficulty: Nightmare's waypoints are not Normal's.)
        var difficulty = Played();
        HashSet<AreaId> known = [.. _reader.ReadSaveOf(player.Name)?.In(difficulty).Waypoints ?? [], .. _seen.Of(player.Name, difficulty)];
        known.ExceptWith(_refused.Of(player.Name, difficulty));
        return known;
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
        _refused.Of(player.Name, Played()).Remove(area);
        _seen.Of(player.Name, Played()).Add(area);
    }

    /// <inheritdoc/>
    public bool Forget(AreaId area)
    {
        var player = _player();
        if (!KnownWaypoints(player).Contains(area))
            return false;
        _refused.Of(player.Name, Played()).Add(area);
        return true;
    }
}
