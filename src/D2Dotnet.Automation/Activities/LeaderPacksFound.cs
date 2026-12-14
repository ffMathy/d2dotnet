using D2Dotnet.Game;

namespace D2Dotnet.Automation.Activities;

/// <summary>
/// The packs with a leader found in an area so far: each unique with its minions is one, and champions standing together are
/// one. Once as many are dead as the game puts there at the most (levels.txt, <c>MonUMax</c>), the rest of the area holds
/// only ordinary monsters. Super uniques come on top of these and are not counted.
/// </summary>
internal sealed class LeaderPacksFound
{
    // The champions of one pack stand this near to one another as they are first seen.
    private const int Together = 25;

    private readonly List<(MonsterId Kind, MonsterType Type, Point At)> _packs = [];
    private readonly Dictionary<UnitId, bool> _theirs = []; // whether each of them was dead as it was last read

    /// <summary>How many were found.</summary>
    public int Count => _packs.Count;

    /// <summary>True when none of them, a unique's minions among them (they give as much as it does), was alive as it was last read.</summary>
    public bool AllDead => _theirs.Values.All(dead => dead);

    /// <summary>Notes the leaders and their minions among <paramref name="monsters"/>.</summary>
    public void See(IEnumerable<Monster> monsters)
    {
        foreach (var monster in monsters.Where(m => m.Type is MonsterType.Unique or MonsterType.Champion or MonsterType.Minion))
        {
            if (monster.Type != MonsterType.Minion && !_theirs.ContainsKey(monster.Id)
                && !(monster.Type == MonsterType.Champion && _packs.Any(p => p.Type == MonsterType.Champion && p.Kind == monster.Class && p.At.DistanceTo(monster.Position) <= Together)))
                _packs.Add((monster.Class, monster.Type, monster.Position));
            _theirs[monster.Id] = monster.LifePercent is not > 0 || monster.Mode is 0 or 12;
        }
    }
}
