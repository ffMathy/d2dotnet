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

// Stage 30 of docs/architecture.md: the SampleBot's Bot.WalkTo and WalkToCore (Bot.Walk.cs), with the danger cost of a
// retreat (Danger), the way round monsters on the way (MonstersOnWay), the path kept while she is still on it and the
// teleport path's next landing (Bot.NextTeleport, with its write of _walkPath), moved verbatim with their comments. What
// changed: the walk's state is a WalkSession made by the call (was the bot's _walkTarget, _walkPath and _walkingToName,
// and the loop's locals the chores read), so a walk inside a walk no longer overwrites the outer one's path; the chores
// at each step (the fight on the way, the pick-up, the chests and shrines, the belt) are the interjections, run by the
// InterjectionRunner at the same point and in the same order, with the same step lines and Slow lines; the hit noted on
// the way is the walker's (was Bot._hitWhileWalking). Departures: the times come from the
// clock's TimeProvider (the system's in the bot, so the same); the log lines go through [LoggerMessage] in the same
// words; the stall's Stuck is the library's NavigationStuckException (was the SampleBot's Stuck).
// Stage 31: the doors are the DoorService's (were the bot's, through the seam), and the way out of a stall (a door, a
// hidden wall, the mercenary, a side step, giving up), the else-ifs after a failed step, is the StuckChain's handlers,
// moved verbatim; the spots teleported over a hidden wall from are the session's OverWalls (was a local here).
// Stage 61: the walk is asynchronous (WalkToAsync): the interjections, the hops, the steps on foot and the stuck chain
// awaited, a token passed down; the trip's time in casts is a StrongBox the hops add to (an async method takes no ref).
// What it still called synchronously then was not that stage's (the fight on the way and the doors' object click, seams).
// Stage 69 (step 11): the ILegacyWalk seam is retired. The spot's name is the ISpotDescriber's (the SpotDescriber), the
// cursor the ICursorClearer's (the InventoryKeeper), the spots passed the LevelExplorer's (through Lazy: it walks with
// this), the teleport's rule for travelling TeleportTravel below (was Bot.TeleportTravel: not retreating, and the
// movement's Can(Blink), through Lazy), the travel flag the IWalkState's, the monster reads the MonsterQueries', the
// given-up and hopeless the TargetBlacklist's, the fight's target the ThreatTracker's, the fight on the way the
// INearbyFight's (the AreaClearer, through Lazy: it fights by walking) and the Meteor where a hop lands the IPackOpener's
// (through Lazy): the same calls in the same order.

/// <summary>
/// Walks along the level's paths to a spot, a few subtiles at a time (or by teleport along the teleport path), running
/// the interjections at each step when fighting, and getting round what blocks her.
/// </summary>
public sealed partial class Walker : IWalker
{
    private readonly HeartbeatPlayer _player;

    // The walk's rounds run as a routine (the panel's step is the walker's own, told at each part of a round).
    private readonly RoutineRunner _chores = new();
    private readonly MonsterQueries _monsters;
    private readonly PanelCloser _panels;
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly IActivityReporter _reporter;
    private readonly TeleportPlanner _planner;
    private readonly CastBlinkMobility _teleport;
    // (Stage 50 of docs/architecture.md: the blinks the walk hops with, the first she can use: Teleport, else the
    // Warlock's Blade Warp. Teleport alone when none is given, as before.)
    private readonly IReadOnlyList<CastBlinkMobility> _blinks;
    private readonly WalkMobility _walk;
    private readonly InterjectionRunner _interjections;
    private readonly DoorService _doors;
    private readonly StuckChain _stuck;
    private readonly ILogger _logger;
    private readonly ISpotDescriber _spots;
    private readonly ICursorClearer _cursor;
    private readonly Lazy<LevelExplorer> _explorer;
    private readonly IWalkState _walkState;
    private readonly Lazy<IMovement> _movement;
    private readonly TargetBlacklist _blacklist;
    private readonly ThreatTracker _threats;
    private readonly Lazy<INearbyFight> _fight;
    private readonly Lazy<IPackOpener> _packs;
    private readonly Survival.FieldMode? _fieldMode;
    private readonly Lazy<Survival.IHopRest>? _rest;

    /// <summary>A walker that moves through <paramref name="walk"/> and <paramref name="teleport"/>.</summary>
    /// <param name="player">Her, read afresh at a safe point.</param>
    /// <param name="monsters">The enemies near her.</param>
    /// <param name="panels">The panels closed with Escape.</param>
    /// <param name="reader">The panels, the objects and the monsters.</param>
    /// <param name="clock">The waits and the times.</param>
    /// <param name="reporter">The step, for the panel.</param>
    /// <param name="planner">The teleport path.</param>
    /// <param name="teleport">The hops (Teleport).</param>
    /// <param name="walk">The steps on foot.</param>
    /// <param name="interjections">The chores at each step.</param>
    /// <param name="doors">The doors on the way.</param>
    /// <param name="stuck">The ways out of a stall.</param>
    /// <param name="roles">What the walk asks of the other roles on the way (the spot's name, the cursor, the fight).</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="blinks">
    /// The blinks the walk hops with, the first she can use (stage 50: Teleport, then Blade Warp); none: <paramref name="teleport"/> alone.
    /// </param>
    public Walker(HeartbeatPlayer player, MonsterQueries monsters, PanelCloser panels, GameReader reader, IGameClock clock, IActivityReporter reporter,
        TeleportPlanner planner, CastBlinkMobility teleport, WalkMobility walk, InterjectionRunner interjections, DoorService doors,
        StuckChain stuck, WalkerRoles roles, ILogger<Walker>? logger = null, IReadOnlyList<CastBlinkMobility>? blinks = null)
    {
        ArgumentNullException.ThrowIfNull(roles);
        (_spots, _cursor, _explorer, _walkState, _movement, _blacklist, _threats, _fight, _packs) =
            (roles.Spots, roles.Cursor, roles.Explorer, roles.WalkState, roles.Movement, roles.Blacklist, roles.Threats, roles.Fight, roles.Packs);
        _fieldMode = roles.FieldMode;
        _rest = roles.Rest;
        ArgumentNullException.ThrowIfNull(doors);
        ArgumentNullException.ThrowIfNull(stuck);
        (_doors, _stuck) = (doors, stuck);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(panels);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(planner);
        ArgumentNullException.ThrowIfNull(teleport);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(interjections);
        (_player, _reader, _clock, _reporter, _planner, _teleport, _walk, _interjections) =
            (player, reader, clock, reporter, planner, teleport, walk, interjections);
        (_monsters, _panels) = (monsters, panels);
        _logger = logger ?? (ILogger)NullLogger.Instance;
        _blinks = blinks is { Count: > 0 } ? blinks : [teleport];
    }

    // Teleporting along the way: a caster with Teleport and the mana for a cast, not fleeing, not in a town (where
    // no skill can be cast: thirteen casts on the way out of the Pandemonium Fortress, each then walked); travelling,
    // exploring and levelling alike. (Levelling teleported only with no monster within 20, and walked most of each
    // trip; what is within reach of a fight is fought before every hop all the same, and what a landing shows is
    // gone after next.)
    // (Stage 41 of docs/architecture.md: the movement's Can(Blink), Teleport's CanUse: out of town with the mana for a cast.)
    // (Stage 69, step 11: was Bot.TeleportTravel, Bot.Teleport.cs, which the walk asked through ILegacyWalk; the retreat
    // is the walk state's, the movement the IMovement given.)
    /// <summary>True when she travels by teleport now: Teleport and the mana for it, not retreating, not in a town.</summary>
    /// <param name="me">Her, as just read.</param>
    public bool TeleportTravel(MainPlayer me) => Current?.KeepsToFoot != true && Hops(me);

    private bool Hops(MainPlayer me) => Engagement is { Purpose: FieldPurpose.Prizes } ? HopsAfterPrizes(me) :
        // (As long as there is the mana for a cast: low mana is no reason to walk; it comes back on its own, no potion
        // drunk for teleporting.)
        // (Gold farming keeps half of her mana for the fights: there every potion is paid for out of what is earned, and a
        // blink past the monsters earns nothing. Eight hops to the first room of Tal Rasha's Tomb left her one Meteor.)
        !_walkState.Retreating && !KeepsManaToFight((_fieldMode?.NoPotions == true || Clearing) && Current?.Crossing != true, me.ManaPercent) && _movement.Value.Can(MobilityKind.Blink, new MoveContext(me))
        // (Clearing a farming spot, what is within reach is fought, not hopped past: its gold and items are what she came
        // for. Run 2627, the Sewers: seven hops and two chests among five Burning Dead with not a shot fired, 100% life to
        // 18% in 5 s.)
        // (A level cleared for its monsters the same: levelling and the quests that clear one. Run 2658, 04:24, levelling in
        // Travincal: 58 rooms in 80 s, hopping past everything, 2 kills, every mana potion gone; "driven out" at 4% mana.)
        && !FightsBeforeHopping(_fieldMode?.NoPotions == true || Clearing, _walkState.Travelling, Enemies(me.Position, ThreatTracker.FightRange)
            .Any(m => !_monsters.IsImmune(me, m) && !_blacklist.GivenUp(m.Id) && !_blacklist.Hopeless(me, m) && !PassesBy(me, m) && _threats.CanReach(me, m)));

    // The level is only crossed for something in it, and her attacks hardly hurt this one (FieldMode.Passing): not stopped
    // for. (The Chaos Sanctuary's Venom Lords to a Fire Sorceress: four fifths resisted, 2,900 life each.)
    private bool PassesBy(MainPlayer me, Monster monster) => Passing && _monsters.Resisted(me, monster) >= MonsterQueries.HardlyHurtFrom;

    private bool Passing => Clearing && _fieldMode?.Passing == true;

    // Passing through, and a pack where the next hop lands, immune ones too (they hit as hard, and nothing of hers stops
    // them: 91% of her life to 19% in 2 s among Doom Knights): is the teleport path laid round those in sight?
    private bool LaidRoundPack(MapGrid grid, WalkSession session) =>
        Passing && TeleportTravel(Player()) && Hopper().CanCrossHiddenWalls && NextTeleport(grid, session) is { } landing && PackToPass(Player(), landing, session.Target)
        && Enemies(Player().Position, 60).ToList() is var pack
        // (As far round them as PackToPass looks: where they will be as she lands, not where they stand. Laid only 12 round
        // where they stood, the next landing was still among them, and she hopped in beside a pack of Doom Knights.)
        && _planner.RouteRound(grid, session.Target, pack.Select(m => m.Position).ToList(),
            clearance: Math.Max(12, PackWithin(tripEnds: false) + (int)Math.Ceiling(pack.Max(m => Comes(Player(), m)))));

    // (Not where the trip ends: there she stands among them all the same, and what she can fight is fought from here.)
    private bool PackToPass(MainPlayer me, Point landing, Point target) =>
        Passing && !TripEnds(landing, target, TeleportHop) && Enemies(me.Position, TeleportHop + 20).Count(m => landing.DistanceTo(m.Position) - Comes(me, m) <= PackWithin(tripEnds: false)) >= 2;

    /// <summary>
    /// Which monsters are worth stopping for, and what those where a hop lands are to her (null: the packs are counted, four
    /// of any kind).
    /// </summary>
    public Engagement? Engagement { get; init; }


    // How far a monster comes in the time a hop takes her to land and look round (her cast, from her faster cast rate, and one
    // more): the Zealots and Hierophants of Travincal ran 10 in it at her landing, 17 December 2026, 19:31:40, when none were
    // within 12 of it as she cast, and took her from 100% to 58% in two seconds.
    private double Comes(MainPlayer me, Monster monster) =>
        _monsters.Comes(monster, 2 * me.CastingFrames / 25.0);

    // On her way to something, or after champions and chests: what is no danger is passed by.
    private bool PassingBy => Engagement is { Purpose: not FieldPurpose.Monsters };

    // After champions and chests she hops past the rest, so more of her mana is for hopping: a quarter is kept for the fight
    // with a leader, whose Fire Balls or Bone Spears it pays for, and one within reach is fought before the next hop.
    private const int HuntingManaKept = 25;

    private bool HopsAfterPrizes(MainPlayer me) =>
        !_walkState.Retreating && !(me.ManaPercent < HuntingManaKept) && _movement.Value.Can(MobilityKind.Blink, new MoveContext(me))
        && !Enemies(me.Position, ThreatTracker.FightRange).Any(m => Engagement!.IsWanted(m) && !_monsters.IsImmune(me, m) && !_blacklist.GivenUp(m.Id) && !_blacklist.Hopeless(me, m) && _threats.CanReach(me, m));

    /// <summary>
    /// How many monsters a hop would land her among when they are to be gone round or fought first; 0 when the hop is made. On
    /// her way to something they are judged by what they can do to her there (passing through, or standing there where the trip
    /// ends), not by their number.
    /// </summary>
    // Only those the fight from here takes on count as a pack to fight from here: those her skills hurt, not given up, and
    // in reach from where she stands as the fight itself judges it (ThreatTracker.InReach, AreaClearer's test). (Run2943
    // 21:17:57, the Tower Cellar: two Ghosts and two Dark Stalkers by the landing, 35 off but 79 steps round a wall; the
    // fight from here passed them all over as out of reach, they still counted, and she fought "them from here" four times
    // over with not a cast, then hopped among them all the same.) Those left out are gone round, as the immune ones are.
    private int PackAt(MapGrid grid, IReadOnlyList<Point> reach, int sight, int within, int most, bool ends)
    {
        var me = Player();
        var there = Enemies(me.Position, sight).Where(m => !InTheWall(m) && !_monsters.IsImmune(me, m) && !_blacklist.GivenUp(m.Id) && reach.Any(p => p.DistanceTo(m.Position) - Comes(me, m) <= within)
            && FightableFromHere(grid, me, m)).ToList();
        if (!PassingBy)
            return there.Count >= most ? there.Count : 0;
        // (Those that cannot be hurt hurt her all the same.)
        return there.Count > 0 && Engagement!.Landing(me, reach, Enemies(me.Position, sight), ends) is { IsDanger: true } threat
            ? Said(threat, there.Count) : 0;
    }

    // Whether the fight from where she stands reaches it: the same test the fight makes before it takes one on.
    private static bool FightableFromHere(MapGrid grid, MainPlayer me, Monster monster) =>
        ThreatTracker.InReach(grid, me.Position, monster.Position, RangedPositioning.MissileHalfWidth);

    private int Said(ThreatReport threat, int count)
    {
        // (Once for the same threat: its share of her life changes at every look.)
        var kind = string.Concat(threat.Reason.Where(c => !char.IsDigit(c)));
        if (kind != _lastThreat)
            Log($"The next landing is {(threat.Grade == ThreatGrade.Deadly ? "deadly" : "dangerous")} for her: {threat.Reason}.");
        _lastThreat = kind;
        return count;
    }

    private string? _lastThreat;

    // The level she is in is cleared of its monsters (levelling, a quest that asks for it), not crossed or searched.
    private bool Clearing => !_walkState.Travelling && (_fieldMode?.Clearing == true || _explorer.Value.ClearingAll);

    /// <summary>
    /// True when the monsters within reach are fought before the next hop: gold farming or a level cleared, at the spot
    /// itself (not on the way to it, <paramref name="travelling"/>), with one she can fight within reach.
    /// </summary>
    public static bool FightsBeforeHopping(bool clearing, bool travelling, bool fightableInReach) => clearing && !travelling && fightableInReach;

    /// <summary>The mana (percent) gold farming, or clearing a level, keeps for its fights: below it she walks instead of blinking.</summary>
    public const int FarmingManaKept = 50;

    /// <summary>True when the mana left is for fighting, not for travelling: gold farming or clearing a level with less than <see cref="FarmingManaKept"/>.</summary>
    public static bool KeepsManaToFight(bool clearing, int? manaPercent) => clearing && manaPercent < FarmingManaKept;

    /// <summary>True when a hop lands her where the trip ends, within a hop and a half of the target: she stays there.</summary>
    public static bool TripEnds(Point landing, Point target, int hop) => landing.DistanceTo(target) <= hop * 1.5;

    /// <summary>
    /// How near a landing the monsters are a pack to fight before the hop: 8 on the way past them, 16 where the trip ends.
    /// (The Chaos Sanctuary's steps, run 2669: "round the 26 monsters in sight", landed 12 from fifteen of them, and that was
    /// where she was going: cursed, 39% life and out of the game 3 s later.)
    /// </summary>
    public static int PackWithin(bool tripEnds) => tripEnds ? 16 : 8;

    // Act IV's trapped souls: in the walls, they come after nobody (the monsters she cannot hurt that walk do, and count where she lands).
    private static bool InTheWall(Monster monster) => monster.Class is MonsterId.TrappedSoul or MonsterId.TrappedSoul2;

    // The ways round packs looked for on one walk at most (each search takes up to 0.3 s).
    private const int MostRoundPacks = 8;

    // (Stage 50: the blink to hop with now: the first she can use, else the first.)
    private CastBlinkMobility Hopper() =>
        _blinks.Count == 1 ? _blinks[0] : _blinks.FirstOrDefault(b => b.CanUse(new MoveContext(Player()))) ?? _blinks[0];

    /// <summary>The walk in progress (the innermost, when one is made inside another); null when she is not walking.</summary>
    public WalkSession? Current { get; private set; }

    /// <summary>Where <see cref="WalkToAsync"/> is taking her now; null when she is not on her way anywhere.</summary>
    public Point? WalkingTo => Current?.Target;

    /// <summary>
    /// True when she was hit on the way (life down, an enemy close): the walk fights back at its next step. Cleared then,
    /// and at the start of a walk that is not made inside another.
    /// </summary>
    public bool HitWhileWalking { get; set; }

    /// <summary>What the dangerous ground near her costs a path, as <see cref="Combat.HazardService.Costs"/> gives it; null: not looked at.</summary>
    public Func<MainPlayer, GroundCosts?>? Costs { get; init; }

    /// <summary>Notes that she was hit on the way: the walk fights back after this step.</summary>
    public void NoteHitWhileWalking() => HitWhileWalking = true;

    /// <summary>Walks along a path to <paramref name="target"/>, a few subtiles at a time, fighting on the way when asked.</summary>
    /// <param name="grid">The level's walkable grid.</param>
    /// <param name="target">Where to.</param>
    /// <param name="arriveWithin">How near counts as there.</param>
    /// <param name="fight">Whether to fight on the way (and run the chores); false on a retreat.</param>
    /// <param name="until">Ends the walk early when it holds.</param>
    /// <param name="what">What is there, by name, for the panel (else what stands at the spot).</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task WalkToAsync(MapGrid grid, Point target, int arriveWithin, bool fight, Func<bool>? until = null, string? what = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(grid);
        // (The overlay draws the way while she is on it: teleporting, she never walked a path, and the gold markers
        // were never set; the violet hops went out 3 s after the last, at each fight or pick-up on the way.)
        var outer = Current;
        // A hit noted on an earlier walk is not this one's to answer: set while teleporting (that walk never fights) or
        // on the last step before a walk ended, it stayed, and the next game's first walk in town "fought back" at full
        // life (run2254: hit in the Pit at 02:41:19, left the game, "Hit while walking (life 100%)" in the Rogue
        // Encampment at 02:42:38). A walk inside a walk (a pick-up on the way) keeps the outer walk's.
        if (outer is null)
            HitWhileWalking = false;
        var session = new WalkSession(target, what ?? _spots.Describe(target), outer);
        Current = session;
        var step = _reporter.Step;
        try
        {
            await _chores.RunAsync(ct => WalkRounds(grid, session, arriveWithin, fight, until, ct),
                until is null ? null : () => until() ? "what the walk was for came about" : null, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Current = outer;
            // In town the walk is part of something (the gold put in the stash): she does that again now she is there.
            if (grid.LevelAt(target)?.Id.IsTown() == true)
                Step = step;
        }
    }

    private MainPlayer Player() => _player.Player();

    private IEnumerable<Monster> Enemies(Point from, int range) => _monsters.Enemies(from, range);

    private string Step
    {
        set => _reporter.Step = value;
    }

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;


    private SlowTimer Timed(string what) => new(_clock.Time, _logger, what);

    private void Log(string line) => NavigationLog.Line(_logger, line);

    // How far along the path a travelling teleport goes (TeleportOptions.Hop).
    private int TeleportHop => _planner.Options.Hop;

    /// <summary>
    /// The next landing on the teleport path to the session's target (worked out again when she is not at one of
    /// its landings, or the target or level changed); null when there is none or it is close enough to walk.
    /// </summary>
    // (Was Bot.NextTeleport, Bot.Teleport.cs; its write of _walkPath is the session's.)
    private Point? NextTeleport(MapGrid grid, WalkSession session)
    {
        var next = _planner.NextTeleport(grid, session.Target, session.Path?.Count ?? 0, out var ahead);
        // What lies ahead is the teleport path now (monsters coming at her along it).
        if (ahead is not null)
            session.Path = ahead;
        return next;
    }

    /// <summary>
    /// The next landing when she can hop on at once from the one she stands on: on the teleport path she follows, no pack
    /// about it, not where the trip ends, her life looked at and the mana for it there; null when the walk's whole round is
    /// to be made first.
    /// </summary>
    // (The round, 0.2 s between two casts: the panels, the doors, the path on foot searched or joined, the route drawn, and
    // her and the monsters read a dozen times over. None of it changes from one landing to the next; this is done while
    // the cast before still ends.)
    private async Task<Point?> NextHopOnAsync(MapGrid grid, WalkSession session, CastBlinkMobility blink, bool fight, CancellationToken cancellationToken)
    {
        var me = Player();
        if (_explorer.Value.Exploring)
            _explorer.Value.NotePassing(me.Position);
        if (grid.LevelAt(me.Position) is null || me.Position.DistanceTo(session.Target) <= 2 * TeleportHop || _reader.ReadMenus().IsAnyPanelOpen
            || !TeleportTravel(me) || Hopper() != blink)
            return null;
        blink.NotePart("whether to hop on");
        if (NextTeleport(grid, session) is not { } next || TripEnds(next, session.Target, TeleportHop))
            return null;
        blink.NotePart("the next landing");
        if (fight && PackToPass(me, next, session.Target))
            return null;
        // (A pack there, in sight from here as the round looks: the round goes round it or fights it from here.)
        if (fight && PackAt(grid, [next], TeleportHop + (Clearing ? 20 : 12), PackWithin(Clearing && !Passing), Clearing ? 2 : 4, ends: false) > 0)
            return null;
        // (What the check saw, for a hop that lands among them all the same: the Ruined Temple, 17 December 2026, 16:49:57,
        // the second hop onto eight round a vampire's meteor, no pack found before it.)
        if (fight)
            Log($"Hopping on to {next}: {Enemies(me.Position, TeleportHop + (Clearing ? 20 : 12)).Count()} enemies known in sight of her, {Enemies(next, PackWithin(Clearing && !Passing)).Count()} within {PackWithin(Clearing && !Passing)} of the landing, {Enemies(next, 12).Count()} within 12.");
        // (After champions and chests each landing is looked round at: what is worth a stop shows there.)
        if (Engagement is { Purpose: FieldPurpose.Prizes })
            return null;
        blink.NotePart("the landing looked at");
        if (_rest?.Value is { } rest)
        {
            await rest.CheckAsync(cancellationToken).ConfigureAwait(false);
            blink.NotePart("her life looked at");
            if (fight && await rest.RestBeforeHopAsync(blink.Skill, cancellationToken).ConfigureAwait(false))
            {
                blink.NotePart("a rest", stop: true);
                return null;
            }

            blink.NotePart("whether to rest");
        }

        return next;
    }

    // The walk's rounds as a routine (docs/architecture/supervisor.md 7.4): a mark at the head of each, where the RoutineRunner asks
    // whether the walk ends early (its until). A round is a look round, the path, and a hop or a few steps.
    private async IAsyncEnumerable<RoutineMark> WalkRounds(MapGrid grid, WalkSession session, int arriveWithin, bool fight, Func<bool>? until,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var target = session.Target;
        Step = session.Words;
        await _cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        _panels.ClosePanels();
        var near = 0;
        var fightThrough = 0;
        // Fights from here at a pack where the next hop lands that thinned it out not at all (monsters out of reach of
        // her bolts): three, then the hop is taken all the same.
        var packsAhead = 0;
        var roundPacks = 0;
        var refusal = ""; // (why she went on foot last, though she travels by hops)
        var lastPack = (Landing: default(Point), Count: int.MaxValue);
        // (The spots she teleported over a wall the map does not show from, the Flayer Jungle's 90 minutes of it: the
        // session's OverWalls, stage 31.)
        var hops = 0;
        var teleportMs = new StrongBox<double>(0.0);
        DateTime? hopsSince = null;
        // (Stage 50: the blink that hopped on this trip, whose line sums it up.)
        var hopper = _teleport;
        try
        {
            while (Player().Position.DistanceTo(target) > arriveWithin)
            {
                yield return new RoutineMark(session.Words);
                // (Stage 69, step 11: was ILegacyWalk.NotePassing's body in Bot.Walker.cs.)
                if (_explorer.Value.Exploring)
                    _explorer.Value.NotePassing(Player().Position);
                hopper?.NotePart("the round before it over");
                Step = $"{session.Words} (looking round)";
                // A click near an NPC can open their dialog, which then takes the clicks: close it.
                if (_reader.ReadMenus().IsAnyPanelOpen)
                    _panels.ClosePanels();

                // MoveTo counts 3 subtiles as there: closer than that, a few tries are enough (else this loops for ever).
                if (Player().Position.DistanceTo(target) <= 3 && ++near > 3)
                    yield break;

                // (With the mana to teleport, nothing on the way is fought: she hops past it; only a pack where a hop
                // lands is, below.)
                // (Stage 30: the fight on the way, the pick-up, the chests and shrines and the belt are the interjections,
                // run here in that order: OncomingThreat, Loot, ShrineAndChest, BeltRefill.)
                // (After champions and chests they run at each landing: an item, a chest and a leader are what she hops for.)
                if (fight && (!TeleportTravel(Player()) || Engagement is { Purpose: FieldPurpose.Prizes }))
                {
                    using var aside = hopper?.Aside("pick-ups, chests and fights on the way");
                    // (Their marks are the walk's: the tree shows the errand under the walk.)
                    await foreach (var mark in _interjections.Run(new InterjectionContext(this, session, () => _walkState.Travelling && TeleportTravel(Player())))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                        yield return mark;
                }

                hopper?.NotePart("looking round");
                // A click can take a portal or stairs on the way (a town portal left standing): the walk is over.
                if (grid.LevelAt(Player().Position) is null)
                    yield break;
                Step = $"{session.Words} (finding the path)";

                // Doors in sight count as passable (the map holds a closed door as solid; it is opened on the way).
                foreach (var door in _reader.ReadObjects().Where(o => o.IsDoor))
                {
                    // A door that would not open (the game never takes a click on it: one in Andariel's level) is a wall.
                    if (_doors.IsStuck(Player().Area, door.Position) && door.Mode != 2)
                        grid.Block(door.Position, radius: 2);
                    else
                        grid.Open(door.Position, radius: 2);
                }

                // What burns or poisons the ground now (the grid was given at the walk's start), for every search of this round.
                if (Costs is { } costs)
                    grid = grid.With(costs(Player()));

                // Not fighting (a retreat): keep away from the monsters where the map leaves room.
                var dangers = fight ? [] : Enemies(Player().Position, 40).Select(m => m.Position).ToList();
                IReadOnlyList<Point>? found = null;
                // The last path while she is still on it (within 2 of one of its next 15 points), for 1.5 s: each step
                // searched it again (0.1 to 0.2 s, standing).
                var at = Player().Position;
                if (dangers.Count == 0 && session.LastPath is { } lastPath && Now() - session.LastPathAt < TimeSpan.FromSeconds(1.5)
                    && lastPath.Take(15).Select((p, i) => (p, i)).Where(t => t.p.DistanceTo(at) <= 2).Select(t => t.i).DefaultIfEmpty(-1).Max() is var on and >= 0)
                    found = lastPath.Skip(on).ToList();
                // Teleporting, she lands off that path: the short way back onto it and on along it, not the whole level
                // searched at each hop (0.1 to 0.3 s in the River of Flame, standing), when it is under 10 s old.
                if (found is null && dangers.Count == 0 && TeleportTravel(Player()) && session.LastPath is { } travelled
                    && Now() - session.LastPathAt < TimeSpan.FromSeconds(10) && BackOnto(grid, at, travelled) is { } joined)
                    session.LastPath = found = joined;
                if (found is null)
                {
                    using (Timed($"finding the path to {target}"))
                        found = await _clock.BesideTheFlowAsync(grid, g => dangers.Count > 0 ? g.FindPath(at, target, p => Danger(p, dangers)) : g.With(null).FindPath(at, target), cancellationToken).ConfigureAwait(false);
                    (session.LastPath, session.LastPathAt, session.Weighed, session.Round) = (found, Now(), 0, null);
                    hopper?.NotePart("the path looked for");
                }
                hopper?.NotePart("the path followed");
                session.Path = found;
                // No walk from where she stands, but she teleports: a landing she reached by a hop over a wall, on floor
                // no walk leads out of, is left the same way. (Run 2928-2931: the Tower Cellar's first level, a hop round
                // a Devilkin pack onto a ledge 40 from the stairs; "no path", home by portal and back, ten times a run,
                // until the bot stopped, run after run.)
                if (found is null && TeleportTravel(Player()) && Hopper() is { CanCrossHiddenWalls: true } over
                    && NextTeleport(grid, session) is { } off)
                {
                    hopper = over;
                    if (await over.TimedHopAsync(off, teleportMs, raw: true, cancellationToken).ConfigureAwait(false))
                    {
                        Log($"No walk from {at} to {target}: on by teleport, to {off}.");
                        session.Failures = 0;
                        EndToAndFro(session, ++hops, refusal);
                        continue;
                    }

                    _planner.RejectLanding(Player().Area, off);
                }

                var path = found ?? throw new NavigationStuckException($"No path from {Player().Position} to {target}.");
                // On foot, round what burns on the way where that is worth it (the teleport path weighs its landings itself).
                if (!TeleportTravel(Player()))
                    path = RoundHazards(grid, session, path);
                _walk.ShowRoute(path);
                session.OnFoot(path.Count);
                // An unwalkable target (in a wall, past the stairs) gets a path to the nearest walkable subtile: when that
                // ends where the character stands, it is as close as it gets (else this loops for ever, never "stuck").
                if (path[^1].DistanceTo(Player().Position) <= 3)
                    yield break;
                // Monsters standing on the way ahead: round them when there is a way not much longer; with none (a corridor
                // or doorway full of them), fighting at once instead of walking into them until the moves fail (seconds).
                (int Count, IReadOnlyList<Point>? Around)? walled;
                using (Timed("monsters on the way"))
                    walled = fight && !TeleportTravel(Player()) && fightThrough < 3 && Enemies(Player().Position, 30).Any() ? MonstersOnWay(grid, path, target) : null;
                if (walled is { } blocked)
                {
                    if (blocked.Around is { } around)
                    {
                        path = around;
                    }
                    else
                    {
                        fightThrough++;
                        Log($"The way to {target} is walled off by {blocked.Count} monsters: fighting through.");
                        await _fight.Value.FightNearbyAsync(12, PassingBy ? static _ => true : null, cancellationToken: cancellationToken).ConfigureAwait(false);
                        continue;
                    }
                }

                // Travelling with Teleport and the mana for it: hops along the path past the packs (walking, every pack on the
                // way was fought, and those of the Outer Steppes and the Plains of Despair sent her to town every try).
                Step = $"{session.Words} (teleporting)";
                // Her life looked at before every hop, as at every step on foot. (The walk on foot and the fights looked, the
                // hops never: in the Plains of Despair three Burning Souls took her from 100% to nothing in 5 s of hops, with
                // not a potion drunk and the game not left.)
                if (_rest?.Value is { } check && TeleportTravel(Player()))
                {
                    hopper?.NotePart("the path shown");
                    await check.CheckAsync(cancellationToken).ConfigureAwait(false);
                    hopper?.NotePart("her life looked at");
                }

                if (fight && path.Count > 8 && roundPacks < MostRoundPacks && LaidRoundPack(grid, session))
                {
                    roundPacks++;
                    hopper?.NotePart("a way round a pack");
                    continue;
                }

                // A pack where the next hop lands: fought from here, not teleported into (in Nightmare's Tower Cellar
                // she landed among the Countess's Dark Stalkers, and died from 89% in 3 s).
                // Where the hop really lands: the teleport path's next landing (over walls and water), not the walking
                // path's, which can lie elsewhere; she hopped into twenty Flayers the walking path did not pass. And on
                // every hop, not the first three of a trip only: after three packs fought, the 31-hop trip through
                // the Flayer Jungle checked none, and she landed in a pack (51% to 26% in two seconds).
                // (Stage 50: a blink that crosses no wall (Blade Warp) hops along the walking path, not the teleport path.)
                if (fight && TeleportTravel(Player()) && path.Count > 8
                    && (Hopper().CanCrossHiddenWalls && NextTeleport(grid, session) is { } next ? [next] : path.Skip(6).Take(TeleportHop).ToList()) is var reach
                    // (Clearing a level, every landing is a place she fights at: two about it are shot from here. The Chaos
                    // Sanctuary, run 2670: her first hop in it landed within 8 of a unique Oblivion Knight and his three.)
                    // (Only passing through, what she lands beside on the way is left behind by the next hop, not fought.)
                    // (Where the trip ends she stands among those about it, not hops past them: there the pack counts from
                    // further off, below, and is fought from here.)
                    && (Clearing && !Passing || TripEnds(reach[^1], target, TeleportHop)) is var ends && (ends ? TeleportHop + 20 : TeleportHop + 12) is var sight
                    && PackAt(grid, reach, sight, PackWithin(ends), Clearing ? 2 : 4, ends) is var waiting and > 0
                    && (packsAhead < 3 || reach[^1] != lastPack.Landing))
                {
                    // Round them, when there is a way of few more hops with no landing near a monster in sight: a pack is
                    // hopped past, not fought through. (In the Plains of Despair she fought from where she stood, between
                    // three packs, and died there three times in two hours.)
                    // (Clearing too, round those none of her attacks hurts: they count where she lands, and are not fought.)
                    if ((!ends || Enemies(Player().Position, sight).Any(m => (_monsters.IsImmune(Player(), m) || !FightableFromHere(grid, Player(), m)) && reach.Any(p => p.DistanceTo(m.Position) <= PackWithin(ends)))) && Hopper().CanCrossHiddenWalls && roundPacks < MostRoundPacks
                        && _planner.RouteRound(grid, target, Enemies(Player().Position, 60).Select(m => m.Position).ToList()))
                    {
                        roundPacks++;
                        hopper?.NotePart("a way round a pack");
                        continue;
                    }

                    // (The same landing, no fewer there after a fight: one that does nothing; three, and on.)
                    packsAhead = reach[^1] == lastPack.Landing && waiting >= lastPack.Count ? packsAhead + 1 : 0;
                    lastPack = (reach[^1], waiting);
                    // A Meteor into them first, at the pack's middle where the hop lands (they burn before she is there).
                    var hopEnd = reach[^1];
                    var there = Enemies(hopEnd, 8).Where(m => !_monsters.IsImmune(Player(), m)).ToList();
                    var middle = there.Count > 0
                        ? new Point((int)Math.Round(there.Average(m => m.Position.X)), (int)Math.Round(there.Average(m => m.Position.Y)))
                        : hopEnd;
                    var meteor = middle.DistanceTo(Player().Position) <= 25 && (await _packs.Value.OpenOnPackAsync(Player(), middle, cancellationToken: cancellationToken).ConfigureAwait(false));
                    Log($"{waiting} monsters where the next teleport lands: {(meteor ? $"a Meteor at {middle}, then " : "")}fighting them from here first.");
                    // (On her way to something: only until those left there are no danger any more.)
                    await _fight.Value.FightNearbyAsync(sight, PassingBy ? _ => PackAt(grid, reach, sight, PackWithin(ends), 4, ends) > 0 : null, cancellationToken: cancellationToken).ConfigureAwait(false);
                    hopper?.NotePart("a fight", stop: true);
                    // (Why the same landing is still held as a pack after the fight: run2941 18:55:58, four rounds of it.)
                    if (PackAt(grid, reach, sight, PackWithin(ends), Clearing ? 2 : 4, ends) is var still and > 0 && still >= waiting)
                        Log($"Still {still} at the landing after the fight: {string.Join(", ", Enemies(Player().Position, sight).Where(m => reach.Any(p => p.DistanceTo(m.Position) <= PackWithin(ends))).Select(m => $"{m.Class} {m.Id.Value} ({Player().Position.DistanceTo(m.Position):0} off, life {m.LifePercent}%{(_blacklist.Hopeless(Player(), m) ? ", hopeless" : "")}{(InTheWall(m) ? ", in the wall" : "")}{(FightableFromHere(grid, Player(), m) ? "" : ", out of reach from here")})"))}.");
                    continue;
                }

                // Never hopped into a landing she could not hop out of again, nor on at low life: filled up here, while
                // nothing is near. (Five hops to the Plains of Despair and three in it left 21% mana among three packs.)
                if (fight && path.Count > TeleportHop && TeleportTravel(Player()) && _rest?.Value is { } rest)
                {
                    hopper?.NotePart("the landing looked at");
                    Step = $"{session.Words} (filling up before the next hop)";
                    if (await rest.RestBeforeHopAsync(Hopper().Skill, cancellationToken).ConfigureAwait(false))
                    {
                        hopper?.NotePart("a rest", stop: true);
                        continue;
                    }

                    hopper?.NotePart("whether to rest");
                    Step = $"{session.Words} (teleporting)";
                }

                // Along the teleport path first (over walls, water and the void: the hops a cast reaches); a hop that
                // fails leaves that landing out, and the hop along the walking path is tried.
                // (Stage 50: with the blink she can use now; one that crosses no wall (Blade Warp) skips the teleport path.)
                CastBlinkMobility? blink = null;
                if (TeleportTravel(Player()) && (blink = Hopper()).CanCrossHiddenWalls && path.Count > 8 && NextTeleport(grid, session) is { } landing)
                {
                    // Up to a monster she comes to fight (arrived within 15 or more of it): short of it, never onto it, the
                    // hop that would land within half of that. (Twice in a night the last hop put her at Izual's feet, and
                    // his blows and cold kept every cast of hers from going off: out at 37% and at 32% within 3 s.)
                    if (fight && arriveWithin >= 15 && landing.DistanceTo(target) < arriveWithin / 2
                        && _planner.LandingShortOf(grid, Player().Position, target, arriveWithin * 3 / 4, arriveWithin,
                            Enemies(target, 40).Select(m => m.Position).ToList()) is { } shortOf)
                        landing = shortOf;
                    hopper = blink;
                    if (await blink.TimedHopAsync(landing, teleportMs, raw: true, cancellationToken).ConfigureAwait(false))
                    {
                        session.Hopped(path.Count);
                        session.Failures = 0;
                        hops++;
                        hopsSince ??= Now();
                        EndToAndFro(session, hops, refusal);
                        // On along the same teleport path without the round above, as long as nothing asks for it.
                        Point? refused = null;
                        while (refused is null && until?.Invoke() != true
                            && await NextHopOnAsync(grid, session, blink, fight, cancellationToken).ConfigureAwait(false) is { } further)
                        {
                            if (await blink.TimedHopAsync(further, teleportMs, raw: true, cancellationToken).ConfigureAwait(false))
                                EndToAndFro(session, ++hops, refusal);
                            else
                                refused = further;
                        }

                        if (refused is null)
                            continue;
                        landing = refused.Value;
                    }

                    _planner.RejectLanding(Player().Area, landing);
                    Log($"The teleport to {landing} did not move her: that landing is left out of the teleport path.");
                }

                if (TeleportTravel(Player()) && path.Count > 12
                    && path.Take(Math.Min(TeleportHop, path.Count)).Skip(6).Where(grid.IsWalkable).LastOrDefault() is { } hop && hop != default
                    && (hopper = blink ??= Hopper()) is not null
                    && (await hopper.TimedHopAsync(hop, teleportMs, cancellationToken: cancellationToken).ConfigureAwait(false) || (path.Take(Math.Min(TeleportHop / 2 + 3, path.Count)).Skip(5).Where(grid.IsWalkable).LastOrDefault() is { } nearer
                    && nearer != default && await hopper.TimedHopAsync(nearer, teleportMs, cancellationToken: cancellationToken).ConfigureAwait(false))))
                {
                    session.Failures = 0;
                    hops++;
                    hopsSince ??= Now();
                    EndToAndFro(session, hops, refusal);
                    continue;
                }

                var step = path[Math.Min(WalkMobility.StepLength, path.Count - 1)];
                using (Timed("a door on the way"))
                    await _doors.OpenInWayAsync(path, cancellationToken).ConfigureAwait(false);
                hopper?.NotePart("a door on the way");
                Step = $"{session.Words}{(session.Round is { } round ? $", round {round}" : "")} (moving to {step}, {path.Count} steps left, at {Player().Position})";
                refusal = hops > 0 ? WhyOnFoot() : "";
                // (Its strides come through as safe points: a walk is stopped between two of them, not only between rounds.)
                var moved = new StrongBox<bool>();
                var strides = _walk.FollowPath(path, WalkMobility.StepLength, moved, fight && (!_walkState.Travelling || !TeleportTravel(Player())) ? _threats.MonsterToFight : null);
                await foreach (var stride in strides(cancellationToken).ConfigureAwait(false))
                    yield return stride;
                if (moved.Value)
                {
                    session.Failures = 0;
                    hopper?.NotePart("steps on foot");
                    EndToAndFro(session, hops, refusal);
                }
                else
                {
                    // (Stage 31: a closed door, a hidden wall, the mercenary, a side step, and at the tenth failed step
                    // giving up: the StuckChain's handlers, as the else-ifs here were.)
                    ++session.Failures;
                    await _stuck.ResolveAsync(new StuckContext(grid, session, path), cancellationToken).ConfigureAwait(false);
                    hopper?.NotePart("a step that failed");
                }
            }
        }
        finally
        {
            if (hops > 0 && hopsSince is not null)
            {
                // (Stage 28: the line and the telemetry are the TeleportMobility's; stage 50: the blink's that hopped.)
                hopper.EndTrip(target, hops, teleportMs.Value);
            }
        }
    }

    // After a move that got her on: two there and two back over the same ground is told at once, and why she went on foot in
    // between, and the rest of the way is walked; on foot already, there is no way on from here.
    private void EndToAndFro(WalkSession session, int hops, string why)
    {
        if (!session.ToAndFro.Moved(Player().Position))
            return;
        var told = $"{session.ToAndFro} on the way to {session.Target}";
        if (session.KeepsToFoot || hops == 0)
        {
            Log($"{told}, on foot.");
            if (!_walkState.Retreating)
                throw new NavigationStuckException($"{told}.");
            return;
        }

        Log($"{told}: hopping on was refused ({(why.Length > 0 ? why : "no landing on from there")}); the rest of this way is walked.");
        session.KeepsToFoot = true;
    }

    // Why she goes on foot now, for EndToAndFro's line; empty when she could hop.
    private string WhyOnFoot()
    {
        var me = Player();
        if (Hops(me))
            return "";
        return Enemies(me.Position, ThreatTracker.FightRange).FirstOrDefault(m => Engagement?.IsWanted(m) != false && !_monsters.IsImmune(me, m) && !_blacklist.GivenUp(m.Id)) is { } held
            ? $"{held.Class} {held.Id.Value} {me.Position.DistanceTo(held.Position):F0} away is to be fought first"
            : $"{me.ManaPercent}% mana";
    }

    // The path looked at again when a hazard fell on what is left of it since it was last weighed, else kept as it is.
    private IReadOnlyList<Point> RoundHazards(MapGrid grid, WalkSession session, IReadOnlyList<Point> path)
    {
        var now = grid.Costs?.Sum(path.Skip(1)) ?? 0;
        if (now <= session.Weighed + 0.5f)
            return path;
        HazardDetour way;
        using (Timed("the way round what burns"))
            way = HazardDetour.Of(grid, path);
        if (way.What is not { } what)
            return path;
        var takes = $"would take some {Math.Max(1, way.Cost * 100 / HazardPrice.StepsPerLife):F0}% of her life";
        if (way.IsRound)
            Log($"Round {what}: {way.StepsMore} steps more; through it {takes}.");
        else if (way.Cost >= WorthALine)
            Log($"Through {what}: it {takes}, less than the way round is worth.");
        session.Round = way.IsRound ? what : null;
        (session.LastPath, session.Weighed) = (way.Path, grid.Costs!.Sum(way.Path.Skip(1)));
        return way.Path;
    }

    // (A crossing cheaper than this, some 2% of her life, is not worth a line.)
    private const float WorthALine = 3;

    // How much a subtile near monsters costs on a retreat: up to 60 for one next to a monster, nothing from 15 away.
    // The monsters on the next 25 steps of the path (within 2 of it), and a way round them (each subtile within 2 of one
    // made very dear) when one exists that is at most 40 steps longer and keeps off them; null when none is on the way.
    private (int Count, IReadOnlyList<Point>? Around)? MonstersOnWay(MapGrid grid, IReadOnlyList<Point> path, Point target)
    {
        var me = Player().Position;
        var monsters = Enemies(me, 30).Select(m => m.Position).ToList();
        return MonstersOnWay(grid, me, monsters, path, target);
    }
}
