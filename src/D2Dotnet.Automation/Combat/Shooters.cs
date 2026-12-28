using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Which monsters shoot from afar (their missile or ranged attack in monstats, <see cref="MonsterStrength"/>): those do not
/// come to the character, round a wall or across open ground, but hit from where they stand.
/// </summary>
public sealed class Shooters
{
    private readonly MonsterStrength _strength;
    private readonly GameDatabase _data;
    private readonly IActMap _acts;

    /// <summary>By the game's tables.</summary>
    /// <param name="strength">How far each monster's blows reach.</param>
    /// <param name="data">The levels' monster levels.</param>
    /// <param name="acts">The difficulty.</param>
    public Shooters(MonsterStrength strength, GameDatabase data, IActMap acts)
    {
        ArgumentNullException.ThrowIfNull(strength);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(acts);
        (_strength, _data, _acts) = (strength, data, acts);
    }

    /// <summary>From how many together they are a danger to stand before, or to walk up to.</summary>
    public const int Many = 3;

    /// <summary>True when <paramref name="monster"/>, in <paramref name="area"/>, shoots from afar.</summary>
    /// <param name="monster">The monster.</param>
    /// <param name="area">The level the character is in.</param>
    public bool Shoots(Monster monster, AreaId area)
    {
        ArgumentNullException.ThrowIfNull(monster);
        var difficulty = _acts.KnownAct?.Difficulty ?? Difficulty.Normal;
        var areaLevel = _data.Levels.Find(area)?.MonsterLevelIn(difficulty) ?? 0;
        return _strength.Of(monster.Class, difficulty, areaLevel, monster.Type) is { } might && might.Reach > MonsterStrength.SwingReach;
    }

    /// <summary>
    /// True when <paramref name="target"/> and all of <paramref name="others"/> shoot: none of them comes, so waiting for them is
    /// standing in their fire.
    /// </summary>
    /// <param name="target">The one fought.</param>
    /// <param name="others">Those about where the way to it leads.</param>
    /// <param name="area">The level the character is in.</param>
    public bool NoneComes(Monster target, IReadOnlyCollection<Monster> others, AreaId area)
    {
        ArgumentNullException.ThrowIfNull(others);
        return Shoots(target, area) && others.All(m => Shoots(m, area));
    }

    /// <summary>
    /// True when they are to be walked up to all the same: they only shoot, fewer than <see cref="Many"/> of them, none a unique or
    /// a champion. Beside them they are the easier kill, and their arrows come wherever the character stands.
    /// </summary>
    /// <param name="target">The one fought.</param>
    /// <param name="others">Those about where the way to it leads.</param>
    /// <param name="area">The level the character is in.</param>
    public bool ToWalkUpTo(Monster target, IReadOnlyCollection<Monster> others, AreaId area) =>
        others.Count + 1 < Many && NoneComes(target, others, area)
        && others.All(m => m.Type is not (MonsterType.Unique or MonsterType.Champion or MonsterType.SuperUnique));

    /// <summary>
    /// The same for a character whose skill reaches <paramref name="reach"/>: one that is cast from close by goes up to any number of them,
    /// as they hit the character from wherever they stand, and nothing of the character's gets back at them from there. Ordinary ones that swing, fewer than
    /// <see cref="Many"/>, do not keep it from them.
    /// </summary>
    // (Seven Bone Mages 13 off from a Druid whose Tornado is cast from 7: 8 s in their shots, two rejuvenations drunk and none of them hurt; run4089
    // 12:37:23-12:37:32, 25 December 2026.)
    // (Seven Misshapen with a unique among them, a few Vile Hunters before them: 16 s at the edge of their lightning, 100 % to 51 %, and six Tornados cast; run4316
    // 06:08:14-06:08:31, 28 December 2026.)
    internal bool ToWalkUpTo(Monster target, IReadOnlyCollection<Monster> others, AreaId area, int reach) =>
        !CastReach.FromCloseBy(reach) ? ToWalkUpTo(target, others, area)
        : Shoots(target, area) && others.Where(m => !Shoots(m, area)).ToList() is var swinging && swinging.Count < Many
            && swinging.All(m => m.Type is MonsterType.Normal or MonsterType.Minion);
}
