using D2Dotnet.Data;
using System.Collections.Frozen;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Combat;

// Stage 43 of the architecture's migration (.claude/rules/class-profiles.md): a trap Assassin's attack. Five traps is the game's cap, laid at one spot
// for their fire to meet (research: Maxroll's Trapsin, "place 5 Lightning Sentries in one spot"), by the target, between
// it and them; then the character waits nearby while they fight. Proven live with the Assassin (stage 49).

/// <summary>Where a trapper lays their traps, how many are missing there, and which skill lays them.</summary>
public static class TrapPlacement
{
    /// <summary>The most traps that stand at once (the game's cap).</summary>
    public const int MaxTraps = 5;

    /// <summary>How near the spot a trap of theirs counts as laid there (subtiles).</summary>
    public const int SpotRadius = 6;

    /// <summary>How far from the target the spot is (subtiles): by it, towards them.</summary>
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

    // True for a unit one of their trap skills leaves standing.
    internal static bool IsTrapUnit(MonsterId unit) => Units.Values.Contains(unit);

    /// <summary>True when <paramref name="skill"/> lays a trap.</summary>
    public static bool IsTrap(SkillId skill) => Units.ContainsKey(skill);

    /// <summary>
    /// The spot the traps go: the walkable point nearest <see cref="FromTarget"/> from the target on the line to them, its
    /// line to the target clear; the target's own spot when none is; null when that is not walkable either.
    /// </summary>
    public static Point? Spot(Point character, Point target, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var d = character.DistanceTo(target);
        if (d > FromTarget)
        {
            for (var step = FromTarget; step >= 0; step--)
            {
                var at = new Point(target.X + (int)Math.Round((character.X - target.X) * step / d), target.Y + (int)Math.Round((character.Y - target.Y) * step / d));
                if (grid.IsWalkable(at) && Sees(grid, at, target))
                    return at;
            }
        }

        return grid.IsWalkable(target) ? target : null;
    }

    /// <summary>
    /// The spot the traps go for a <paramref name="target"/> however far off: by it when the character throws that far, else as far towards it as they
    /// throw, when the traps see it from there, or beside the wall between them; null when no such spot is.
    /// </summary>
    /// <param name="character">Where the character stands.</param>
    /// <param name="target">Where the target stands.</param>
    /// <param name="grid">The level's grid.</param>
    /// <param name="farthest">How far off the character lays a trap (their build's range).</param>
    /// <param name="reach">How far a trap looks for a target (<see cref="Reach"/>).</param>
    // (Blood Raven in Hell, 13 to 25 off behind the dead the boss raises: "not walking into them" 20 times in half a minute, thirty of the dead round Kessra at the end and
    // out of the game with 93 % of the boss's life left, though a sentry shoots 25 off, through all between; run4414 09:22:32-09:23:19, 29 December 2026.)
    public static Point? Spot(Point character, Point target, MapGrid grid, int farthest, int reach) => Spot(character, target, grid, farthest, reach, barred: false);

    // (Barred: none of those thrown past what cannot be walked on came to stand there, so the spot is on the character's own side of it.)
    internal static Point? Spot(Point character, Point target, MapGrid grid, int farthest, int reach, bool barred)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var d = character.DistanceTo(target);
        if (d - FromTarget <= farthest && Spot(character, target, grid) is { } by && Lays(grid, character, by, barred))
            return by;
        // (Well within what they see, as Missing counts them.)
        for (var off = farthest; off > 0 && d - off <= reach - FromTarget; off--)
        {
            var at = new Point(character.X + (int)Math.Round((target.X - character.X) * off / d), character.Y + (int)Math.Round((target.Y - character.Y) * off / d));
            if (grid.IsWalkable(at) && Lays(grid, character, at, barred) && Sees(grid, at, target))
                return at;
        }

        // A wall between them: beside it, where the character throws to and the traps see past it, as near the target as there is.
        // (Blood Raven behind a fence: "round the wall" into 19 of the dead, not one trap more, and home to town with 60 % of the boss's life left, run4415
        // 09:41:22-09:41:35, 29 December 2026.)
        Point? nearest = null;
        for (var off = farthest; off >= FromTarget; off -= 3)
        {
            for (var turn = 0; turn < 16; turn++)
            {
                var (sin, cos) = Math.SinCos(turn * Math.PI / 8);
                var at = new Point(character.X + (int)Math.Round(cos * off), character.Y + (int)Math.Round(sin * off));
                if (at.DistanceTo(target) <= reach - FromTarget && (nearest is not { } n || at.DistanceTo(target) < n.DistanceTo(target))
                    && grid.IsWalkable(at) && Lays(grid, character, at, barred) && Sees(grid, at, target))
                    nearest = at;
            }
        }

        return nearest;
    }

    // Whether the game lays a trap there for a character who stands here; once barred, only where all between can be walked on.
    // (A champion Bone Mage behind the bars of a gate in the Jail: 43 casts in 20 s and one trap, on Kessra's own side of them, at full mana, and to town with the mage at 99 %;
    // run4444 17:00:38-17:00:59, 29 December 2026. The map tells such bars from lava or a ledge by nothing, and past those traps do land, 16 of 23 rounds in 45 logs: so what
    // comes of a round says it, NothingLanded.)
    private static bool Lays(MapGrid grid, Point character, Point at, bool barred) => grid.IsLineClear(character, at, barred ? CastReach.GroundBlocks : CollisionMap.MissileFlight);

    // Whether a round thrown to a spot past what cannot be walked on brought no trap at all: the game takes no throw there.
    internal static bool NothingLanded(Point character, Point thrownTo, MapGrid grid, IEnumerable<Monster> traps) =>
        !Lays(grid, character, thrownTo, barred: true) && NoneStands(thrownTo, traps);

    // Whether none of theirs stands at a spot.
    internal static bool NoneStands(Point spot, IEnumerable<Monster> traps) => traps.All(t => t.Position.DistanceTo(spot) > SpotRadius);

    // Whether a trap there shoots at the target sooner than at any of those its fire does nothing to: a trap shoots at whoever stands nearest it.
    private static bool ShootsAtIt(Point at, Point target, IEnumerable<Point> unhurt, int margin) =>
        unhurt.All(p => p.DistanceTo(at) >= at.DistanceTo(target) + margin);

    // The spot, or where one a trap thrown to has the target nearest and none of those its fire does nothing to (a step to spare, as it lands on one beside it as often): the
    // nearest to the target there is; null when there is none.
    // (A swarm of Black Locusts among Sand Warriors, whom no lightning hurts, in the Maggot Lair: five traps laid 2.2 from the swarm and 2.0 from a warrior, 12 s and not a point
    // of life lost; run4431 13:32:13-13:32:25, 29 December 2026.)
    internal static Point? AwayFromUnhurt(Point spot, Point character, Point target, MapGrid grid, int farthest, IReadOnlyList<Point> unhurt, bool barred = false)
    {
        ArgumentNullException.ThrowIfNull(grid);
        if (ShootsAtIt(spot, target, unhurt, 1))
            return spot;
        return (from dx in Enumerable.Range(-FromTarget, 2 * FromTarget + 1)
                from dy in Enumerable.Range(-FromTarget, 2 * FromTarget + 1)
                let at = new Point(target.X + dx, target.Y + dy)
                where ShootsAtIt(at, target, unhurt, 1) && at.DistanceTo(character) <= farthest && grid.IsWalkable(at) && Lays(grid, character, at, barred) && Sees(grid, at, target)
                orderby at.DistanceTo(target), at.DistanceTo(character)
                select (Point?)at).FirstOrDefault();
    }

    // How many of the traps shoot at one their fire does nothing to, nearer them than the target.
    internal static int Wasted(IEnumerable<Monster> traps, Point target, IReadOnlyList<Point> unhurt) => traps.Count(t => !ShootsAtIt(t.Position, target, unhurt, 0));

    // So much nearer a trap than the target stands one its fire does nothing to, for it to count as shooting at that one: less changes with a step of either.
    private const int Nearer = 3;

    // Those of the traps that shoot at the target or at another they hurt, not at one nearer them that their fire does nothing to.
    // (Five Lightning Sentries 18 off Korlic counted as at work on Korlic, within their reach of 25, while Madawc, whom no lightning hurts, stood 13 off them: 4 s and not a point of Korlic's
    // life, twice in a fight of 36 s; run4531 18:09:01-18:09:22, 30 December 2026.)
    internal static IReadOnlyList<Monster> ShootingAt(IReadOnlyList<Monster> traps, Monster target, World.MonsterQueries? monsters, MainPlayer player, SkillId trap, int reach) =>
        monsters is null ? traps : [.. traps.Where(t => monsters.Enemies(t.Position, reach).MinBy(m => m.Position.DistanceTo(t.Position)) is not { } nearest || nearest.Id == target.Id
            || nearest.Position.DistanceTo(t.Position) + Nearer > target.Position.DistanceTo(t.Position) || Hurts(monsters, player, nearest, trap))];

    internal static bool Hurts(World.MonsterQueries monsters, MainPlayer player, Monster monster, SkillId trap) =>
        !monsters.IsImmune(player, monster) && !DoesNothingTo(monsters, player, monster, trap);

    // The looks (LayTraps.Wait) at a target that loses no life before a trap goes beside it: over a second, longer than any trap takes between two shots.
    internal const int Unhurt = 8;

    // Traps that see a target on the map and take nothing from it for so long do not get to it from there: four sentries need a second or two for a hit.
    // (Three Rock Worms round a corner of the Maggot Lair, the traps 4 to 9 off with a clear line on the map: 30 s of traps at each and not a point of life; from in front of it the
    // same worm fell in 5 s; run4436 14:31:57-14:33:37, 29 December 2026.)
    internal static readonly TimeSpan InVainAfter = TimeSpan.FromSeconds(4);

    internal static (int Life, DateTime Since, bool TooLong) InVain((int Life, DateTime Since, bool TooLong)? before, int life, bool seen, DateTime now) =>
        before is not { } was || life < was.Life ? (life, now, false)
            : was.TooLong ? was
            : !seen ? (was.Life, now, false)
            : was with { TooLong = now - was.Since >= InVainAfter };

    // How far from those that take nothing the next ones go: past the wall's edge or the doorway they stand at, whatever holds their fire there.
    internal const int ElsewhereBy = 5;

    // The spot for traps laid anew once those standing where they see the target take nothing from it: the nearest to the target that is apart from all of them, and sees it too.
    // (Five Lightning Sentries 2 off a Devilkin in a doorway of the Tower Cellar, nothing between them on the map: 10 s waited by them at full mana, its life at 85 % at the end, and the
    // mercenary dead among eight monsters meanwhile; run4440 16:06:10-16:06:20, 29 December 2026.)
    internal static Point? Elsewhere(Point character, Point target, MapGrid grid, int farthest, int reach, IReadOnlyList<Point> inVain, bool barred = false)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var about = Math.Min(reach - FromTarget, 2 * ElsewhereBy);
        return (from dx in Enumerable.Range(-about, 2 * about + 1)
                from dy in Enumerable.Range(-about, 2 * about + 1)
                let at = new Point(target.X + dx, target.Y + dy)
                where at.DistanceTo(target) >= FromTarget && at.DistanceTo(target) <= about && at.DistanceTo(character) <= farthest
                    && inVain.All(p => p.DistanceTo(at) >= ElsewhereBy) && grid.IsWalkable(at)
                orderby at.DistanceTo(target), at.DistanceTo(character)
                select at).Where(at => Lays(grid, character, at, barred) && Sees(grid, at, target)).Select(at => (Point?)at).FirstOrDefault();
    }

    // Whether as many as are missing stand by the spot already, none of them with a line to the target: more thrown there land beside them, and see it as little.
    // (A Wraith in the wall of the Jail: four Lightning Sentries laid again every second for 12 s, each time in the place of the four just laid 3 off the spot, not a point of its life
    // lost, and the mercenary beaten down by the Death Clan beside it meanwhile; run4437 14:51:25-14:51:39, 29 December 2026.)
    internal static bool Blind(int missing, int standing, int count, Point spot, IEnumerable<Monster> traps, IReadOnlyList<Monster> seeing) =>
        missing > 0 && standing * 2 < count && traps.Count(t => t.Position.DistanceTo(spot) <= SpotRadius && !seeing.Contains(t)) >= missing;

    // Whether one more trap goes to the spot though none is missing: the target lost no life at so many looks, and no trap that sees it stands beside it.
    internal static bool OneBeside(int looksUnhurt, Point spot, Point target, IEnumerable<Monster> seeing) =>
        looksUnhurt >= Unhurt && spot.DistanceTo(target) <= SpotRadius && seeing.All(t => t.Position.DistanceTo(target) > SpotRadius);

    // Whether a trap thrown there sees the target: also from the steps beside the spot, as it lands on one of them as often.
    // (Four traps stood 1 off the spot and 4 off a Skeleton Archer, a burning house between; 14 were laid in 12 s and it lost nothing; run4418 10:14:53-10:15:05,
    // 29 December 2026.)
    private static bool Sees(MapGrid grid, Point at, Point target) =>
        grid.IsLineClear(at, target)
        && (target == at || new[] { new Point(at.X + 1, at.Y), new Point(at.X - 1, at.Y), new Point(at.X, at.Y + 1), new Point(at.X, at.Y - 1) }
            .All(beside => !grid.IsWalkable(beside) || grid.IsLineClear(beside, target)));

    /// <summary>How many traps of <paramref name="skill"/> are missing at <paramref name="spot"/> (<see cref="MaxTraps"/> less those standing within <see cref="SpotRadius"/>).</summary>
    public static int Missing(SkillId skill, Point spot, IEnumerable<Monster> monsters) => Missing(skill, spot, monsters, MaxTraps);

    /// <summary>
    /// How many traps of <paramref name="skill"/> are missing at <paramref name="spot"/> for <paramref name="count"/> to
    /// stand there (at most <see cref="MaxTraps"/>), less those standing within <see cref="SpotRadius"/>. (Stage 49: the
    /// trap Assassin's two Wake of Fire traps, their profile's <c>CombatStyle.Traps</c>.)
    /// </summary>
    // (Their traps as GameReader.ReadTraps gives them: standing, the dying already left out; no stats read, so no life to ask.)
    public static int Missing(SkillId skill, Point spot, IEnumerable<Monster> monsters, int count) => Missing(skill, spot, monsters, count, SpotRadius);

    /// <summary>
    /// How far a trap of <paramref name="skill"/> looks for a target (subtiles): its unit's AI's fourth parameter in monstats.txt
    /// (an Assassin's sentry, 25 for a Lightning Sentry, the wikis' 16.6 yards), or <see cref="SpotRadius"/> when the table has none.
    /// </summary>
    public static int Reach(GameDatabase data, SkillId skill)
    {
        ArgumentNullException.ThrowIfNull(data);
        return Units.TryGetValue(skill, out var unit) && data.Monsters.Find(unit) is { AiParameters.P4: > 0 and var search } ? search : SpotRadius;
    }

    /// <summary>
    /// How many traps of <paramref name="skill"/> are missing for <paramref name="count"/> to fire at <paramref name="target"/>:
    /// those standing with it well within their <paramref name="reach"/> count, wherever they were laid (a spot that moved
    /// with the target is no reason to lay one more past the game's cap of five, which only takes the place of their oldest).
    /// (Kessra, the Trap Assassin, laid one Lightning Sentry after another at a Strangler with five of theirs standing 2 to 6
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
        // (Of every kind: the game's cap of five is one for all their traps, so a Charged Bolt Sentry laid beside five Lightning
        // Sentries only takes the place of one: "4 Charged Bolt Sentry traps laid by it; 5 of theirs standing before", run3825
        // 00:05:06, 22 December 2026.)
        var near = monsters.Count(m => IsTrapUnit(m.Class) && m.Position.DistanceTo(target) <= within);
        return Math.Max(0, Math.Clamp(count, 0, MaxTraps) - near);
    }

    /// <summary>Those of <paramref name="traps"/> with nothing between them and <paramref name="target"/>: one behind a wall shoots at nothing there (all of them while the <paramref name="grid"/> is not known).</summary>
    // (Five of a fight on the other side of a wall counted for a Sand Warrior in the Maggot Lair's passages: 12 s waited by them, not one laid, its
    // life at 100 % throughout; run4096 14:30:32-14:30:44, 25 December 2026.)
    internal static IReadOnlyList<Monster> Seeing(IReadOnlyList<Monster> traps, Point target, MapGrid? grid) =>
        grid is null ? traps : [.. traps.Where(t => grid.IsLineClear(t.Position, target))];

    /// <summary>
    /// True when <paramref name="table"/> holds an attack besides its traps that the character can cast now (<paramref name="usable"/>):
    /// the character throws it while their traps work (the trap Assassin's Fire Blast beside their Wake of Fire), rather than wait by them.
    /// (Stage 49.)
    /// </summary>
    public static bool HasAttackBesides(IEnumerable<SkillId> table, Func<SkillId, bool> usable)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(usable);
        return table.Where(s => !IsTrap(s)).Any(usable);
    }

    /// <summary>
    /// Whether <paramref name="trap"/> does nothing to <paramref name="monster"/> while another attack of the character's does (a trap Assassin's Fire Blast at what is immune
    /// to lightning): that attack is the fight's then, with all it asks for, a clear line above all.
    /// </summary>
    /// <param name="monsters">What the character's attacks do to them.</param>
    /// <param name="player">The character.</param>
    /// <param name="monster">The monster.</param>
    /// <param name="trap">The trap the character lays.</param>
    public static bool DoesNothingTo(World.MonsterQueries monsters, MainPlayer player, Monster monster, SkillId trap)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        return !monsters.IsImmune(player, monster) && SkillTableAttack.ResistanceOf(trap) is { } stat && monsters.Resistance(player, monster, stat) >= 95;
    }

    /// <summary>The first trap skill of <paramref name="table"/> the character can lay now (<paramref name="usable"/>), or null.</summary>
    public static SkillId? SkillFrom(IEnumerable<SkillId> table, Func<SkillId, bool> usable)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(usable);
        return table.Where(IsTrap).Where(usable).Select(s => (SkillId?)s).FirstOrDefault();
    }
}
