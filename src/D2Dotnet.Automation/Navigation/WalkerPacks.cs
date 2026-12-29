using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// (Moved out of Walker.cs as it reached 800 lines with the walk as a routine, 17 December 2026: unchanged.)

/// <summary>The walker's judgments of the packs on the way: what is passed by, what is a pack where a hop lands.</summary>
public sealed partial class Walker
{
    // The level is only crossed for something in it (FieldMode.Passing): with the mana to hop on, nothing on the way is stopped for, whatever
    // the character's attacks do to it; what stands where the trip ends is fought there. (The Chaos Sanctuary, thirteen hops, 5 s, from the entrance
    // to the first seal: two Venom Lords where the next hop landed were fought from the entrance, their pack of 20 Doom Knights immune to fire
    // came to that, and Ysmira was driven out four times and died without having seen a seal; run4026-4027 21:19-21:25, 24 December 2026.)
    private bool Passing => Clearing && _fieldMode?.Passing == true;

    // The level is cleared, every pack on the way is what the character came for.
    private bool FightsItsWay => Clearing && !Passing;

    // How many where a hop lands are fought from here first; none are on the way through a level only crossed.
    private int PackStoppedFor(bool ends) => Passing && !ends ? int.MaxValue : Clearing ? 2 : 4;

    // Passing through, and a pack where the next hop lands, immune ones too (they hit as hard, and nothing of theirs stops
    // them: 91% of their life to 19% in 2 s among Doom Knights): is the teleport path laid round those in sight?
    private bool LaidRoundPack(MapGrid grid, WalkSession session) =>
        Passing && TeleportTravel(Player()) && Hopper().CanCrossHiddenWalls && NextTeleport(grid, session) is { } landing && PackToPass(Player(), landing, session.Target)
        && Player() is var me && Enemies(me.Position, 60).ToList() is var pack
        // (As far round them as PackToPass looks: where they will be as the character lands, not where they stand. Laid only 12 round
        // where they stood, the next landing was still among them, and the character hopped in beside a pack of Doom Knights.)
        && _planner.RouteRound(grid, session.Target, pack.Select(m => m.Position).ToList(),
            clearance: Math.Max(12, PackWithin(tripEnds: false) + (int)Math.Ceiling(pack.Max(m => Comes(me, m)))));

    // (Not where the trip ends: there the character stands among them all the same, and what the character can fight is fought from here.)
    private bool PackToPass(MainPlayer me, Point landing, Point target) =>
        Passing && !TripEnds(landing, target, TeleportHop) && Enemies(me.Position, TeleportHop + 20).Count(m => landing.DistanceTo(m.Position) - Comes(me, m) <= PackWithin(tripEnds: false)) >= 2;

    /// <summary>
    /// Which monsters are worth stopping for, and what those where a hop lands are to them (null: the packs are counted, four
    /// of any kind).
    /// </summary>
    public Engagement? Engagement { get; init; }


    // How far a monster comes in the time a hop takes them to land and look round (their cast, from their faster cast rate, and one
    // more): the Zealots and Hierophants of Travincal ran 10 in it at their landing, 17 December 2026, 19:31:40, when none were
    // within 12 of it as the character cast, and took them from 100% to 58% in two seconds.
    private double Comes(MainPlayer me, Monster monster) =>
        _monsters.Comes(monster, 2 * me.CastingFrames / 25.0);

    // The way in a trip to that spot is to (null: none is there).
    internal static Point? WayInAt(Point target, IEnumerable<Point> warps) =>
        warps.Where(w => w.DistanceTo(target) <= AroundClearer.BesideIt).OrderBy(w => w.DistanceTo(target)).Select(w => (Point?)w).FirstOrDefault();

    // On their way to something, or after champions and chests: what is no danger is passed by.
    private bool PassingBy => Engagement is { Purpose: not FieldPurpose.Monsters };

    // After champions and chests the character hops past the rest, so more of their mana is for hopping: a quarter is kept for the fight
    // with a leader, whose Fire Balls or Bone Spears it pays for, and one within reach is fought before the next hop.
    // (While a hop is dear a quarter is two or three shots: three hops to a champion in Tal Rasha's second tomb and two shots at it, then out
    // of mana with 15 about, three hunts in a row; run3997 12:13:00, 12:14:54 and 12:17:10, 24 December 2026.)
    /// <summary>The mana (percent) a hunt for champions and chests keeps for its fights: below it the character walks; more while a hop is dear.</summary>
    /// <param name="dear">Whether a hop is dear for the character (<see cref="Combat.SkillMana.IsDearHop"/>).</param>
    public static int HuntingManaKept(bool dear) => dear ? 60 : 25;

    private bool HopsAfterPrizes(MainPlayer me) =>
        !_walkState.Retreating && !(me.ManaPercent < HuntingManaKept(HopDear(me))) && _movement.Value.Can(MobilityKind.Blink, new MoveContext(me))
        && !Enemies(me.Position, ThreatTracker.FightRange).Any(m => Engagement!.IsWanted(m) && !_monsters.IsImmune(me, m) && !_blacklist.GivenUp(m.Id) && !_blacklist.Hopeless(me, m) && _threats.CanReach(me, m));

    /// <summary>
    /// How many monsters a hop would land them among when they are to be gone round or fought first; 0 when the hop is made. On
    /// their way to something they are judged by what they can do to them there (passing through, or standing there where the trip
    /// ends), not by their number.
    /// </summary>
    // Only those the fight from here takes on count as a pack to fight from here: those their skills hurt, not given up, and
    // in reach from where the character stands as the fight itself judges it (ThreatTracker.InReach, AreaClearer's test). (Run2943
    // 21:17:57, the Tower Cellar: two Ghosts and two Dark Stalkers by the landing, 35 off but 79 steps round a wall; the
    // fight from here passed them all over as out of reach, they still counted, and the character fought "them from here" four times
    // over with not a cast, then hopped among them all the same.) Those left out are gone round, as the immune ones are.
    private int PackAt(MapGrid grid, IReadOnlyList<Point> reach, int sight, int within, int most, bool ends)
    {
        var me = Player();
        var there = Enemies(me.Position, sight).Where(m => !InTheWall(m) && !_monsters.IsImmune(me, m) && !_blacklist.GivenUp(m.Id) && reach.Any(p => p.DistanceTo(m.Position) - Comes(me, m) <= within)
            && FightableFromHere(grid, me, m)).ToList();
        if (!PassingBy)
            return there.Count >= most ? there.Count : 0;
        // (Those that cannot be hurt hurt them all the same.)
        if (there.Count == 0 || Engagement!.Landing(me, reach, Enemies(me.Position, sight), ends) is not { IsDanger: true } threat)
            return 0;
        if (ends || !Engagement.HopsOnSooner(me, threat, sight))
            return Said(threat, there.Count);
        Said(threat, there.Count);
        Log("Hopping on through them: the fight from here would cost more.");
        return 0;
    }

    // How often a trip looks in on the pack at its end from another spot before the last hop is made all the same.
    private const int MostLooksIn = 2;

    // Where to hop instead of among the pack where the trip ends, when none of it can be fought from here: in one cast, clear of them all, with
    // one of those their skills hurt in reach. Null: no pack there, one that can be fought from here (PackAt's), or no such spot.
    private Point? LookIn(MapGrid grid, Point landing)
    {
        var me = Player();
        var there = Enemies(landing, PackWithin(tripEnds: true)).Where(m => !InTheWall(m) && !_monsters.IsImmune(me, m) && !_blacklist.GivenUp(m.Id)).ToList();
        if (there.Count < PackStoppedFor(ends: true) || there.Any(m => FightableFromHere(grid, me, m)))
            return null;
        return OutOfThePack.Landing(grid, me.Position, [.. Enemies(landing, TeleportHop + 20).Select(m => m.Position)],
            p => _planner.Reaches(me.Position, p) && there.Any(m => m.Position.DistanceTo(p) <= RangedPositioning.CastRange
                && grid.IsLineClear(p, m.Position, RangedPositioning.MissileHalfWidth)), reach: RangedPositioning.CastRange);
    }

    // Whether the fight from where the character stands reaches it: the same test the fight makes before it takes one on.
    private static bool FightableFromHere(MapGrid grid, MainPlayer me, Monster monster) =>
        ThreatTracker.InReach(grid, me.Position, monster.Position, RangedPositioning.MissileHalfWidth);

    private int Said(ThreatReport threat, int count)
    {
        // (Once for the same threat: its share of their life changes at every look.)
        var kind = string.Concat(threat.Reason.Where(c => !char.IsDigit(c)));
        if (kind != _lastThreat)
            Log($"The next landing is {(threat.Grade == ThreatGrade.Deadly ? "deadly" : "dangerous")} for them: {threat.Reason}.");
        _lastThreat = kind;
        return count;
    }

    private string? _lastThreat;

    // A worth that asks nothing of the monster (whether the landing is still a danger), worked out once per read of the
    // game, not once per monster: the fight's search asks it of each, and 14 asked it 14 times, 180 ms of a search in
    // Hell's Jail (run3592 23:20:40, "0 worth it 197 ms"). The answer changes only when the game is read again (the
    // clock's generation: every input and every wait).
    private Func<Monster, bool> OncePerRead(Func<bool> answer)
    {
        (long Generation, bool Answer)? last = null;
        return _ =>
        {
            if ((_clock as GameClock)?.Generation?.Current is not { } now)
                return answer();
            if (last is not { } known || known.Generation != now)
                last = known = (now, answer());
            return known.Answer;
        };
    }

    // The level the character is in is cleared of its monsters (levelling, a quest that asks for it), not crossed or searched.
    private bool Clearing => !_walkState.Travelling && (_fieldMode?.Clearing == true || _explorer.Value.ClearingAll);

    /// <summary>
    /// Whether monsters standing on the way are looked for, to go round them or fight them: always on foot; for one who hops, once a
    /// step on foot failed (no hop from there, and something in the way), and three fights a walk at the most.
    /// </summary>
    // (A Sand Maggot filling a corridor of the Maggot Lair, 1 off: a character with Blade Warp pushed against it for 10 s until the walk gave
    // up, as only those who never hop looked; run4159 09:59:57-10:00:07, 26 December 2026.)
    public static bool LooksForWalled(bool fight, bool hops, int failures, int fought) => fight && fought < FightsThrough && (!hops || failures > 0);

    private const int FightsThrough = 3;

    /// <summary>
    /// True when the way is given up in this game: fought through as often as it is tried, only monsters none of their skills hurts on it with no mercenary
    /// to kill them (<paramref name="held"/>), and none of those <paramref name="before"/> gone.
    /// </summary>
    // (Sand Warriors immune to lightning in a one-lane passage of the Maggot Lair, the mercenary dead: fought through three times in a second, then walked into
    // for 35 s, 89 % to 11 % of the character's life and out of the game all the same; run4425 12:10:30-12:11:09, 29 December 2026.)
    internal static bool HeldForGood(int fought, int before, int now, bool held) => held && fought >= FightsThrough && now >= before;

    /// <summary>
    /// True when the monsters within reach are fought before the next hop: gold farming or a level cleared, at the spot
    /// itself (not on the way to it, <paramref name="travelling"/>), with one the character can fight within reach.
    /// </summary>
    public static bool FightsBeforeHopping(bool clearing, bool travelling, bool fightableInReach) => clearing && !travelling && fightableInReach;

    /// <summary>The mana (percent) gold farming, or clearing a level, keeps for its fights: below it the character walks instead of blinking.</summary>
    public const int FarmingManaKept = 50;

    /// <summary>The mana (percent) kept for the fights while a hop is dear (<see cref="Combat.SkillMana.IsDearHop"/>): a hop is made from a nearly full orb only, which fills by itself.</summary>
    public const int DearHopManaKept = 85;

    /// <summary>
    /// True when the mana left is for fighting, not for travelling: gold farming or clearing a level with less than <see cref="FarmingManaKept"/>,
    /// or anywhere with less than <see cref="DearHopManaKept"/> while a hop is dear.
    /// </summary>
    public static bool KeepsManaToFight(bool clearing, int? manaPercent, bool dear = false) =>
        manaPercent < (dear ? DearHopManaKept : clearing ? FarmingManaKept : 0);

    /// <summary>True when a hop lands them where the trip ends, within a hop and a half of the target: the character stays there.</summary>
    public static bool TripEnds(Point landing, Point target, int hop) => landing.DistanceTo(target) <= hop * 1.5;

    /// <summary>
    /// True when the rest of the trip is run: a hop is dear for the character and the target within three hops. What waits there comes into
    /// sight a few at a time, and the character meets it with the mana of the hops. Not while gold farming, which passes the monsters by.
    /// </summary>
    // (The last hop to the Chaos Sanctuary's third seal, from one monster in sight to a dozen about them: the mercenary dead 4 s later, the
    // character driven out after 20; run3997 12:04:17, 24 December 2026. Three, as one across the open went 29 steps, not a hop's 18: a hop
    // from farther off lands no nearer than some 25, from where what stands there is seen.)
    public static bool EndsOnFoot(bool dear, bool farming, Point at, Point target, int hop) =>
        dear && !farming && at.DistanceTo(target) <= 3 * hop;

    /// <summary>
    /// How near a landing the monsters are a pack to fight before the hop: 8 on the way past them, 16 where the trip ends.
    /// (The Chaos Sanctuary's steps, run 2669: "round the 26 monsters in sight", landed 12 from fifteen of them, and that was
    /// where the character was going: cursed, 39% life and out of the game 3 s later.)
    /// </summary>
    public static int PackWithin(bool tripEnds) => tripEnds ? 16 : 8;

    // Act IV's trapped souls: in the walls, they come after nobody (the monsters the character cannot hurt that walk do, and count where the character lands).
    private static bool InTheWall(Monster monster) => MonsterQueries.InTheWall(monster);
}
