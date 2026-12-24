using D2Dotnet.Game;

namespace D2Dotnet.Automation.World;

/// <summary>
/// Where each enemy was last seen alive in this game, however long ago: what one that must die and is out of sight is looked for by, before
/// the whole level is. Forgotten with the game (its unit ids are other monsters in the next).
/// </summary>
// (Three of the High Council lived when the rest were dead, last seen beside the temple, and the character went through Travincal's 58 rooms
// from where they stood, twice, a chest and a pack at a time: run4026 21:04:22-21:09:30, 24 December 2026.)
public sealed class MonsterSightings
{
    // (The survival watch reads the monsters on its own thread too.)
    private readonly Lock _gate = new();
    private readonly Dictionary<UnitId, Monster> _seen = [];

    /// <summary>Notes where every living enemy of <paramref name="monsters"/> stands.</summary>
    public void Read(IEnumerable<Monster> monsters)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        lock (_gate)
        {
            foreach (var monster in monsters)
                if (monster.IsEnemy)
                    _seen[monster.Id] = monster;
        }
    }

    /// <summary>Those seen alive that <paramref name="which"/> picks, as they were when last seen.</summary>
    public IReadOnlyList<Monster> Of(Func<Monster, bool> which)
    {
        ArgumentNullException.ThrowIfNull(which);
        lock (_gate)
            return _seen.Values.Where(which).ToList();
    }

    /// <summary>The monster is dead, or no longer where it was seen.</summary>
    public void Forget(UnitId id)
    {
        lock (_gate)
            _seen.Remove(id);
    }

    /// <summary>A new game: its unit ids are other monsters.</summary>
    public void ForgetGame()
    {
        lock (_gate)
            _seen.Clear();
    }
}
