using D2Dotnet.Data;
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

    // True for a unit one of her trap skills leaves standing.
    private static bool IsTrapUnit(MonsterId unit) => Units.Values.Contains(unit);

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
    // (Her traps as GameReader.ReadTraps gives them: standing, the dying already left out; no stats read, so no life to ask.)
    public static int Missing(SkillId skill, Point spot, IEnumerable<Monster> monsters, int count) => Missing(skill, spot, monsters, count, SpotRadius);

    /// <summary>
    /// How far a trap of <paramref name="skill"/> looks for a target (subtiles): its unit's AI's fourth parameter in monstats.txt
    /// (an Assassin's sentry, 25 for a Lightning Sentry, the wikis' 16.6 yards), or <see cref="SpotRadius"/> when the table has none.
    /// </summary>
    public static int Reach(GameDatabase data, SkillId skill)
    {
        ArgumentNullException.ThrowIfNull(data);
        return Units.TryGetValue(skill, out var unit) && data.Monsters.Find(unit) is { AiParameters: { Count: > 3 } p } && p[3] > 0 ? p[3] : SpotRadius;
    }

    /// <summary>
    /// How many traps of <paramref name="skill"/> are missing for <paramref name="count"/> to fire at <paramref name="target"/>:
    /// those standing with it well within their <paramref name="reach"/> count, wherever they were laid (a spot that moved
    /// with the target is no reason to lay one more past the game's cap of five, which only takes the place of her oldest).
    /// (Kessra, the Trap Assassin, laid one Lightning Sentry after another at a Strangler with five of hers standing 2 to 6
    /// from the spot, as one at 6.3 counted as elsewhere, and ran dry of mana and potions in the Chaos Sanctuary three
    /// times in a quarter of an hour, run3824 23:40-23:42, 21 December 2026.)
    /// </summary>
    public static int Missing(SkillId skill, Point target, IEnumerable<Monster> monsters, int count, int reach)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        if (!Units.ContainsKey(skill))
            return 0;
        // (Well within: a step or two of the target's off the edge still leaves it in their fire.)
        var within = Math.Max(SpotRadius, reach - FromTarget);
        // (Of every kind: the game's cap of five is one for all her traps, so a Charged Bolt Sentry laid beside five Lightning
        // Sentries only takes the place of one: "4 Charged Bolt Sentry traps laid by it; 5 of hers standing before", run3825
        // 00:05:06, 22 December 2026.)
        var near = monsters.Count(m => IsTrapUnit(m.Class) && m.Position.DistanceTo(target) <= within);
        return Math.Max(0, Math.Clamp(count, 0, MaxTraps) - near);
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
