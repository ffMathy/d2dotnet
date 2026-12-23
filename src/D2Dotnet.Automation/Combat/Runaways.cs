using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// The monsters that ran from them out of reach: left alone, by the fights and by the walks (<see cref="TargetBlacklist.GivenUp"/>),
/// until they are back within it, whoever of the two came nearer.
/// </summary>
/// <remarks>
/// Which run is not kept in a list: it is seen by how they move. (A Zakarum zealot hit runs off faster than the character walks: 12.5 s
/// after one Faithful in the Kurast Bazaar, five shots and all its life left, 2026-12-14, 16:45.)
/// </remarks>
public sealed class Runaways
{
    // Back this much within the reach it ran out of: not at its very edge, where it would be taken up and left by turns.
    private const int Within = 3;

    // Their place is read this often at the most: the question is asked of each monster about, many times a second.
    private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(100);

    private readonly GameReader _reader;
    private readonly TimeProvider _time;
    private readonly Dictionary<UnitId, int> _away = [];
    private DateTimeOffset _looked;

    /// <summary>Nobody has run yet.</summary>
    /// <param name="reader">Where the character and they are.</param>
    /// <param name="time">The time.</param>
    public Runaways(GameReader reader, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(time);
        (_reader, _time) = (reader, time);
    }

    /// <summary>A new game: its unit ids are other monsters.</summary>
    public void ForgetGame() => _away.Clear();

    /// <summary>The monster ran out of their reach.</summary>
    /// <param name="id">The monster.</param>
    /// <param name="reach">How far the character reaches, in subtiles.</param>
    public void RanOff(UnitId id, int reach) => _away[id] = reach;

    /// <summary>The monster is gone after once more, though it is not back: a level is cleared of those that ran too.</summary>
    /// <param name="id">The monster.</param>
    public void GoneAfter(UnitId id) => _away.Remove(id);

    /// <summary>True while the monster is away: not back within their reach.</summary>
    /// <param name="id">The monster.</param>
    public bool Away(UnitId id)
    {
        if (!_away.ContainsKey(id))
            return false;
        var now = _time.GetUtcNow();
        if (now - _looked >= Look && _reader.ReadMainPlayer() is { } player)
        {
            _looked = now;
            foreach (var monster in _reader.ReadMonsters().Where(m => _away.TryGetValue(m.Id, out var reach) && m.Position.DistanceTo(player.Position) <= reach - Within).ToList())
                _away.Remove(monster.Id);
        }

        return _away.ContainsKey(id);
    }
}
