using D2Dotnet.Game;

namespace D2Dotnet.Automation.Navigation;

/// <summary>
/// The monsters of a level being cleared that were seen alive and not seen dead, each where it was last seen: what is still to be gone
/// to once every room is looked at. One found dead is forgotten, and so is one that is not there when the character looks at the place.
/// </summary>
// (Osmund in the Den of Evil, run3893 07:23:28-07:24:47, 23 December 2026: "29 seen alive went out of sight", most of them killed
// since, and twelve walks to one dead pack's places one after another used up the tries; Corpsefire and their minions, alive, were not
// gone to. The next pass, 07:28:38, ended with Corpsefire in plain sight at 57 % life, given up on for a minute.)
internal sealed class UnseenMonsters
{
    /// <summary>How near a place has to be for what stands there to be seen: a room passed so near counts as looked at too.</summary>
    public const int InView = 35;

    /// <summary>How often one monster is gone to: one that cannot be fought from there twice is left.</summary>
    public const int MostGoes = 2;

    private readonly Dictionary<UnitId, (MonsterId Class, Point At)> _alive = [];
    private readonly Dictionary<UnitId, int> _goes = [];

    /// <summary>How many are still to be gone to.</summary>
    public int Count => _alive.Keys.Count(StillToGo);

    /// <summary>Those still to be gone to.</summary>
    public IEnumerable<(MonsterId Class, Point At)> Left => _alive.Where(e => StillToGo(e.Key)).Select(e => e.Value);

    /// <summary>Nobody seen: another game's monsters, or the level is done with.</summary>
    public void Forget()
    {
        _alive.Clear();
        _goes.Clear();
    }

    /// <summary>What the game holds now, from <paramref name="here"/>.</summary>
    /// <param name="here">Where the character is.</param>
    /// <param name="alive">The living enemies read.</param>
    /// <param name="read">Every monster read, the dead too.</param>
    public void Look(Point here, IEnumerable<Monster> alive, IEnumerable<Monster> read)
    {
        var living = alive.ToDictionary(m => m.Id);
        foreach (var dead in read.Where(m => !living.ContainsKey(m.Id)))
            _alive.Remove(dead.Id);
        foreach (var gone in _alive.Where(e => !living.ContainsKey(e.Key) && here.DistanceTo(e.Value.At) <= InView).Select(e => e.Key).ToList())
            _alive.Remove(gone);
        foreach (var monster in living.Values)
            _alive[monster.Id] = (monster.Class, monster.Position);
    }

    /// <summary>The nearest still to be gone to, counted as gone to; null when none is left.</summary>
    /// <param name="here">Where the character is.</param>
    public (UnitId Id, MonsterId Class, Point At)? Next(Point here)
    {
        var left = _alive.Where(e => StillToGo(e.Key)).ToList();
        if (left.Count == 0)
            return null;
        var (id, (kind, at)) = left.MinBy(e => here.DistanceTo(e.Value.At));
        _goes[id] = _goes.GetValueOrDefault(id) + 1;
        return (id, kind, at);
    }

    private bool StillToGo(UnitId id) => _goes.GetValueOrDefault(id) < MostGoes;
}
