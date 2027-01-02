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

// Stage 30 of the architecture's migration: the SampleBot's Bot.WalkTo and WalkToCore (Bot.Walk.cs), with the danger cost of a
// retreat (Danger), the way round monsters on the way (MonstersOnWay), the path kept while the character is still on it and the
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
// awaited, a token passed down; the trip's time in casts is a TripCastTime the hops add to (an async method takes no ref).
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
/// the interjections at each step when fighting, and getting round what blocks them.
/// </summary>
public sealed partial class Walker : IWalker
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly HeartbeatPlayer _player;

    private readonly MonsterQueries _monsters;
    private readonly PanelCloser _panels;
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly IActivityReporter _reporter;
    private readonly TeleportPlanner _planner;
    private readonly CastBlinkMobility _teleport;
    // (Stage 50 of the architecture's migration: the blinks the walk hops with, the first the character can use: Teleport, else the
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
    private readonly Wolverine.IMessageBus _bus;
    private readonly Lazy<IPackOpener> _packs;
    private readonly Survival.FieldMode? _fieldMode;
    private readonly Lazy<Survival.IHopRest>? _rest;

    /// <summary>A walker that moves through <paramref name="walk"/> and <paramref name="teleport"/>.</summary>
    /// <param name="player">Them, read afresh at a safe point.</param>
    /// <param name="monsters">The enemies near them.</param>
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
    /// The blinks the walk hops with, the first the character can use (stage 50: Teleport, then Blade Warp); none: <paramref name="teleport"/> alone.
    /// </param>
    public Walker(HeartbeatPlayer player, MonsterQueries monsters, PanelCloser panels, GameReader reader, IGameClock clock, IActivityReporter reporter,
        TeleportPlanner planner, CastBlinkMobility teleport, WalkMobility walk, InterjectionRunner interjections, DoorService doors,
        StuckChain stuck, WalkerRoles roles, ILogger<Walker>? logger = null, IReadOnlyList<CastBlinkMobility>? blinks = null)
    {
        ArgumentNullException.ThrowIfNull(roles);
        (_spots, _cursor, _explorer, _walkState, _movement, _blacklist, _threats, _bus, _packs) =
            (roles.Spots, roles.Cursor, roles.Explorer, roles.WalkState, roles.Movement, roles.Blacklist, roles.Threats, roles.Bus, roles.Packs);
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
    // (Stage 41 of the architecture's migration: the movement's Can(Blink), Teleport's CanUse: out of town with the mana for a cast.)
    // (Stage 69, step 11: was Bot.TeleportTravel, Bot.Teleport.cs, which the walk asked through ILegacyWalk; the retreat
    // is the walk state's, the movement the IMovement given.)
    /// <summary>True when the character travels by teleport now: Teleport and the mana for it, not retreating, not in a town.</summary>
    /// <param name="me">Them, as just read.</param>
    public bool TeleportTravel(MainPlayer me) => Current?.KeepsToFoot != true && Hops(me);

    private bool Hops(MainPlayer me) => Engagement is { Purpose: FieldPurpose.Prizes } ? HopsAfterPrizes(me) :
        // (As long as there is the mana for a cast: low mana is no reason to walk; it comes back on its own, no potion
        // drunk for teleporting.)
        // (Gold farming keeps half of their mana for the fights: there every potion is paid for out of what is earned, and a
        // blink past the monsters earns nothing. Eight hops to the first room of Tal Rasha's Tomb left them one Meteor.)
        !_walkState.Retreating && !KeepsManaToFight((_fieldMode?.NoPotions == true || FightsItsWay) && Current?.Crossing != true, me.ManaPercent, HopDear(me))
        && !(Current is { } on && EndsOnFoot(HopDear(me), _fieldMode?.NoPotions == true, me.Position, on.Target, TeleportHop)) && _movement.Value.Can(MobilityKind.Blink, new MoveContext(me))
        // (Clearing a farming spot, what is within reach is fought, not hopped past: its gold and items are what the character came
        // for. Run 2627, the Sewers: seven hops and two chests among five Burning Dead with not a shot fired, 100% life to
        // 18% in 5 s.)
        // (A level cleared for its monsters the same: levelling and the quests that clear one. Run 2658, 04:24, levelling in
        // Travincal: 58 rooms in 80 s, hopping past everything, 2 kills, every mana potion gone; "driven out" at 4% mana.)
        && !FightsBeforeHopping(_fieldMode?.NoPotions == true || FightsItsWay, _walkState.Travelling, Enemies(me.Position, ThreatTracker.FightRange)
            .Any(m => !_monsters.IsImmune(me, m) && !_blacklist.GivenUp(m.Id) && !_blacklist.Hopeless(me, m) && _threats.CanReach(me, m)));

    // A hop is dear for the character, and none of a way over a wall or the lava, which is hopped to its end.
    private bool HopDear(MainPlayer me) => Current?.Crossing != true && HopIsDear?.Invoke(me, Hopper().Skill) == true;

    // The ways round packs looked for on one walk at most (each search takes up to 0.3 s).
    private const int MostRoundPacks = 8;
    // How far ahead bones across the way are looked for.
    internal const int BonesAhead = 40;

    // (Stage 50: the blink to hop with now: the first the character can use, else the first.)
    private CastBlinkMobility Hopper() =>
        _blinks.Count == 1 ? _blinks[0] : _blinks.FirstOrDefault(b => b.CanUse(new MoveContext(Player()))) ?? _blinks[0];

    /// <summary>Leap, taken on the way where leaping is quicker than walking (null: always walked).</summary>
    public LeapMobility? Leap { get; init; }

    /// <summary>What cannot be hurt where a trip ends led off it before the last hop (null: landed among).</summary>
    public Lazy<Combat.LeadOff>? LeadOff { get; init; }

    /// <summary>The walk in progress (the innermost, when one is made inside another); null when the character is not walking.</summary>
    public WalkSession? Current { get; private set; }

    /// <summary>Where <see cref="WalkToAsync"/> is taking them now; null when the character is not on their way anywhere.</summary>
    public Point? WalkingTo => Current?.Target;

    /// <summary>
    /// True when the character was hit on the way (life down, an enemy close): the walk fights back at its next step. Cleared then,
    /// and at the start of a walk that is not made inside another.
    /// </summary>
    public bool HitWhileWalking { get; set; }

    /// <summary>Whether a hop is dear for the character (<see cref="Combat.SkillMana.IsDearHop"/>): from a nearly full orb only then. Null: never.</summary>
    public Func<MainPlayer, SkillId, bool>? HopIsDear { get; init; }

    /// <summary>Why the character goes to town for their dead mercenary when the only way on is held by what none of their skills hurts (<c>MercenaryService.BringBackForTheWay</c>); null: never.</summary>
    public Func<string?>? BringBack { get; init; }

    /// <summary>The barricades seen in this game, which every walk's way counts.</summary>
    public NavigationMemory Memory { get; init; } = new();

    /// <summary>What the dangerous ground near them costs a path, as <see cref="Combat.HazardService.Costs"/> gives it; null: not looked at.</summary>
    public Func<MainPlayer, GroundCosts?>? Costs { get; init; }

    /// <summary>Notes that the character was hit on the way: the walk fights back after this step.</summary>
    public void NoteHitWhileWalking() => HitWhileWalking = true;

    /// <summary>Walks along a path to <paramref name="target"/>, a few subtiles at a time, fighting on the way when asked.</summary>
    /// <param name="grid">The level's walkable grid.</param>
    /// <param name="target">Where to.</param>
    /// <param name="arriveWithin">How near counts as there.</param>
    /// <param name="fight">Whether to fight on the way (and run the chores); false on a retreat.</param>
    /// <param name="until">Ends the walk early when it holds.</param>
    /// <param name="what">What is there, by name, for the panel (else what stands at the spot).</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public Task WalkToAsync(MapGrid grid, Point target, int arriveWithin, bool fight, Func<bool>? until = null, string? what = null,
        CancellationToken cancellationToken = default) =>
        // (The until both inside the rounds, as ever, and as the run's reason to end at a mark.)
        Steps.RunAsync(ct => WalkCore(grid ?? throw new ArgumentNullException(nameof(grid)), target, arriveWithin, fight, until, what, ct),
            until is null ? null : () => until() ? "what the walk was for came about" : null, cancellationToken);

    private async Task WalkCore(MapGrid grid, Point target, int arriveWithin, bool fight, Func<bool>? until, string? what,
        CancellationToken cancellationToken)
    {
        // (The overlay draws the way while the character is on it: teleporting, the character never walked a path, and the gold markers
        // were never set; the violet hops went out 3 s after the last, at each fight or pick-up on the way.)
        var outer = Current;
        // A hit noted on an earlier walk is not this one's to answer: set while teleporting (that walk never fights) or
        // on the last step before a walk ended, it stayed, and the next game's first walk in town "fought back" at full
        // life (run2254: hit in the Pit at 02:41:19, left the game, "Hit while walking (life 100%)" in the Rogue
        // Encampment at 02:42:38). A walk inside a walk (a pick-up on the way) keeps the outer walk's.
        if (outer is null)
            HitWhileWalking = false;
        var session = new WalkSession(target, what ?? _spots.Describe(target), outer);
        if (!fight && outer is null)
        {
            session.GoesOnFrom(Memory.PastMonsters);
            Memory.PastMonsters = session;
        }

        Current = session;
        var step = _reporter.Step;
        try
        {
            await WalkRounds(grid, session, arriveWithin, fight, until, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Current = outer;
            // In town the walk is part of something (the gold put in the stash): the character does that again now the character is there.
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
    /// The next landing on the teleport path to the session's target (worked out again when the character is not at one of
    /// its landings, or the target or level changed); null when there is none or it is close enough to walk.
    /// </summary>
    // (Was Bot.NextTeleport, Bot.Teleport.cs; its write of _walkPath is the session's.)
    private Point? NextTeleport(MapGrid grid, WalkSession session)
    {
        var next = _planner.NextTeleport(grid, session.Target, session.Path?.Count ?? 0, out var ahead);
        // What lies ahead is the teleport path now (monsters coming at them along it).
        if (ahead is not null)
            session.Path = ahead;
        return next;
    }

    /// <summary>
    /// The next landing when the character can hop on at once from the one the character stands on: on the teleport path the character follows, no pack
    /// about it, not where the trip ends, their life looked at and the mana for it there; null when the walk's whole round is
    /// to be made first.
    /// </summary>
    // (The round, 0.2 s between two casts: the panels, the doors, the path on foot searched or joined, the route drawn, and
    // them and the monsters read a dozen times over. None of it changes from one landing to the next; this is done while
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
        if (fight && PackAt(grid, [next], TeleportHop + (Clearing ? 20 : 12), PackWithin(FightsItsWay), PackStoppedFor(ends: false), ends: false) > 0)
            return null;
        // (What the check saw, for a hop that lands among them all the same: the Ruined Temple, 17 December 2026, 16:49:57,
        // the second hop onto eight round a vampire's meteor, no pack found before it.)
        if (fight)
            Log($"Hopping on to {next}: {Enemies(me.Position, TeleportHop + (Clearing ? 20 : 12)).Count()} enemies known in sight of them, {Enemies(next, PackWithin(FightsItsWay)).Count()} within {PackWithin(FightsItsWay)} of the landing, {Enemies(next, 12).Count()} within 12.");
        // (After champions and chests each landing is looked round at: what is worth a stop shows there.)
        if (Engagement is { Purpose: FieldPurpose.Prizes })
            return null;
        blink.NotePart("the landing looked at");
        if (_rest?.Value is { } rest)
        {
            await rest.CheckAsync(cancellationToken).ConfigureAwait(false);
            blink.NotePart("their life looked at");
            // (Where steps on foot would do instead of a rest, they are the round's.)
            if (fight && await rest.RestBeforeHopAsync(blink.Skill, static _ => Task.FromResult(true), cancellationToken).ConfigureAwait(false))
            {
                blink.NotePart("a rest", stop: true);
                return null;
            }

            blink.NotePart("whether to rest");
        }

        return next;
    }

    // Across by the first pad of the way there (TeleportPads.Route), else the reachable one nearest the target: walked to, stepped on
    // until the character is carried off. False when the level has none the character can reach and has not used on this walk.
    private async Task<bool> CrossByPadAsync(MapGrid grid, WalkSession session, Point target, CancellationToken cancellationToken)
    {
        if (session.Crossings >= TeleportPads.MostCrossings || !grid.Levels.Any(l => l.Presets.Any(p => p.Kind == PresetKind.Object)))
            return false;
        var pads = TeleportPads.Of(grid, _reader.Database.Objects);
        if (pads.Count == 0)
            return false;
        var at = Player().Position;
        if (await _clock.BesideTheFlowAsync(grid, g => TeleportPads.Route(g, pads, at, target, session.PadsFailed)
                ?? TeleportPads.Choose(g, pads, at, target, session.PadsUsed), meanwhile: null, cancellationToken).ConfigureAwait(false)
            is not { } pad)
            return false;
        session.PadsUsed.Add(pad.At);
        session.Crossings++;
        Log($"No walk from {at} to {target}: across by the teleportation pad at {pad.At}.");
        await WalkToAsync(grid, pad.Approach, 1, fight: true, what: "the teleportation pad", cancellationToken: cancellationToken).ConfigureAwait(false);
        var unit = _reader.ReadObjects().Where(o => o.Class == pad.Kind).MinBy(o => o.Position.DistanceTo(pad.At));
        var before = Player().Position;
        bool Carried() => TeleportPads.Carried(grid, pad.At, before, Player().Position);
        await _bus.InvokeAsync<bool>(new Interaction.UseObject(pad.Kind, Carried, unit?.Id), cancellationToken).ConfigureAwait(false);
        Log(Carried() ? $"Carried by the pad from {before} to {Player().Position}." : $"The teleportation pad at {pad.At} did not carry them.");
        if (Carried())
            return true;
        session.PadsFailed.Add(pad.At);
        return session.Crossings < TeleportPads.MostCrossings;
    }

    // The walk's rounds (.claude/rules/flow-and-interrupts.md): a mark at the head of each, where the walk's run asks
    // whether the walk ends early (its until). A round is a look round, the path, and a hop or a few steps.
    private async Task WalkRounds(MapGrid grid, WalkSession session, int arriveWithin, bool fight, Func<bool>? until,
        CancellationToken cancellationToken)
    {
        var target = session.Target;
        await Steps.MarkAsync(session.Words, cancellationToken).ConfigureAwait(false);
        await _cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        _panels.ClosePanels();
        var near = 0;
        var (fightThrough, immunesMet) = (0, 0);
        Point? saidRound = null;
        // Fights from here at a pack where the next hop lands that thinned it out not at all (monsters out of reach of
        // their bolts): three, then the hop is taken all the same.
        var packsAhead = 0;
        var roundPacks = 0;
        var ledOff = false;
        var looksIn = 0;
        var refusal = ""; // (why the character went on foot last, though the character travels by hops)
        var lastPack = (Landing: default(Point), Count: int.MaxValue);
        // (The spots the character teleported over a wall the map does not show from, the Flayer Jungle's 90 minutes of it: the
        // session's OverWalls, stage 31.)
        var hops = 0;
        var teleportMs = new TripCastTime();
        DateTime? hopsSince = null;
        // (Stage 50: the blink that hopped on this trip, whose line sums it up.)
        var hopper = _teleport;
        try
        {
            while (Player().Position.DistanceTo(target) > arriveWithin)
            {
                await Steps.MarkAsync(session.Words, cancellationToken).ConfigureAwait(false);
                // (Stage 69, step 11: was ILegacyWalk.NotePassing's body in Bot.Walker.cs.)
                if (_explorer.Value.Exploring)
                    _explorer.Value.NotePassing(Player().Position);
                hopper?.NotePart("the round before it over");
                await Steps.MarkAsync($"{session.Words} (looking round)", cancellationToken).ConfigureAwait(false);
                // A click near an NPC can open their dialog, which then takes the clicks: close it.
                if (_reader.ReadMenus().IsAnyPanelOpen)
                    _panels.ClosePanels();

                // MoveTo counts 3 subtiles as there: closer than that, a few tries are enough (else this loops for ever).
                if (Player().Position.DistanceTo(target) <= 3 && ++near > 3)
                    return;

                // (With the mana to teleport, nothing on the way is fought: the character hops past it; only a pack where a hop
                // lands is, below.)
                // (Stage 30: the fight on the way, the pick-up, the chests and shrines and the belt are the interjections,
                // run here in that order: OncomingThreat, Loot, ShrineAndChest, BeltRefill.)
                // (After champions and chests they run at each landing: an item, a chest and a leader are what the character hops for.)
                if (fight && (!TeleportTravel(Player()) || Engagement is { Purpose: FieldPurpose.Prizes }))
                {
                    using var aside = hopper?.Aside("pick-ups, chests and fights on the way");
                    var before = Player().Position;
                    // (Their marks are the walk's: the tree shows the errand under the walk.)
                    await _interjections.RunAsync(new InterjectionContext(this, session, () => _walkState.Travelling && TeleportTravel(Player()))
                    {
                        RunOn = TeleportTravel(Player()) ? null : () => _walk.RunOn(target),
                    }, cancellationToken).ConfigureAwait(false);
                    session.ToAndFro.Errand(before, Player().Position);
                }

                hopper?.NotePart("looking round");
                // A click can take a portal or stairs on the way (a town portal left standing): the walk is over.
                if (grid.LevelAt(Player().Position) is null)
                    return;
                await Steps.MarkAsync($"{session.Words} (finding the path)", cancellationToken).ConfigureAwait(false);

                if (!TeleportTravel(Player()))
                    _walk.RunOn(target);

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
                // (One that stuns counts twice there; to a fight as well, on foot, the way keeps some steps off it.)
                var seenNow = Enemies(Player().Position, MetOnWay.Reads).ToList();
                var about = session.Met.Look(Player().Position, seenNow);
                var dangers = fight ? [] : about.SelectMany(m => Enumerable.Repeat(m.Position, _monsters.Stuns(m) ? 2 : 1)).ToList();
                var shooters = fight ? [] : about.Where(m => _monsters.ShootsHard(Player(), m)).Select(m => m.Position).ToList();
                var stunners = fight && !TeleportTravel(Player()) ? about.Where(_monsters.Stuns).Select(m => m.Position).ToList() : [];
                // (A barricade's gate or wall across the way: round by the next gap, unless that is much longer than breaking it.)
                // (Its walls too: 3.6 s pressed against one two steps off, archers about; run4598 15:35:46-15:35:49, 31 December 2026.)
                IReadOnlyList<Point> gates = TeleportTravel(Player()) ? [] : Memory.Barricades(Player().Area.GetAct(), Player().Position, seenNow.Where(_monsters.StandsInTheWay));
                // (Bones across the way, the character's own too: round them, unless that is longer than they stand.)
                var bones = TeleportTravel(Player()) ? [] : _monsters.StandingBones(Player().Position, BonesAhead).Select(b => b.Position).ToList();
                IReadOnlyList<Point>? found = null;
                // The last path while the character is still on it (within 2 of one of its next 15 points), for 1.5 s: each step
                // searched it again (0.1 to 0.2 s, standing).
                var at = Player().Position;
                if (dangers.Count == 0 && session.LastPath is { } lastPath && Now() - session.LastPathAt < TimeSpan.FromSeconds(1.5)
                    && lastPath.Take(15).Select((p, i) => (p, i)).Where(t => t.p.DistanceTo(at) <= 2).Select(t => t.i).DefaultIfEmpty(-1).Max() is var on and >= 0)
                    found = lastPath.Skip(on).ToList();
                // Teleporting, the character lands off that path: the short way back onto it and on along it, not the whole level
                // searched at each hop (0.1 to 0.3 s in the River of Flame, standing), when it is under 10 s old.
                if (found is null && dangers.Count == 0 && TeleportTravel(Player()) && session.LastPath is { } travelled
                    && Now() - session.LastPathAt < TimeSpan.FromSeconds(10) && BackOnto(grid, at, travelled) is { } joined)
                    session.LastPath = found = joined;
                if (found is null)
                {
                    var across = Across(grid, bones, at, target);
                    float Bones(Point p) => across.Contains(p) ? OverBones : 0;
                    float Beside(MapGrid g, Point p) => Danger(p, dangers) + Body(g, p, dangers, at, target) + UnderFire(p, shooters) + Shut(p, gates) + Bones(p);
                    using (Timed($"finding the path to {target}"))
                        found = await _clock.BesideTheFlowAsync(grid, g => dangers.Count > 0 ? g.FindPath(at, target, p => Beside(g, p))
                            : stunners.Count + gates.Count + bones.Count > 0 ? g.With(null).FindPath(at, target, p => Stunning(p, stunners) + Shut(p, gates) + Bones(p)) : g.With(null).FindPath(at, target),
                            // (On foot the character runs on meanwhile.)
                            TeleportTravel(Player()) ? null : () => _walk.RunOn(target), cancellationToken).ConfigureAwait(false);
                    if (dangers.Count > 0 && !TeleportTravel(Player()) && session.LastPath is { } before)
                        found = session.Way.Choose(BackOnto(grid, at, before), found, p => Beside(grid, p));
                    (session.LastPath, session.LastPathAt, session.Weighed, session.Round) = (found, Now(), 0, null);
                    hopper?.NotePart("the path looked for");
                }
                hopper?.NotePart("the path followed");
                session.Path = found;
                // No walk from where the character stands, but the character teleports: a landing the character reached by a hop over a wall, on floor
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

                // No walk at all, but a teleportation pad the character can walk to: across by it, and the path looked for again from there.
                if (found is null && await CrossByPadAsync(grid, session, target, cancellationToken).ConfigureAwait(false))
                {
                    session.Failures = 0;
                    continue;
                }

                var path = found ?? throw new NavigationStuckException($"No path from {Player().Position} to {target}.");
                // On foot, round what burns on the way where that is worth it (the teleport path weighs its landings itself).
                if (!TeleportTravel(Player()))
                    path = RoundHazards(grid, session, path, gates);
                _walk.ShowRoute(path);
                session.OnFoot(path.Count);
                session.At(Player().Position);
                // An unwalkable target (in a wall, past the stairs) gets a path to the nearest walkable subtile: when that
                // ends where the character stands, it is as close as it gets (else this loops for ever, never "stuck").
                // (Near along the way, not only as the crow flies: the far side of a bench is two steps off and ten to walk; run3945 19:45:41,
                // 23 December 2026.)
                if (path[^1].DistanceTo(Player().Position) <= 3 && found.Count <= AsNearAsItGets)
                    return;
                // Monsters standing on the way ahead: round them when there is a way not much longer; with none (a corridor
                // or doorway full of them), fighting at once instead of walking into them until the moves fail (seconds).
                (int Count, IReadOnlyList<Point>? Around)? walled;
                using (Timed("monsters on the way"))
                    walled = LooksForWalled(fight, TeleportTravel(Player()), session.Failures, fightThrough) && Enemies(Player().Position, 30).Any() ? MonstersOnWay(grid, path, target) : null;
                if (walled is { } blocked)
                {
                    var (seen, held) = HeldByImmunes(path);
                    if (blocked.Around is { } around && session.GoesRound(Player().Position, around, held))
                    {
                        if (saidRound is not { } said || said.DistanceTo(Player().Position) > 4)
                            Log($"{blocked.Count} monsters on the way to {target}: round them, {around.Count} steps instead of {path.Count}.");
                        saidRound = Player().Position;
                        _walk.ShowRoute(path = around);
                    }
                    else
                    {
                        fightThrough++;
                        if (fightThrough == 1)
                            immunesMet = seen;
                        Log($"The way to {target} is walled off by {blocked.Count} monsters{(blocked.Around is null ? "" : ", and the way round leads back")}: fighting through.");
                        await _bus.InvokeAsync(new Combat.ClearAround(12, PassingBy ? static _ => true : null), cancellationToken).ConfigureAwait(false);
                        if (HeldForGood(fightThrough, immunesMet, HeldByImmunes(path).Seen, held))
                        {
                            if (BringBack?.Invoke() is { } why)
                                throw new NeedTownException($"{why}; {seen} monsters none of their skills hurts hold the only way on") { Errand = true };
                            throw new Combat.TooDangerousException($"{seen} monsters none of their skills hurts hold the only way on, and there is no mercenary to kill them: a new game has others there.");
                        }

                        continue;
                    }
                }

                if (!TeleportTravel(Player()))
                    _walk.RunOn(target);

                // Travelling with Teleport and the mana for it: hops along the path past the packs (walking, every pack on the
                // way was fought, and those of the Outer Steppes and the Plains of Despair sent them to town every try).
                await Steps.MarkAsync(TeleportTravel(Player()) ? $"{session.Words} (teleporting)" : session.Words, cancellationToken).ConfigureAwait(false);
                // Their life looked at before every hop, as at every step on foot. (The walk on foot and the fights looked, the
                // hops never: in the Plains of Despair three Burning Souls took them from 100% to nothing in 5 s of hops, with
                // not a potion drunk and the game not left.)
                if (_rest?.Value is { } check && TeleportTravel(Player()))
                {
                    hopper?.NotePart("the path shown");
                    await check.CheckAsync(cancellationToken).ConfigureAwait(false);
                    hopper?.NotePart("their life looked at");
                }

                if (fight && path.Count > 8 && roundPacks < MostRoundPacks && LaidRoundPack(grid, session))
                {
                    roundPacks++;
                    hopper?.NotePart("a way round a pack");
                    continue;
                }

                // A pack where the next hop lands: fought from here, not teleported into (in Nightmare's Tower Cellar
                // the character landed among the Countess's Dark Stalkers, and died from 89% in 3 s).
                // Where the hop really lands: the teleport path's next landing (over walls and water), not the walking
                // path's, which can lie elsewhere; the character hopped into twenty Flayers the walking path did not pass. And on
                // every hop, not the first three of a trip only: after three packs fought, the 31-hop trip through
                // the Flayer Jungle checked none, and the character landed in a pack (51% to 26% in two seconds).
                // (Stage 50: a blink that crosses no wall (Blade Warp) hops along the walking path, not the teleport path.)
                if (fight && TeleportTravel(Player()) && path.Count > 8
                    && (Hopper().CanCrossHiddenWalls && NextTeleport(grid, session) is { } next ? [next] : path.Skip(6).Take(TeleportHop).ToList()) is var reach
                    // (Clearing a level, every landing is a place the character fights at: two about it are shot from here. The Chaos
                    // Sanctuary, run 2670: their first hop in it landed within 8 of a unique Oblivion Knight and theirs three.)
                    // (Only passing through, what the character lands beside on the way is left behind by the next hop, not fought.)
                    // (Where the trip ends the character stands among those about it, not hops past them: there the pack counts from
                    // further off, below, and is fought from here.)
                    && (FightsItsWay || TripEnds(reach[^1], target, TeleportHop)) is var ends && (ends ? TeleportHop + 20 : TeleportHop + 12) is var sight
                    && PackAt(grid, reach, sight, PackWithin(ends), PackStoppedFor(ends), ends) is var waiting and > 0
                    && (packsAhead < 3 || reach[^1] != lastPack.Landing))
                {
                    // At a way into a level nobody has to be killed: led off it, once a trip, when the fight from here would be deadly (as AroundClearer does for one
                    // already there). (Two hops from the way into the Frozen River, a champion Claw Viper on it: fought from there with all that came, 100 % to
                    // 46 % of the character's life in 8 s and out of the game; run4248 11:47:03-11:47:11, 27 December 2026.)
                    if (ends && !ledOff && PassingBy && arriveWithin < 15 && LeadOff is { } leading && WayInAt(target, _reader.ReadWarps().Select(w => w.Position)) is { } wayIn
                        && Player() is var before && Engagement!.At(before, before.Position, sight, ThreatStay.Fighting).Grade >= ThreatGrade.Deadly)
                    {
                        ledOff = true;
                        if (await leading.Value.OffAsync(wayIn, Combat.LeadOff.Place(session.What), atLeast: 1, cancellationToken).ConfigureAwait(false))
                        {
                            hopper?.NotePart("a guard led off", stop: true);
                            // (Beside it now, with the head start they came back with: the trip is over, and the way in is taken. Walked on, the character turned to fight the three
                            // who had stayed, 100 % to 46 % of their life in 14 s; run4255 13:18:01-13:18:15, 27 December 2026.)
                            if (Player().Position.DistanceTo(wayIn) <= AroundClearer.BesideIt)
                                return;
                            continue;
                        }
                    }

                    // Round them, when there is a way of few more hops with no landing near a monster in sight: a pack is
                    // hopped past, not fought through. (In the Plains of Despair the character fought from where the character stood, between
                    // three packs, and died there three times in two hours.)
                    // (Clearing too, round those none of their attacks hurts: they count where the character lands, and are not fought.)
                    if ((!ends || Player() is var seeing && Enemies(seeing.Position, sight).Any(m => (_monsters.IsImmune(seeing, m) || !FightableFromHere(grid, seeing, m)) && reach.Any(p => p.DistanceTo(m.Position) <= PackWithin(ends)))) && Hopper().CanCrossHiddenWalls && roundPacks < MostRoundPacks
                        && _planner.RouteRound(grid, target, Enemies(Player().Position, 60).Select(m => m.Position).ToList()))
                    {
                        roundPacks++;
                        hopper?.NotePart("a way round a pack");
                        continue;
                    }

                    // (The same landing, no fewer there after a fight: one that does nothing; three, and on.)
                    packsAhead = reach[^1] == lastPack.Landing && waiting >= lastPack.Count ? packsAhead + 1 : 0;
                    lastPack = (reach[^1], waiting);
                    // A Meteor into them first, at the pack's middle where the hop lands (they burn before the character is there).
                    var hopEnd = reach[^1];
                    var opening = Player();
                    var there = Enemies(hopEnd, 8).Where(m => !_monsters.IsImmune(opening, m)).ToList();
                    var middle = there.Count > 0
                        ? new Point((int)Math.Round(there.Average(m => m.Position.X)), (int)Math.Round(there.Average(m => m.Position.Y)))
                        : hopEnd;
                    var meteor = middle.DistanceTo(Player().Position) <= 25 && (await _packs.Value.OpenOnPackAsync(Player(), middle, cancellationToken: cancellationToken).ConfigureAwait(false));
                    Log($"{waiting} monsters where the next teleport lands: {(meteor ? $"a Meteor at {middle}, then " : "")}fighting them from here first.");
                    // (On their way to something: only until those left there are no danger any more.)
                    await _bus.InvokeAsync(new Combat.ClearAround(sight, PassingBy ? OncePerRead(() => PackAt(grid, reach, sight, PackWithin(ends), 4, ends) > 0) : null), cancellationToken).ConfigureAwait(false);
                    hopper?.NotePart("a fight", stop: true);
                    // (Why the same landing is still held as a pack after the fight: run2941 18:55:58, four rounds of it.)
                    if (PackAt(grid, reach, sight, PackWithin(ends), PackStoppedFor(ends), ends) is var still and > 0 && still >= waiting)
                        Log($"Still {still} at the landing after the fight: {string.Join(", ", Enemies(Player().Position, sight).Where(m => reach.Any(p => p.DistanceTo(m.Position) <= PackWithin(ends))).Select(m => $"{m.Class} {m.Id.Value} ({Player().Position.DistanceTo(m.Position):0} off, life {m.LifePercent}%{(_blacklist.Hopeless(Player(), m) ? ", hopeless" : "")}{(InTheWall(m) ? ", in the wall" : "")}{(FightableFromHere(grid, Player(), m) ? "" : ", out of reach from here")})"))}.");
                    continue;
                }

                // Never hopped into a landing the character could not hop out of again, nor on at low life: filled up here, while
                // nothing is near. (Five hops to the Plains of Despair and three in it left 21% mana among three packs.)
                if (fight && path.Count > TeleportHop && TeleportTravel(Player()) && _rest?.Value is { } rest)
                {
                    hopper?.NotePart("the landing looked at");
                    await Steps.MarkAsync($"{session.Words} (filling up before the next hop)", cancellationToken).ConfigureAwait(false);
                    // (On foot meanwhile where the way on foot leads there: not the long way round a river the hops go over.)
                    var direct = !Hopper().CanCrossHiddenWalls || path.Count <= 1.5 * Player().Position.DistanceTo(target);
                    async Task<bool> OnFoot(CancellationToken stop)
                    {
                        await _doors.OpenInWayAsync(path, stop).ConfigureAwait(false);
                        await Steps.MarkAsync($"{session.Words} (on foot while the mana comes back)", stop).ConfigureAwait(false);
                        if (!await _walk.FollowPathAsync(path, WalkMobility.StepLength, !_walkState.Travelling ? _threats.MonsterToFight : null, stop).ConfigureAwait(false))
                            return false;
                        session.Failures = 0;
                        return true;
                    }

                    if (await rest.RestBeforeHopAsync(Hopper().Skill, direct ? OnFoot : null, cancellationToken).ConfigureAwait(false))
                    {
                        hopper?.NotePart("a rest", stop: true);
                        continue;
                    }

                    hopper?.NotePart("whether to rest");
                    await Steps.MarkAsync($"{session.Words} (teleporting)", cancellationToken).ConfigureAwait(false);
                }

                // Along the teleport path first (over walls, water and the void: the hops a cast reaches); a hop that
                // fails leaves that landing out, and the hop along the walking path is tried.
                // (Stage 50: with the blink the character can use now; one that crosses no wall (Blade Warp) skips the teleport path.)
                CastBlinkMobility? blink = null;
                if (TeleportTravel(Player()) && (blink = Hopper()).CanCrossHiddenWalls && path.Count > 8 && NextTeleport(grid, session) is { } landing)
                {
                    // Where the trip ends among a crowd none of their attacks hurts: no pack to fight from here nor to look in on, so led off it
                    // first, once a trip. (Sixteen Doom Knights round De Seis's seal, "0 within 12 of the landing" that could be hurt: landed among
                    // them, out of the game at 63 % within two seconds; run4039 23:20:43, 24 December 2026.)
                    if (fight && !ledOff && arriveWithin < 15 && LeadOff is { } lead && TripEnds(landing, target, TeleportHop) && Player() is var landingHere
                        && Enemies(target, PackWithin(tripEnds: true)).Count(m => !InTheWall(m) && _monsters.IsImmune(landingHere, m)) >= Combat.LeadOff.AtLeast)
                    {
                        ledOff = true;
                        if (await lead.Value.OffAsync(target, Combat.LeadOff.Place(session.What), cancellationToken).ConfigureAwait(false))
                        {
                            hopper?.NotePart("a crowd led off", stop: true);
                            continue;
                        }
                    }

                    // Up to a monster the character comes to fight (arrived within 15 or more of it): short of it, never onto it, the
                    // hop that would land within half of that. (Twice in a night the last hop put them at Izual's feet, and
                    // their blows and cold kept every cast of theirs from going off: out at 37% and at 32% within 3 s.)
                    if (fight && arriveWithin >= 15 && landing.DistanceTo(target) < arriveWithin / 2
                        && _planner.LandingShortOf(grid, Player().Position, target, arriveWithin * 3 / 4, arriveWithin,
                            Enemies(target, 40).Select(m => m.Position).ToList()) is { } shortOf)
                        landing = shortOf;
                    // Where the trip ends among a pack no shot from here reaches: first to a spot clear of them all with a line on them, to
                    // fight from there. (On the ledge of De Seis's seal behind its wall stood ten and more: no pack to fight from here, so the
                    // last hop went among them, and life went from 100 % to 63 % in a second; run4028 21:47:04 and 21:47:59, 24 December 2026.)
                    else if (fight && looksIn < MostLooksIn && TripEnds(landing, target, TeleportHop) && LookIn(grid, landing) is { } lookIn)
                    {
                        looksIn++;
                        Log($"{Enemies(landing, PackWithin(tripEnds: true)).Count()} monsters where the trip ends, out of reach from here: first to {lookIn}, clear of them and in sight of them.");
                        landing = lookIn;
                    }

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
                    Log($"The teleport to {landing} did not move them: that landing is left out of the teleport path.");
                }

                // (While the skill cools, on along the path: Blade Warp's 0.6 s after each landing were stood out, 24 times on the way through
                // the Dark Wood; run4156 08:56, 26 December 2026.)
                if (path.Count > 12 && TeleportTravel(Player()) && (blink ??= Hopper()).IsCooling)
                {
                    await _doors.OpenInWayAsync(path, cancellationToken).ConfigureAwait(false);
                    await Steps.MarkAsync($"{session.Words} (teleporting, running while it cools)", cancellationToken).ConfigureAwait(false);
                    if (await _walk.FollowPathAsync(path, StepsWhileCooling, fight && !_walkState.Travelling ? _threats.MonsterToFight : null, cancellationToken).ConfigureAwait(false))
                    {
                        hopper?.NotePart("steps while it cools");
                        session.Failures = 0;
                        continue;
                    }
                }

                var from = Player().Position;
                bool Lands(Point p) => grid.IsWalkable(p) && blink!.WayOpen?.Invoke(from, p) != false;
                if (TeleportTravel(Player()) && path.Count > 12 && (blink ??= Hopper()) is not null
                    && path.Take(Math.Min(TeleportHop, path.Count)).Skip(6).Where(Lands).LastOrDefault() is { } hop && hop != default
                    && (hopper = blink) is not null
                    && (await hopper.TimedHopAsync(hop, teleportMs, cancellationToken: cancellationToken).ConfigureAwait(false) || (path.Take(Math.Min(TeleportHop / 2 + 3, path.Count)).Skip(5).Where(Lands).LastOrDefault() is { } nearer
                    && nearer != default && await hopper.TimedHopAsync(nearer, teleportMs, cancellationToken: cancellationToken).ConfigureAwait(false))))
                {
                    session.Failures = 0;
                    hops++;
                    hopsSince ??= Now();
                    EndToAndFro(session, hops, refusal);
                    continue;
                }

                // A leap where the way by leaps is shorter than the walk (over a river, a ledge, a row of crates the walk goes
                // round). (The user, 19 December 2026: "Leap could also be used like teleport to save time sometimes if the
                // leap path is shorter than the walk path.")
                if (Leap is { } leap && !session.KeepsToFoot && leap.Shortcut(grid, session.Target, path.Count) is { } leapTo
                    && await leap.LeapToAsync(leapTo, cancellationToken).ConfigureAwait(false))
                {
                    session.Failures = 0;
                    Log($"Leapt to {leapTo}: the way by leaps is shorter than the {path.Count} steps on foot.");
                    continue;
                }

                var step = path[Math.Min(WalkMobility.StepLength, path.Count - 1)];
                using (Timed("a door on the way"))
                    await _doors.OpenInWayAsync(path, cancellationToken).ConfigureAwait(false);
                hopper?.NotePart("a door on the way");
                // (The panel tells the walk in words; the spot and the steps left are for the hang probe.)
                await Steps.MarkAsync($"{session.Words}{(session.Round is { } round ? $", round {round}" : "")}", cancellationToken).ConfigureAwait(false);
                _reporter.Where = $"moving to {step}, {path.Count} steps left, at {Player().Position}";
                refusal = hops > 0 ? WhyOnFoot() : "";
                // (Its strides come through as safe points: a walk is stopped between two of them, not only between rounds.)
                if (await _walk.FollowPathAsync(path, WalkMobility.StepLength, fight && (!_walkState.Travelling || !TeleportTravel(Player())) ? _threats.MonsterToFight : null, cancellationToken).ConfigureAwait(false))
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
                hopper.EndTrip(target, hops, teleportMs.Ms);
            }
        }
    }

    // The steps run at a time while the skill cools: a third of a second's or so, and it is looked at again.
    private const int StepsWhileCooling = 4;

    // The subtiles of a way, both ends included, whose end three off counts as reached: a way straight there, a corner in it at the most.
    private const int AsNearAsItGets = 6;

    // After a move that got them on: two there and two back over the same ground is told at once, and why the character went on foot in
    // between, and the rest of the way is walked; on foot already, there is no way on from here.
    private void EndToAndFro(WalkSession session, int hops, string why)
    {
        if (!session.ToAndFro.Moved(Player().Position))
            return;
        var told = $"{session.ToAndFro} on the way to {session.Target}";
        if (session.KeepsToFoot || hops == 0)
        {
            Log($"{told}, on foot.");
            // (A retreat too: one on foot with no portal went to and fro in the Catacombs for five minutes until the stuck
            // watch ended the run, run3669 22:10:43-22:15:36, 19 December 2026; the way to town is then a new game.)
            throw new NavigationStuckException($"{told}.");
        }

        Log($"{told}: hopping on was refused ({(why.Length > 0 ? why : "no landing on from there")}); the rest of this way is walked.");
        session.KeepsToFoot = true;
    }

    // Why the character goes on foot now, for EndToAndFro's line; empty when the character could hop.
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
    private IReadOnlyList<Point> RoundHazards(MapGrid grid, WalkSession session, IReadOnlyList<Point> path, IReadOnlyList<Point> gates)
    {
        var now = grid.Costs?.Sum(path.Skip(1)) ?? 0;
        if (now <= session.Weighed + 0.5f)
            return path;
        HazardDetour way;
        using (Timed("the way round what burns"))
            way = HazardDetour.Of(grid, path, gates.Count > 0 ? p => Shut(p, gates) : null);
        if (way.What is not { } what)
            return path;
        var takes = $"would take some {Math.Max(1, way.Cost * 100 / HazardPrice.StepsPerLife):F0}% of their life";
        if (way.IsRound)
            Log($"Round {what}: {way.StepsMore} steps more; through it {takes}.");
        else if (way.Cost >= WorthALine)
            Log($"Through {what}: it {takes}, less than the way round is worth.");
        session.Round = way.IsRound ? what : null;
        (session.LastPath, session.Weighed) = (way.Path, grid.Costs!.Sum(way.Path.Skip(1)));
        return way.Path;
    }

    // (A crossing cheaper than this, some 2% of their life, is not worth a line.)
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

    // How many monsters about none of their skills hurts, and whether only such stand on the way ahead, with no living mercenary to kill them.
    private (int Seen, bool Held) HeldByImmunes(IReadOnlyList<Point> path)
    {
        var me = Player();
        var ahead = path.Take(25).ToList();
        var about = Enemies(me.Position, 30).ToList();
        var blocking = about.Where(m => ahead.Any(p => p.DistanceTo(m.Position) < 2)).ToList();
        return (about.Count(m => _monsters.IsImmune(me, m)), blocking.Count > 0 && blocking.All(m => _monsters.IsImmune(me, m))
            && !_reader.ReadMonsters().Any(m => m.IsMercenary && m.LifePercent > 0));
    }
}
