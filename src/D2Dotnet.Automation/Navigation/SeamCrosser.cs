using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// Stage 31 of the architecture's migration: the SampleBot's Bot.CrossSeam, SeamWalkable, MainRegion and DistanceToOtherLevel
// (Bot.Travel.cs), with their caches (_walkableSeams, _mainRegions), moved verbatim with their comments. The seams that
// found no way through on foot (_failedSeams) are the NavigationMemory's since stage 32, kept by the Traveler's RouteLeg.
// What changed: the act's map was the seam's then (Bot.Act); the wait for the area is the IAreaTransitionWaiter's.
// Stage 61: CrossAsync, the walk and the wait awaited, a token passed down; nothing else changed.
// Stage 69 (step 12): the ILegacyNavigation seam is retired: the act's map is the IActMap (the ActMapCache).

/// <summary>Walks over the border between two levels that touch (no warp between them).</summary>
public sealed class SeamCrosser
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    /// <summary>Runs over the border past the monsters where that is worth it (null: never).</summary>
    public RunPast? Past { get; init; }

    private readonly HeartbeatPlayer _player;
    private readonly IActMap _act;
    private readonly Wolverine.IMessageBus _bus;
    private readonly IAreaTransitionWaiter _transitions;
    private readonly ILogger _logger;

    // Seams found walkable or not, by act seed, from and to.
    private readonly Dictionary<(uint Seed, AreaId From, AreaId To), bool> _walkableSeams = [];

    // The largest walkable part of each level (world subtiles), by act seed and level.
    private readonly Dictionary<(uint Seed, Difficulty Difficulty, AreaId Area), HashSet<Point>> _mainRegions = [];

    /// <summary>A crosser that walks with walks sent on <paramref name="bus"/>.</summary>
    /// <param name="player">Them, read afresh at a safe point (stage 69, step 8: was the ILegacyMovement seam's).</param>
    /// <param name="act">The act's map.</param>
    /// <param name="bus">The walk over the border.</param>
    /// <param name="transitions">The wait for the game to say the character is in.</param>
    /// <param name="logger">The log lines.</param>
    public SeamCrosser(HeartbeatPlayer player, IActMap act, Wolverine.IMessageBus bus, IAreaTransitionWaiter transitions,
        ILogger<SeamCrosser>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(transitions);
        (_player, _act, _bus, _transitions) = (player, act, bus, transitions);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    private MainPlayer Player() => _player.Player();

    /// <summary>True when a walk leads from the main part of the step's level into the main part of the next.</summary>
    public bool IsWalkable(RouteStep step)
    {
        var act = _act.Act;
        var key = (act.Seed, step.From.Id, step.To.Id);
        if (_walkableSeams.TryGetValue(key, out var known))
            return known;
        var (from, to) = (MainRegion(step.From), MainRegion(step.To));
        var grid = new MapGrid(step.From, step.To);
        var walkable = from.Count == 0 || to.Count == 0
                       || grid.FindPathTo(from.First(), p => to.Contains(p)) is not null;
        return _walkableSeams[key] = walkable;
    }

    /// <summary>
    /// The level's largest walkable part, its subtiles reached from one another on foot (steps as the path search takes
    /// them): small pockets walled off from the rest are left out.
    /// </summary>
    public IReadOnlySet<Point> MainRegion(MapLevel level)
    {
        ArgumentNullException.ThrowIfNull(level);
        var act = _act.Act;
        var key = (act.Seed, act.Difficulty, level.Id);
        if (_mainRegions.TryGetValue(key, out var known))
            return known;
        // (The flood fill moved to D2Dotnet.Maps.MapGrid.LargestRegion, stage 11.)
        var bounds = Rect.FromEdges(level.Bounds.Left * 5, level.Bounds.Top * 5, level.Bounds.Right * 5, level.Bounds.Bottom * 5);
        return _mainRegions[key] = new MapGrid(level).LargestRegion(bounds);
    }

    /// <summary>
    /// Walks into the next level: along the shortest path to the first of its subtiles that is a little way past the
    /// border (searched outwards from the player, so a fenced town is entered through its gate), until the game says
    /// the player is there. Throws the Stuck when no way leads in.
    /// </summary>
    /// <remarks>Steps with awaited checkpoints (.claude/rules/flow-and-interrupts.md): the walk's own marks are its checkpoints.</remarks>
    public async Task CrossAsync(RouteStep step, bool fight, CancellationToken cancellationToken = default)
    {
        for (var again = 0; !await TryCrossAsync(step, fight, again < MostAgain, cancellationToken).ConfigureAwait(false); again++)
            NavigationLog.Line(_logger, $"The walk into {step.To.Id} ended on its way, at {Player().Position}: on from there.");
    }

    // How often a walk that ended on its way is gone on with, and how far from its end it is on its way still.
    private const int MostAgain = 5, OnItsWay = 12;

    // Whether the crossing is over: false for a walk that ended on its way, to go on from where the character is.
    private async Task<bool> TryCrossAsync(RouteStep step, bool fight, bool mayGoOn, CancellationToken cancellationToken)
    {
        var grid = new MapGrid(step.From, step.To);
        // Into the level's main walkable part, not the nearest spot past the border: the Great Marsh's nearest is a
        // pocket walled off from the rest (the game's collision the same as the map's), and every walk on from it found
        // no path; three new games in a row on the same seed. The nearest spot only when no way leads into the main part.
        var main = MainRegion(step.To);
        var path = grid.FindPathTo(Player().Position, p => grid.LevelAt(p) == step.To && DistanceToOtherLevel(grid, step.To, p) >= 6 && main.Contains(p))
                   ?? grid.FindPathTo(Player().Position, p => grid.LevelAt(p) == step.To && DistanceToOtherLevel(grid, step.To, p) >= 6);
        // No way into the level from here at all (the Spider Forest into the Flayer Jungle): stuck, not a stop, so the
        // route goes round by another level.

        if (path is null)
            throw new NavigationStuckException($"No way from {Player().Position} into {step.To.Id}.");
        var inside = path[^1];
        // (Driven out of the Outer Steppes in Hell, and fought through them again for two minutes, the mercenary worn down on the way, as only warps and waypoints were run to; run4377
        // 20:24:28-20:26:29, 28 December 2026.)
        bool Across() => Player().Area == step.To.Id;
        if (fight && Past is { } past)
            await past.OrFightAsync(grid, inside, 4, step.To.Id.ToString(), Across, cancellationToken: cancellationToken).ConfigureAwait(false);
        else
            await _bus.InvokeAsync(new Navigation.WalkTo(grid, inside, ArriveWithin: 4, fight, Until: Across), cancellationToken).ConfigureAwait(false);
        // (A walk ends where the character steps over another border: back over the one they had come by, by a step back in a fight beside it. The game was waited for 3 s then, 260 steps from
        // the City of the Damned, and the character went home from a crossing just begun; run4471 23:31:17-23:31:20, 29 December 2026.)
        if (mayGoOn && !Across() && Player() is var here && here.Position.DistanceTo(inside) > OnItsWay && await BackInAsync(step, cancellationToken).ConfigureAwait(false))
            return false;
        if (Player().Area != step.To.Id && !await _transitions.WaitForAreaAsync(step.To.Id, seconds: 3, cancellationToken).ConfigureAwait(false))
        {
            // Into another level on the way (back over a border close by: the Monastery Gate's to the Tamoe
            // Highland): the route starts again from there.
            if (Player().Area != step.From.Id)
            {
                NavigationLog.Line(_logger, $"Crossed into {Player().Area} instead of {step.To.Id}; finding the way from there.");
                return true;
            }

            throw new NavigationStuckException($"Walked to {inside} but the game does not say the player is in {step.To.Id}.");
        }

        return true;
    }

    // Whether the character stands in the level crossed: in it, or a step over the border behind them and back in it by a short walk.
    private async Task<bool> BackInAsync(RouteStep step, CancellationToken cancellationToken)
    {
        if (Player() is var here && here.Area != step.From.Id && _act.Act.Levels.FirstOrDefault(l => l.Id == here.Area) is { } behind && behind != step.To)
        {
            var both = new MapGrid(behind, step.From);
            if (both.FindPathTo(here.Position, p => both.LevelAt(p) == step.From && DistanceToOtherLevel(both, step.From, p) >= 3, maxLength: OnItsWay) is { } back)
                await _bus.InvokeAsync(new Navigation.WalkTo(both, back[^1], ArriveWithin: 2, Fight: false, Until: () => Player().Area == step.From.Id), cancellationToken).ConfigureAwait(false);
        }

        return Player().Area == step.From.Id;
    }

    /// <summary>How far a point is from the nearest subtile that is not in the level (up to 20), along the four axes.</summary>
    public static int DistanceToOtherLevel(MapGrid grid, MapLevel level, Point p)
    {
        ArgumentNullException.ThrowIfNull(grid);
        for (var d = 1; d <= 20; d++)
        {
            foreach (var (dx, dy) in new[] { (d, 0), (-d, 0), (0, d), (0, -d) })
            {
                if (grid.LevelAt(new Point(p.X + dx, p.Y + dy)) != level)
                    return d;
            }
        }

        return 20;
    }
}
