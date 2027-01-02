using D2Dotnet.Maps;
using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Movement;

// Stage 28 of the architecture's migration: the SampleBot's Bot.Walk.cs's FollowPath and MoveTo, with the path walked last for
// the overlay (Bot.Route and RouteAt) and the constants they use (Bot.TileSubtiles and StepLength), moved verbatim with
// their comments. Departures: the times come from the clock's TimeProvider (the system's in the bot, so the same); the
// place in the walk goes through IActivityReporter.Where, which Bot.Where already forwarded to; the log lines go through
// [LoggerMessage] in the same words; and the game's reads of the input at a step's start are taken and told through the
// IStallWatch (the seam's WatchInput then; the hook's call counts and the window are the Windows project's).
// Stage 61: the moves are asynchronous (MoveToAsync, FollowPathAsync), each wait awaited on the clock with the same
// duration and name, a token passed down; the walk along the paths was the seam's WalkToAsync (the Walker's); nothing else changed.

/// <summary>
/// On foot (.claude/rules/class-profiles.md): always there. Along a path a tile ahead at a time (force move), or
/// straight at a spot; a step that does not move them ends early.
/// </summary>
public sealed partial class WalkMobility : IMobility, IStraightWalk
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    /// <summary>Subtiles in a tile: how far ahead on the path each move aims.</summary>
    public const int TileSubtiles = 5;

    // The point of the path the character aims at: the farthest of the next TileSubtiles whose straight line from them crosses nothing
    // that blocks walking, else the next one. (A point five on, round a wall's corner, sent the click across it: the game's
    // own short path found no way and the character stood, "Walk stalled ... the game's flags on the way: 1090 90 15 10", a minute and
    // two tries of the Prison of Ice by the Frigid Highlands' waypoint, run3832 04:00:01-04:01:09, 22 December 2026.)
    // (Traced from both ends: a slanting line passes on either side of a cell halfway, and the game took the side with the pillar. Three
    // stalls by one in Travincal, "1080 80 1 0 0", run3993 10:51:23-10:51:25, 24 December 2026.)
    // (Of those the farthest where the character has room to stand, or the first such point a little farther on: aimed at a subtile right
    // beside a wall or an object, where the game lets no character stand, they pressed on for 0.4 s and stood, three times in a row at each
    // visit by the Pandemonium Fortress's siege machine, run3995 11:29:41, run3996 11:38:39, 24 December 2026.)
    private Point AimAlong(IReadOnlyList<Point> path, int at, int last, Point here)
    {
        var grid = _grid.GridHere();
        bool Clear(int k) => grid.IsLineClear(here, path[k], CollisionMap.BlockWalking) && grid.IsLineClear(path[k], here, CollisionMap.BlockWalking);
        var clear = Enumerable.Range(at + 2, Math.Max(0, Math.Min(at + TileSubtiles, last) - at - 1)).Reverse().Where(Clear).ToList();
        if (clear.FirstOrDefault(k => grid.HasRoomToStand(path[k])) is > 0 and var roomy)
            return path[roomy];
        for (var k = at + TileSubtiles + 1; k <= Math.Min(at + 2 * TileSubtiles, path.Count - 1); k++)
        {
            if (grid.HasRoomToStand(path[k]) && Clear(k))
                return path[k];
        }

        return path[clear.Count > 0 ? clear[0] : Math.Min(at + 1, last)];
    }

    // The farthest point of the path past this one, a step on at most, in a straight line from where the character is: with room to stand there if one has it.
    private Point? OnwardOf(IReadOnlyList<Point> path, int last, Point here)
    {
        var grid = _grid.GridHere();
        var clear = path.Skip(last + 1).Take(StepLength).Reverse()
            .Where(p => grid.IsLineClear(here, p, CollisionMap.BlockWalking) && grid.IsLineClear(p, here, CollisionMap.BlockWalking)).ToList();
        return clear.Count == 0 ? null : clear.FirstOrDefault(grid.HasRoomToStand) is var roomy && roomy != default ? roomy : clear[0];
    }

    /// <summary>Subtiles between the points the bot moves to.</summary>
    public const int StepLength = 10;

    private readonly HeartbeatPlayer _player;
    private readonly IScreenAim _aim;
    private readonly IPlayerGrid _grid;
    private readonly MonsterQueries _monsters;
    private readonly Lazy<Walker> _walker;
    private readonly Lazy<IFieldUpkeep> _upkeep;
    private readonly AreaArrivalGuard _arrival;
    private readonly IStallWatch _stalls;
    private readonly PanelCloser _panels;
    private readonly IGameInput _input;
    private readonly Func<KeyBindings> _keys;
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly IActivityReporter _reporter;
    private readonly ILogger _logger;

    /// <summary>Walks with the force-move key of <paramref name="keys"/>, aimed through <paramref name="aim"/>.</summary>
    /// <param name="player">Them, read afresh at a safe point.</param>
    /// <param name="aim">The aim at the window.</param>
    /// <param name="grid">The level's grid where the character stands, and the game's flags on a stalled step.</param>
    /// <param name="monsters">The enemies near them (a hit on the way, a stall's count).</param>
    /// <param name="walker">The walk along the level's paths (through Lazy: the walker walks through this), and the hit noted on the way.</param>
    /// <param name="upkeep">The survival check between the steps (through Lazy: the town portals it reaches move through this).</param>
    /// <param name="arrival">The first move after an arrival, logged once an area.</param>
    /// <param name="stalls">What the game made of the input when a step stalls.</param>
    /// <param name="panels">The panels closed when a stall finds one open.</param>
    /// <param name="input">The keys.</param>
    /// <param name="keys">The game's key bindings (read once, read again after binding skills).</param>
    /// <param name="reader">The panels and objects at a stall.</param>
    /// <param name="clock">The waits and the times.</param>
    /// <param name="reporter">Where in the walk the character is (for the hang probe).</param>
    /// <param name="logger">The log lines.</param>
    // (Stage 69, step 8: what the ILegacyMovement seam gave, its player, Aim, GridHere and StallFlags, Enemies, WalkToAsync
    // and NoteHitWhileWalking, DrinkIfNeededAsync, NoteFirstMove, WatchInput and ClosePanels, are the library's
    // HeartbeatPlayer, IScreenAim, IPlayerGrid, MonsterQueries, Walker, IFieldUpkeep, AreaArrivalGuard, IStallWatch and
    // PanelCloser.)
    public WalkMobility(HeartbeatPlayer player, IScreenAim aim, IPlayerGrid grid, MonsterQueries monsters, Lazy<Walker> walker,
        Lazy<IFieldUpkeep> upkeep, AreaArrivalGuard arrival, IStallWatch stalls, PanelCloser panels, IGameInput input, Func<KeyBindings> keys, GameReader reader, IGameClock clock,
        IActivityReporter reporter, ILogger<WalkMobility>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(aim);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(walker);
        ArgumentNullException.ThrowIfNull(upkeep);
        ArgumentNullException.ThrowIfNull(arrival);
        ArgumentNullException.ThrowIfNull(stalls);
        ArgumentNullException.ThrowIfNull(panels);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(reporter);
        (_player, _aim, _grid, _monsters, _walker) = (player, aim, grid, monsters, walker);
        (_upkeep, _arrival, _stalls, _panels) = (upkeep, arrival, stalls, panels);
        (_input, _keys, _reader, _clock, _reporter) = (input, keys, reader, clock, reporter);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>
    /// What gets a thing that gives way (a barrel, an urn) out of a straight walk that stands still, each once a walk
    /// (<see cref="Navigation.WayClearer"/>): the way ahead, and those tried. Null: the walk ends there.
    /// </summary>
    public Func<IEnumerable<Point>, ISet<UnitId>, CancellationToken, Task<bool>>? ClearTheWay { get; init; }

    /// <summary>
    /// Throws a monster back that stands in the way of a straight run that does not get on, each once a run (<see cref="Combat.PushAside"/>); false when it
    /// cannot. Null: the run ends there.
    /// </summary>
    // (Eight Soul Killers round Kessra in a shaman's fire, none hurt by lightning: two steps out of it and one clear of them for a portal, the character on the same spot throughout,
    // 100 % to 43 % in 3 s and the game left; run4446 17:31:45-17:31:48, 29 December 2026.)
    public Func<Monster, CancellationToken, Task<bool>>? ThrowBack { get; init; }

    // Who stands this near blocks the next step, when they are ahead.
    private const int BlocksWithin = 3;

    /// <summary>The nearest monster that stands before the character on the way to a spot; null: none.</summary>
    internal static Monster? Blocker(Point here, Point on, IEnumerable<Monster> monsters) =>
        monsters.Where(m => m.Position.DistanceTo(here) <= BlocksWithin && m.Position.DistanceTo(on) < here.DistanceTo(on)
                && HazardService.FromRay(here, on, m.Position) <= BlocksWithin - 1)
            .MinBy(m => HazardService.FromRay(here, on, m.Position));

    // The points between, a subtile apart.
    private static IEnumerable<Point> Between(Point from, Point to)
    {
        var steps = Math.Max(1, (int)from.DistanceTo(to));
        return Enumerable.Range(1, steps).Select(i => new Point(from.X + (to.X - from.X) * i / steps, from.Y + (to.Y - from.Y) * i / steps));
    }

    /// <inheritdoc/>
    public MobilityKind Kind => MobilityKind.Walk;

    /// <inheritdoc/>
    public IReadOnlyList<SkillId> RequiredSkills { get; } = [];

    /// <inheritdoc/>
    public bool CanCrossHiddenWalls => false;

    /// <summary>The path walked last (for the overlay's trail).</summary>
    public IReadOnlyList<Point> Route { get; private set; } = [];

    /// <summary>When <see cref="Route"/> was set.</summary>
    public DateTime RouteAt { get; private set; }

    /// <summary>Always: walking needs nothing.</summary>
    public bool CanUse(MoveContext context) => true;

    /// <inheritdoc/>
    public bool Has(MainPlayer player) => true;

    /// <inheritdoc/>
    public double Score(MoveContext context, Point to) => 1;

    /// <summary>
    /// Fleeing (or asked straight), a straight run at <paramref name="to"/> (<see cref="MoveToAsync(Point, CancellationToken)"/>);
    /// else a walk along the level's paths to within 2 of it, nothing fought on the way.
    /// </summary>
    public async Task<bool> MoveToAsync(MoveContext context, Point to, CancellationToken cancellationToken = default)
    {
        // A spot chosen this near is a step wanted, not one already taken: onto the hammers' way, out of the fire. (Every such step of
        // three subtiles or less was no step at all: Diablo 3 south of a Hammerdin, 4 attacks and not one hit, run3963 23:49:48-52.)
        // (And one further off ended three steps short of it: behind a wall from two whose bolts hit hard, and one saw them still, then three; run4694 16:27:32-16:28:46,
        // 2 January 2027.)
        if (context.IsStraight)
        {
            var near = _player.Player().Position.DistanceTo(to) <= ThereWithin;
            return await RunToAsync(to, near ? 0 : ThereWithin, cancellationToken, exact: near && context.OnTheSpot).ConfigureAwait(false)
                && (near || !context.OnTheSpot || await RunToAsync(to, 0, cancellationToken, underWay: true, exact: true).ConfigureAwait(false));
        }

        await _walker.Value.WalkToAsync(_grid.GridHere(), to, arriveWithin: 2, fight: false, cancellationToken: cancellationToken).ConfigureAwait(false);
        return _player.Player().Position.DistanceTo(to) <= 2;
    }

    /// <summary>Shows <paramref name="path"/> as the path walked (the overlay's trail).</summary>
    public void ShowRoute(IReadOnlyList<Point> path)
    {
        ArgumentNullException.ThrowIfNull(path);
        (Route, RouteAt) = (path, _knownAt = Now());
    }

    /// <summary>
    /// Walks along <paramref name="path"/> (from the player) to its point <paramref name="upTo"/> steps on: every move
    /// aims one tile ahead of where the player is on the path, so the character keeps to the path (round corners and
    /// walls as the search found it) instead of the game's own way to a farther point. True when it got there, or at
    /// least nearer, within 2.5 seconds.
    /// </summary>
    /// <param name="path">The path, from them.</param>
    /// <param name="upTo">How many steps along it this step goes.</param>
    /// <param name="interrupt">A monster to fight in range: the step ends there once the character has moved a little.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<bool> FollowPathAsync(IReadOnlyList<Point> path, int upTo, Func<bool>? interrupt = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        return await FollowPathCore(path, upTo, interrupt, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>How near a point <see cref="MoveToAsync(Point, CancellationToken)"/> counts as reached, in subtiles.</summary>
    internal const int ThereWithin = 3;

    // Pressing move and not a subtile moved for this long: something is in the way that the map does not show.
    private static readonly TimeSpan StuckAfter = TimeSpan.FromMilliseconds(400);

    // How long a way round a near spot's corner a straight run takes: the steps its callers ask for at once, and a few.
    private const int MostRound = 10;

    // On a straight run, moving and yet no nearer for this long: the same, with a step to the side now and then.
    private static readonly TimeSpan NoNearerAfter = 2 * StuckAfter;

    // How near a step's goal short of the path's end counts as reached.
    private const int ShortOfTheEnd = 4;

    // The least share of their life that is a hit: under it, the game's rounding to whole points as all of the life changes.
    private const double WholePoints = 0.002;

    // (Run with no panel of its own: the walk that follows a path tells its step.)

    // (A mark with no words of its own before each stride, where the run it is in may stop it.)
    private async Task<bool> FollowPathCore(IReadOnlyList<Point> path, int upTo, Func<bool>? interrupt, CancellationToken cancellationToken)
    {
        (Route, RouteAt) = (path, Now());
        var last = Math.Min(upTo, path.Count - 1);
        var start = _player.Player().Position;
        // A goal already within reach of them counts as reached before a move, and the step ends at once with no move and
        // no wait: round a corner (no clear line for the move on) the walk looked again from the same spot for five
        // minutes, Catacombs Level 2, run3671 22:21-22:26 ("moving to (22662,6529), 23 steps left, at (22664,6532)").
        // So the goal is the first point of the path farther on than that.
        while (last < path.Count - 1 && start.DistanceTo(path[last]) <= ShortOfTheEnd)
            last++;
        var goal = path[last];
        var lifeAtStart = _player.Player().LifeShare();
        var (stepStart, stoodAt) = (Now(), start);
        // (The game's reads of the cursor and keys at the step's start: a stall logs them again, to see whether the game
        // still asks for the cursor.)
        var stallInput = _stalls.Watch();
        var deadline = Now().AddSeconds(2.5);
        var at = 0;
        // A step's goal short of the path's end counts reached 4 off, so the next step's move comes while the character still walks
        // (reached at 2, the character stopped there each step: half a second idle each).
        var reachedWithin = last < path.Count - 1 ? ShortOfTheEnd : 2;
        while (Now() < deadline)
        {
            await Steps.MarkAsync(new Checkpoint(""), cancellationToken).ConfigureAwait(false);
            var player = _player.Player();
            if (player.Position.DistanceTo(goal) <= reachedWithin)
            {
                // Short of the path's end: one more move a step further on along it (in a straight line from them), so the character
                // runs on while the walk looks round between steps (the last move aimed at this goal, 4 off: the character
                // stopped there whenever the look took longer, half a second standing a step).
                // (Before a bend the farthest of those points in a straight line, not none at all: 586 s stood in 75 runs, some 0.2 s at a time with the
                // path looked for; run4675 12:48:42-12:49:01, 2 January 2027.)
                if (OnwardOf(path, last, player.Position) is { } on)
                {
                    _aim.Aim(player.Position, on, aimHeight: 0);
                    _input.Press(_keys().ForceMove);
                    _knownAt = _pressedAt = Now();
                }

                return true;
            }

            // Hit on the way (life down, an enemy close): noted, and the walk fights back after this step. (The step goes
            // on: ending it at once, as progress, looped for ever without a move when nothing could be fought, a pack
            // behind a wall in Tal Rasha's tomb.)
            if (player.LifeShare() < lifeAtStart - WholePoints && _monsters.Enemies(player.Position, 12).Any())
                _walker.Value.NoteHitWhileWalking();
            // A monster to fight in range: the step ends there (counted as progress once the character has moved a little), not
            // walked to its end first (a second or two before the first cast).
            _reporter.Where = "walking: looking for a fight";
            if (interrupt is not null && player.Position.DistanceTo(start) >= 2 && interrupt())
                return true;

            _reporter.Where = "walking: potions";
            await _upkeep.Value.DrinkIfNeededAsync(player, cancellationToken).ConfigureAwait(false);
            // (Stepped out of fire meanwhile: the rest of this path may lead back into it. The walk looks again, round it.)
            if (_player.Player().Position.DistanceTo(player.Position) > 4)
                return true;
            _reporter.Where = "walking: the next move";
            // Where the player is on the path (never back; a few steps on at a time, so a later stretch close through a
            // wall at a bend does not count), and the point a tile on from there.
            for (var i = at + 1; i <= Math.Min(last, at + 8); i++)
            {
                if (path[i].DistanceTo(player.Position) <= path[at].DistanceTo(player.Position))
                    at = i;
            }

            _arrival.NoteFirstMove(player.Area, "walking");

            // Not a subtile moved in the last 0.4 s of pressing: the step ends (the character stood 2.5 s pressing move, a dialog or
            // a panel in the way of the keys), and the walk looks again.
            // (Wherever the character came to stand, not only where the step began: after one subtile the rest of the 2.5 s was
            // pressed for nothing, six times in 25 minutes, once with six Storm Casters about them, run3871 20:30:09.)
            // (Not while in an action the game finishes first: the key is not taken then, MoveToAsync's own note.)
            if (player.IsInAction || player.Position != stoodAt)
                (stepStart, stoodAt) = (Now(), player.Position);
            if (Now() - stepStart > StuckAfter)
            {
                if (player.Position != start)
                    return player.Position.DistanceTo(goal) < start.DistanceTo(goal) - 2;
                var panel = _reader.ReadMenus().IsAnyPanelOpen;
                _knownAt = default; // (Nothing to run on along: the way is blocked.)
                // (Why the character stood: logged to find the cause of these stalls.)
                Log(_logger, $"Walk stalled at {player.Position} (mode {player.Mode}) aiming at {AimAlong(path, at, last, player.Position)}: "
                    + $"walkable {_grid.GridHere().IsWalkable(AimAlong(path, at, last, player.Position))}, panel {panel}, "
                    // (Every unit about, an enemy or not: eight seconds pressed against a lane the only way rule did not take for shut, and the character shut in 5 off
                    // their portal; run4436 14:34:45-14:35:19, 29 December 2026.)
                    + $"monsters within 5: {string.Join("/", _reader.ReadMonsters().Where(m => m.Position.DistanceTo(player.Position) <= 5).Select(m => $"{m.Class} {m.Id.Value} mode {m.Mode} at {m.Position.X - player.Position.X},{m.Position.Y - player.Position.Y}"))}, objects within 3: "
                    + $"{string.Join("/", _reader.ReadObjects().Where(o => o.Position.DistanceTo(player.Position) <= 3).Select(o => o.Class))}, "
                    + $"the game's flags on the way: {_grid.StallFlags(player.Position, AimAlong(path, at, last, player.Position))}.");
                Log(_logger, $"Walk stalled: {stallInput(player)}.");
                // (A button the game takes for held keeps every move key from it, as after a film: let go of first.)
                (_input as IButtonHold)?.LetGoOfHeld();
                if (panel)
                    _panels.ClosePanels();
                else
                    // A panel the flags do not show (the mercenary's: open over the left half in Harrogath, the walk
                    // stalled under it three times and the game was left): Space closes every panel, and does nothing
                    // with none open.
                    _input.PressKey(0x20);
                return false;
            }

            _aim.Aim(player.Position, AimAlong(path, at, last, player.Position), aimHeight: 0);
            _input.Press(_keys().ForceMove);
            _knownAt = _pressedAt = Now();
            await _clock.DelayAsync(Pace, "FollowPath", cancellationToken).ConfigureAwait(false);
        }

        return _player.Player().Position.DistanceTo(goal) < start.DistanceTo(goal) - 2;
    }

    // How often the move key is pressed on a walk: about a subtile of running apart.
    private static readonly TimeSpan Pace = TimeSpan.FromMilliseconds(120);

    // So long after the way was last walked or found it is run on along with no new look at what stands on it: about as long as the slowest searches among monsters took (1.3 s).
    private static readonly TimeSpan StillOnIt = TimeSpan.FromSeconds(1.5);

    // When the move key was last pressed on a walk, and when the way walked was last a walk's own.
    private DateTime _pressedAt;
    private DateTime _knownAt;

    /// <summary>
    /// One more press of the move key along the way walked last to <paramref name="target"/>, at the walk's own pace, while the next one is worked out: the character runs on instead of standing. Nothing
    /// once they are off that way, near its end or in the midst of something else, after a stride that was blocked, or when the way walked last led elsewhere.
    /// </summary>
    /// <param name="target">Where the walk goes that the next way is worked out for.</param>
    // (One press at a stride's end, and then none until the next way was found: with many monsters about that took longer than the run to the point aimed at, 242 pauses and 91 s stood
    // while walking in forty minutes, half a second each in the Worldstone Keep with 27 Soul Killers after them; runs 4696 to 4700, 17:36:19-17:36:25, 2 January 2027.)
    // (Between one walk and the next to the same place too, where a run past looks about it: 1.3 s with no key pressed, the same run.)
    public void RunOn(Point target)
    {
        var now = Now();
        if (Route is not { Count: > ShortOfTheEnd } path || path[^1].DistanceTo(target) > StepLength || now - _pressedAt < Pace || now - _knownAt > StillOnIt)
            return;
        var player = _player.Player();
        if (player.IsInAction)
            return;
        var at = Enumerable.Range(0, path.Count).MinBy(i => path[i].DistanceTo(player.Position));
        if (path[at].DistanceTo(player.Position) > ThereWithin || path.Count - 1 - at <= ShortOfTheEnd)
            return;
        _aim.Aim(player.Position, OnwardOf(path, at, player.Position) ?? AimAlong(path, at, path.Count - 1, player.Position), aimHeight: 0);
        _input.Press(_keys().ForceMove);
        _pressedAt = now;
    }

    /// <summary>
    /// Runs straight at <paramref name="point"/> (force move) for up to 2.5 s: true once within 3 of it, or nearer; false
    /// when the character stood 0.4 s before that.
    /// </summary>
    /// <param name="point">Where to.</param>
    /// <param name="cancellationToken">Ends the waits early (no default: the public API keeps one overload with optional parameters).</param>
    // (A point chosen within those 3 is a step wanted, as above: "to another spot", 3 off, was no step at all, and a Druid stood 30 s before Blood Raven with a tombstone
    // between them, their fires stopped by it, three times "moving closer"; run4074 08:31:50-08:32:20, 25 December 2026.)
    public Task<bool> MoveToAsync(Point point, CancellationToken cancellationToken) =>
        RunToAsync(point, _player.Player().Position.DistanceTo(point) <= ThereWithin ? 0 : ThereWithin, cancellationToken);

    // The run, to within so many subtiles of the point; beside it and moving no more (someone stands on it) is there too.
    // (Under way: they run to it already, the key pressed. Exact: one beside it and coming nearer is not there yet, as the next throw ends the walk where they are: seven of twelve steps
    // onto the hammers' way ended 1 to 1.4 off it; run4695 16:50:03-16:53:44, 2 January 2027. But the moment they are on it or go away from it again: the game runs them four to six
    // subtiles for a step of two, and eight of fifteen waited for to stand went past the spot, half a second each; run4698 17:09:51-17:10:02.)
    private async Task<bool> RunToAsync(Point point, int within, CancellationToken cancellationToken, bool underWay = false, bool exact = false)
    {
        bool There(Point at) => at.DistanceTo(point) <= within;
        static bool Walks(MainPlayer player) => player.Mode is 2 or 3 or 6; // (Walking, running, walking in town.)
        // (The game takes no step until the throw, the cast or the blow under way has ended, and forgets the keys pressed meanwhile: a step's whole 0.6 s
        // went by in one throw, and 16 more flew from the same spot past two Burning Dead Archers; run4176 14:43:50, 26 December 2026.)
        if (_player.Player().IsInAction)
            await _clock.UntilAsync(() => !_player.Player().IsInAction, GameFrames.LongestAction, "MoveTo.ActionEnds", cancellationToken).ConfigureAwait(false);
        var start = _player.Player().Position;
        var (nearest, nearestAt) = (double.MaxValue, start);
        bool Ended(MainPlayer at)
        {
            if (There(at.Position))
                return true;
            if (within != 0 || at.Position == start)
                return false;
            var off = at.Position.DistanceTo(point);
            if (!exact || !Walks(at) && !at.IsInAction)
                return off < 2;
            if (nearest < 2 && at.Position != nearestAt && off >= nearest)
                return true;
            if (off < nearest)
                (nearest, nearestAt) = (off, at.Position);
            return false;
        }

        var (began, stoodAt) = (Now(), start);
        // Round a corner the run follows the way, not the line into the wall. (Slayers beyond a rampart of the Arreat Plateau, the way to them
        // through its gate: run at straight, 7.5 s of five walks and 5.2 s of two against the stones, run3973 01:34:57 and 01:36:45, 24 December
        // 2026; 13 such fights of 117 took 49 of the 112 s walked into reach.)
        var grid = _grid.GridHere();
        var way = grid.IsWalkClear(start, point) ? null : ShortWalk.To(grid, start, point, Math.Max(MostRound, start.DistanceTo(point)));
        double Left(Point at) => way is null ? at.DistanceTo(point) : way.Select((p, i) => p.DistanceTo(at) + way.Count - 1 - i).Min();
        Point Onward(Point at) => way is null || grid.IsWalkClear(at, point) ? point
            : way.Skip(1).LastOrDefault(p => p != at && grid.IsWalkClear(at, p)) is var on && on != default ? on : point;
        var (least, nearerAt) = (Left(start), Now());
        // (A cap on a run that ends on their place. Three subtiles take a third of a second; round and round the spot, none ended on it and
        // each took 2.6 s with a pack about them, run3965 00:00:11, 00:02:52, 00:04:02.)
        var shortStep = within == 0;
        var deadline = Now().AddSeconds(shortStep ? 0.6 : 2.5);
        List<string> seen = [$"{start.X},{start.Y}"];
        var pressed = underWay;
        var from = Now();
        string Since() => $"{(Now() - from).TotalMilliseconds:F0} ms";
        HashSet<UnitId> cleared = [];
        while (Now() < deadline)
        {
            var player = _player.Player();
            if (shortStep && player.Position != stoodAt)
                seen.Add($"{player.Position.X},{player.Position.Y} at {Since()}");
            // (Beside it is there too: the game walks on to the spot aimed at.)
            if (Ended(player))
            {
                _shortStepsThere += shortStep ? 1 : 0;
                return true;
            }

            // Not a subtile moved in the last 0.4 s of pressing (against a wall the map does not show, a monster in the way):
            // given up, not pressed for the whole 2.5 s (4.5 s stood "round the wall" in a fight, twice over).
            // (Time in an action the game finishes first (a blow's recovery, a swing) is not time pressing: the key is not
            // taken then. Hit by Sand Warriors and lightning bugs, four of them were given up in 3 s, "could not get closer",
            // each 0.4 s spent flinching, run3681 23:51:50-53.)
            if (player.IsInAction || player.Position != stoodAt)
                (began, stoodAt) = (Now(), player.Position);
            // (Nor to and fro before what blocks them, a subtile now and then and no nearer.)
            var left = Left(player.Position);
            if (player.IsInAction || left <= least - 1)
                (least, nearerAt) = (Math.Min(least, left), Now());
            if (Now() - began > StuckAfter || Now() - nearerAt > NoNearerAfter)
            {
                // (An urn in a narrow passage of the Maggot Lair: nine monsters behind it given up in 25 s, Coldworm among them, each
                // walk up to them against the urn; run3950 20:46:36-20:46:59, 23 December 2026.)
                if (ClearTheWay is { } clear && await clear(Between(player.Position, Onward(player.Position)), cleared, cancellationToken).ConfigureAwait(false))
                {
                    (began, stoodAt, deadline) = (Now(), _player.Player().Position, Now().AddSeconds(2.5));
                    (least, nearerAt) = (Left(stoodAt), Now());
                    continue;
                }

                if (ThrowBack is { } push && Blocker(player.Position, Onward(player.Position), _monsters.Enemies(player.Position, BlocksWithin).Where(m => !cleared.Contains(m.Id))) is { } who
                    && await push(who, cancellationToken).ConfigureAwait(false))
                {
                    cleared.Add(who.Id);
                    (began, stoodAt, deadline) = (Now(), _player.Player().Position, Now().AddSeconds(2.5));
                    (least, nearerAt) = (Left(stoodAt), Now());
                    continue;
                }

                return player.Position.DistanceTo(point) < start.DistanceTo(point) - 2;
            }

            await _upkeep.Value.DrinkIfNeededAsync(player, cancellationToken).ConfigureAwait(false);
            // A short step is one press, and another only once they stand: the aim is from where they stood, and pressed again as they run it
            // lands as much further on as they have moved since. (One step off the spot, six past it and still running: run3966 00:13:34.)
            if (shortStep && pressed && Walks(player))
            {
                await _clock.UntilAsync(() => _player.Player() is var now && (Ended(now) || !Walks(now)), TimeSpan.FromMilliseconds(120), "MoveTo",
                    cancellationToken).ConfigureAwait(false);
                continue;
            }

            pressed = true;
            var on = _aim.Aim(player.Position, Onward(player.Position), aimHeight: 0);
            _input.Press(_keys().ForceMove);
            // (In which mode they were as it was pressed, how far from their feet on the screen, and where they had got to once the game had it.)
            if (shortStep && _aim.ToScreen(player.Position, player.Position) is var feet)
                seen.Add($"pressed in mode {player.Mode} at {Since()}, {on.X - feet.X},{on.Y - feet.Y} from their feet, then at {_player.Player().Position.X},{_player.Player().Position.Y}");
            // (What the game had under the cursor as it took the key, for the line below: it may walk to that instead.)
            if (shortStep && _reader.ReadHover() is { } under)
                seen.Add($"on {under.Type} {under.Id.Value}{(_monsters.Enemies(player.Position, 10).FirstOrDefault(m => m.Id == under.Id) is { } it ? $" ({it.Class} at {it.Position.X},{it.Position.Y})" : "")}");
            // (The key's pace, 120 ms, ended the moment the character is there.)
            await _clock.UntilAsync(() => _player.Player() is var now && Ended(now), TimeSpan.FromMilliseconds(120), "MoveTo", cancellationToken).ConfigureAwait(false);
        }

        if (shortStep)
        {
            var about = _monsters.Enemies(start, 6).Select(m => $"{m.Class} {m.Position.X},{m.Position.Y}");
            Log(_logger, $"The short step to {point.X},{point.Y} did not get there: {string.Join(", ", seen)}, their mode {_player.Player().Mode}; about them {string.Join(", ", about)}. ({++_shortStepsMissed} missed, {_shortStepsThere} there.)");
        }

        return _player.Player().Position.DistanceTo(point) < start.DistanceTo(point) - (shortStep ? 0 : 2);
    }

    // The short steps that ended on their spot and those that did not, for the line above.
    private int _shortStepsThere, _shortStepsMissed;

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
