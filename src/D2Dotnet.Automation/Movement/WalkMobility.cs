using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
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
/// straight at a spot; a step that does not move her ends early.
/// </summary>
public sealed partial class WalkMobility : IMobility, IStraightWalk
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what she does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    /// <summary>Subtiles in a tile: how far ahead on the path each move aims.</summary>
    public const int TileSubtiles = 5;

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
    /// <param name="player">Her, read afresh at a safe point.</param>
    /// <param name="aim">The aim at the window.</param>
    /// <param name="grid">The level's grid where she stands, and the game's flags on a stalled step.</param>
    /// <param name="monsters">The enemies near her (a hit on the way, a stall's count).</param>
    /// <param name="walker">The walk along the level's paths (through Lazy: the walker walks through this), and the hit noted on the way.</param>
    /// <param name="upkeep">The survival check between the steps (through Lazy: the town portals it reaches move through this).</param>
    /// <param name="arrival">The first move after an arrival, logged once an area.</param>
    /// <param name="stalls">What the game made of the input when a step stalls.</param>
    /// <param name="panels">The panels closed when a stall finds one open.</param>
    /// <param name="input">The keys.</param>
    /// <param name="keys">The game's key bindings (read once, read again after binding skills).</param>
    /// <param name="reader">The panels and objects at a stall.</param>
    /// <param name="clock">The waits and the times.</param>
    /// <param name="reporter">Where in the walk she is (for the hang probe).</param>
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
        if (context.IsStraight)
            return await MoveToAsync(to, cancellationToken).ConfigureAwait(false);
        await _walker.Value.WalkToAsync(_grid.GridHere(), to, arriveWithin: 2, fight: false, cancellationToken: cancellationToken).ConfigureAwait(false);
        return _player.Player().Position.DistanceTo(to) <= 2;
    }

    /// <summary>Shows <paramref name="path"/> as the path walked (the overlay's trail).</summary>
    public void ShowRoute(IReadOnlyList<Point> path)
    {
        ArgumentNullException.ThrowIfNull(path);
        (Route, RouteAt) = (path, Now());
    }

    /// <summary>
    /// Walks along <paramref name="path"/> (from the player) to its point <paramref name="upTo"/> steps on: every move
    /// aims one tile ahead of where the player is on the path, so the character keeps to the path (round corners and
    /// walls as the search found it) instead of the game's own way to a farther point. True when it got there, or at
    /// least nearer, within 2.5 seconds.
    /// </summary>
    /// <param name="path">The path, from her.</param>
    /// <param name="upTo">How many steps along it this step goes.</param>
    /// <param name="interrupt">A monster to fight in range: the step ends there once she has moved a little.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<bool> FollowPathAsync(IReadOnlyList<Point> path, int upTo, Func<bool>? interrupt = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        return await FollowPathCore(path, upTo, interrupt, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>How near a point <see cref="MoveToAsync(Point, CancellationToken)"/> counts as reached, in subtiles.</summary>
    internal const int ThereWithin = 3;

    // How near the way's end she must be for its last steps, blocked in the game, to count as there: a warp is clicked from
    // this near.
    private const int NearTheEnd = 8;

    // True when the game's own collision blocks walking on the path's next steps (her own cell left out): the map opened
    // them, the game will not walk them.
    private bool GameBlocksTheWay(IReadOnlyList<Point> path, int at)
    {
        var grid = _grid.GridHere();
        for (var i = at + 1; i < Math.Min(path.Count, at + 1 + TileSubtiles); i++)
        {
            if (grid.LiveFlags(path[i]) is { } flags && (flags & CollisionMap.BlockWalking) != 0)
                return true;
        }

        return false;
    }

    // How near a step's goal short of the path's end counts as reached.
    private const int ShortOfTheEnd = 4;

    // (Run with no panel of its own: the walk that follows a path tells its step.)

    // (A mark with no words of its own before each stride, where the run it is in may stop it.)
    private async Task<bool> FollowPathCore(IReadOnlyList<Point> path, int upTo, Func<bool>? interrupt, CancellationToken cancellationToken)
    {
        (Route, RouteAt) = (path, Now());
        var last = Math.Min(upTo, path.Count - 1);
        var start = _player.Player().Position;
        // A goal already within reach of her counts as reached before a move, and the step ends at once with no move and
        // no wait: round a corner (no clear line for the move on) the walk looked again from the same spot for five
        // minutes, Catacombs Level 2, run3671 22:21-22:26 ("moving to (22662,6529), 23 steps left, at (22664,6532)").
        // So the goal is the first point of the path farther on than that.
        while (last < path.Count - 1 && start.DistanceTo(path[last]) <= ShortOfTheEnd)
            last++;
        var goal = path[last];
        var lifeAtStart = _player.Player().GetStat(StatId.Life) ?? 0;
        var stepStart = Now();
        // (The game's reads of the cursor and keys at the step's start: a stall logs them again, to see whether the game
        // still asks for the cursor.)
        var stallInput = _stalls.Watch();
        var deadline = Now().AddSeconds(2.5);
        var at = 0;
        // A step's goal short of the path's end counts reached 4 off, so the next step's move comes while she still walks
        // (reached at 2, she stopped there each step: half a second idle each).
        var reachedWithin = last < path.Count - 1 ? ShortOfTheEnd : 2;
        while (Now() < deadline)
        {
            await Steps.MarkAsync(new Checkpoint(""), cancellationToken).ConfigureAwait(false);
            var player = _player.Player();
            if (player.Position.DistanceTo(goal) <= reachedWithin)
            {
                // Short of the path's end: one more move a step further on along it (in a straight line from her), so she
                // runs on while the walk looks round between steps (the last move aimed at this goal, 4 off: she
                // stopped there whenever the look took longer, half a second standing a step).
                if (last < path.Count - 1 && path[Math.Min(last + StepLength, path.Count - 1)] is var on
                    && _grid.GridHere().IsLineClear(player.Position, on))
                {
                    _aim.Aim(player.Position, on, aimHeight: 0);
                    _input.Press(_keys().ForceMove);
                }

                return true;
            }

            // Hit on the way (life down, an enemy close): noted, and the walk fights back after this step. (The step goes
            // on: ending it at once, as progress, looped for ever without a move when nothing could be fought, a pack
            // behind a wall in Tal Rasha's tomb.)
            if ((player.GetStat(StatId.Life) ?? 0) < lifeAtStart && _monsters.Enemies(player.Position, 12).Any())
                _walker.Value.NoteHitWhileWalking();
            // A monster to fight in range: the step ends there (counted as progress once she has moved a little), not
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

            // Not a subtile moved after 0.4 s of pressing: the step ends (she stood 2.5 s pressing move, a dialog or a
            // panel in the way of the keys), and the walk looks again.
            // (Not while in an action the game finishes first: the key is not taken then, MoveToAsync's own note.)
            if (player.IsInAction)
                stepStart = Now();
            if (Now() - stepStart > TimeSpan.FromMilliseconds(400) && player.Position == start)
            {
                var panel = _reader.ReadMenus().IsAnyPanelOpen;
                // (Why she stood: logged to find the cause of these stalls.)
                Log(_logger, $"Walk stalled at {player.Position} (mode {player.Mode}) aiming at {path[Math.Min(at + TileSubtiles, last)]}: "
                    + $"walkable {_grid.GridHere().IsWalkable(path[Math.Min(at + TileSubtiles, last)])}, panel {panel}, "
                    + $"monsters within 3: {_monsters.Enemies(player.Position, 3).Count()}, objects within 3: "
                    + $"{string.Join("/", _reader.ReadObjects().Where(o => o.Position.DistanceTo(player.Position) <= 3).Select(o => o.Class))}, "
                    + $"the game's flags on the way: {_grid.StallFlags(player.Position, path[Math.Min(at + TileSubtiles, last)])}.");
                Log(_logger, $"Walk stalled: {stallInput(player)}.");
                if (panel)
                    _panels.ClosePanels();
                else
                    // A panel the flags do not show (the mercenary's: open over the left half in Harrogath, the walk
                    // stalled under it three times and the game was left): Space closes every panel, and does nothing
                    // with none open.
                    _input.PressKey(0x20);
                return false;
            }

            // The end of the way inside what the game does not walk onto (a warp's or an object's own cells, which the map
            // opens for the way to reach it): as near as she gets, the walk is over. (Pressed against the brazier-lit entrance
            // of a tomb for 3.8 s and again 3.6 s, the game's flags on the way 0x400, 0x400, before the warp was clicked from
            // where she stood: run3685 00:50:00-08.)
            if (last == path.Count - 1 && player.Position.DistanceTo(path[^1]) <= NearTheEnd
                && GameBlocksTheWay(path, at))
                return true;

            _aim.Aim(player.Position, path[Math.Min(at + TileSubtiles, last)], aimHeight: 0);
            _input.Press(_keys().ForceMove);
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(120), "FollowPath", cancellationToken).ConfigureAwait(false);
        }

        return _player.Player().Position.DistanceTo(goal) < start.DistanceTo(goal) - 2;
    }

    /// <summary>
    /// Runs straight at <paramref name="point"/> (force move) for up to 2.5 s: true once within 3 of it, or nearer; false
    /// when not a subtile moved after 0.4 s.
    /// </summary>
    /// <param name="point">Where to.</param>
    /// <param name="cancellationToken">Ends the waits early (no default: the public API keeps one overload with optional parameters).</param>
    public async Task<bool> MoveToAsync(Point point, CancellationToken cancellationToken)
    {
        var start = _player.Player().Position;
        var began = Now();
        var deadline = Now().AddSeconds(2.5);
        while (Now() < deadline)
        {
            var player = _player.Player();
            if (player.Position.DistanceTo(point) <= ThereWithin)
                return true;
            // Not a subtile moved after 0.4 s of pressing (against a wall the map does not show, a monster in the way):
            // given up, not pressed for the whole 2.5 s (4.5 s stood "round the wall" in a fight, twice over).
            // (Time in an action the game finishes first (a blow's recovery, a swing) is not time pressing: the key is not
            // taken then. Hit by Sand Warriors and lightning bugs, four of them were given up in 3 s, "could not get closer",
            // each 0.4 s spent flinching, run3681 23:51:50-53.)
            if (player.IsInAction)
                began = Now();
            if (Now() - began > TimeSpan.FromMilliseconds(400) && player.Position == start)
                return false;
            await _upkeep.Value.DrinkIfNeededAsync(player, cancellationToken).ConfigureAwait(false);
            _aim.Aim(player.Position, point, aimHeight: 0);
            _input.Press(_keys().ForceMove);
            // (The key's pace, 120 ms, ended the moment she is there.)
            await _clock.UntilAsync(() => _player.Player().Position.DistanceTo(point) <= ThereWithin, TimeSpan.FromMilliseconds(120), "MoveTo", cancellationToken).ConfigureAwait(false);
        }

        return _player.Player().Position.DistanceTo(point) < start.DistanceTo(point) - 2;
    }

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
