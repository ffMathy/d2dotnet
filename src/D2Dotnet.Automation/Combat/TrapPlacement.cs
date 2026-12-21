using System.Collections.Frozen;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Combat;

// Stage 43 of the architecture's migration (.claude/rules/class-profiles.md): a trap Assassin's attack. Five traps is the game's cap, laid at one spot
// for their fire to meet (research: Maxroll's Trapsin, "place 5 Lightning Sentries in one spot"), by the target, between
// it and her; then she waits nearby while they fight. Proven live with the Assassin (stage 49).

/// <summary>Where a trapper lays her traps, how many are missing there, and which skill lays them.</summary>
public static class TrapPlacement
{
    /// <summary>The most traps that stand at once (the game's cap).</summary>
    public const int MaxTraps = 5;

    /// <summary>How near the spot a trap of hers counts as laid there (subtiles).</summary>
    public const int SpotRadius = 6;

    /// <summary>How far from the target the spot is (subtiles): by it, towards her.</summary>
    public const int FromTarget = 3;

    /// <summary>
    /// The monster each trap skill leaves standing (monstats.txt's trap rows, as skills.txt's <c>summon</c> column names
    /// them; Wake of Fire's is the game's "WakeOfDestruction").
    /// </summary>
    public static IReadOnlyDictionary<SkillId, MonsterId> Units { get; } = new Dictionary<SkillId, MonsterId>
    {
        [SkillId.WakeOfFire] = MonsterId.WakeOfDestruction,
        [SkillId.ChargedBoltSentry] = MonsterId.ChargedBoltSentry,
        [SkillId.LightningSentry] = MonsterId.LightningSentry,
        [SkillId.WakeOfInferno] = MonsterId.InfernoSentry,
        [SkillId.DeathSentry] = MonsterId.DeathSentry,
    }.ToFrozenDictionary();

    /// <summary>True when <paramref name="skill"/> lays a trap.</summary>
    public static bool IsTrap(SkillId skill) => Units.ContainsKey(skill);

    /// <summary>
    /// The spot the traps go: the walkable point nearest <see cref="FromTarget"/> from the target on the line to her, its
    /// line to the target clear; the target's own spot when none is; null when that is not walkable either.
    /// </summary>
    public static Point? Spot(Point her, Point target, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var d = her.DistanceTo(target);
        if (d > FromTarget)
        {
            for (var step = FromTarget; step >= 0; step--)
            {
                var at = new Point(target.X + (int)Math.Round((her.X - target.X) * step / d), target.Y + (int)Math.Round((her.Y - target.Y) * step / d));
                if (grid.IsWalkable(at) && grid.IsLineClear(at, target))
                    return at;
            }
        }

        return grid.IsWalkable(target) ? target : null;
    }

    /// <summary>How many traps of <paramref name="skill"/> are missing at <paramref name="spot"/> (<see cref="MaxTraps"/> less those standing within <see cref="SpotRadius"/>).</summary>
    public static int Missing(SkillId skill, Point spot, IEnumerable<Monster> monsters) => Missing(skill, spot, monsters, MaxTraps);

    /// <summary>
    /// How many traps of <paramref name="skill"/> are missing at <paramref name="spot"/> for <paramref name="count"/> to
    /// stand there (at most <see cref="MaxTraps"/>), less those standing within <see cref="SpotRadius"/>. (Stage 49: the
    /// trap Assassin's two Wake of Fire traps, her profile's <c>CombatStyle.Traps</c>.)
    /// </summary>
    public static int Missing(SkillId skill, Point spot, IEnumerable<Monster> monsters, int count)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        if (!Units.TryGetValue(skill, out var unit))
            return 0;
        // (Traps laid elsewhere do not count: a new one past the cap takes the place of her oldest.)
        // (Her traps as GameReader.ReadTraps gives them: standing, the dying already left out; no stats read, so no life to ask.)
        var here = monsters.Count(m => m.Class == unit && m.Position.DistanceTo(spot) <= SpotRadius);
        return Math.Max(0, Math.Clamp(count, 0, MaxTraps) - here);
    }

    /// <summary>
    /// True when <paramref name="table"/> holds an attack besides its traps that she can cast now (<paramref name="usable"/>):
    /// she throws it while her traps work (the trap Assassin's Fire Blast beside her Wake of Fire), rather than wait by them.
    /// (Stage 49.)
    /// </summary>
    public static bool HasAttackBesides(IEnumerable<SkillId> table, Func<SkillId, bool> usable)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(usable);
        return table.Where(s => !IsTrap(s)).Any(usable);
    }

    /// <summary>The first trap skill of <paramref name="table"/> she can lay now (<paramref name="usable"/>), or null.</summary>
    public static SkillId? SkillFrom(IEnumerable<SkillId> table, Func<SkillId, bool> usable)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(usable);
        return table.Where(IsTrap).Where(usable).Select(s => (SkillId?)s).FirstOrDefault();
    }
}
