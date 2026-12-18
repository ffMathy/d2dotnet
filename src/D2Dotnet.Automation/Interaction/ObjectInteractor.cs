using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Interaction;

// Stage 33 of the architecture's migration: the SampleBot's Bot.UseObject and PresetPosition (Bot.Objects.cs), moved verbatim
// with their comments. The walk up to the object is the Walker's, the click through memory, the act's map, the
// retreat and the failure were the seam's, and the doors, warps, waypoints and town portals reached it through their seams'
// UseObject (ILegacyNavigation, ILegacyTownPortal), which the bot forwarded here: the walk opens doors with it and this
// walks, so one of the two must be reached late (section 12.2, stage 33's departures).
// Stage 69 (step 12): the ILegacyNavigation seam is retired. The act's map is the IActMap (the ActMapCache), the retreat
// the IWalkState's, the click on a unit the IUnitClicks' ClickAsync (the UnitRef the bot made of the seam's arguments) and
// the failure the ProofTrail's; the doors, warps, waypoints and portals take it as IObjectUse, through Lazy.
// Stage 69 (step 13): the ILegacyTownPortal seam is retired too: the town portals take it as IObjectUse, through Lazy
// (TownPortalRoles.Objects), as the doors and warps do.

internal static partial class InteractionLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    public static partial void Line(ILogger logger, string line);
}

/// <summary>The objects she uses: walked up to, clicked through the game's memory, and what the click should do waited for.</summary>
public sealed class ObjectInteractor : IObjectUseSteps, IObjectTouch
{
    private RoutineRunner? _runner;

    /// <summary>
    /// Runs this one's routines when they are not nested in another's: the one runner from dependency injection, which
    /// tells the panel what she does from the routines' marks (.claude/rules/flow-and-interrupts.md). Left unset, one of
    /// its own.
    /// </summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(); init => _runner = value; }

    private readonly HeartbeatPlayer _player;
    private readonly IFieldUpkeep _upkeep;
    private readonly IPlayerGrid _grid;
    private readonly IActMap _act;
    private readonly IWalkState _walk;
    private readonly IUnitClicks _clicks;
    private readonly ProofTrail _proof;
    private readonly IWalker _walker;
    private readonly GameReader _reader;
    private readonly GameDatabase _data;
    private readonly IGameClock _clock;
    private readonly ILogger _logger;

    /// <summary>Objects used through <paramref name="clicks"/>.</summary>
    /// <param name="player">Her, read afresh at a safe point.</param>
    /// <param name="upkeep">The survival check between the steps.</param>
    /// <param name="grid">The level's grid where she stands.</param>
    /// <param name="act">The act's map (where the level places an object).</param>
    /// <param name="walk">The retreat (nothing fought on the way).</param>
    /// <param name="clicks">The click on the object, through the game's memory.</param>
    /// <param name="proof">The failure, pictured.</param>
    /// <param name="walker">The walk up to an object.</param>
    /// <param name="reader">The objects in sight.</param>
    /// <param name="data">The objects' selection boxes.</param>
    /// <param name="clock">The wait for what the click should do.</param>
    /// <param name="logger">The log lines.</param>
    public ObjectInteractor(HeartbeatPlayer player, IFieldUpkeep upkeep, IPlayerGrid grid, IActMap act, IWalkState walk, IUnitClicks clicks, ProofTrail proof, IWalker walker,
        GameReader reader, GameDatabase data, IGameClock clock, ILogger<ObjectInteractor>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(upkeep);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(clicks);
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(walker);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(clock);
        (_player, _act, _walk, _clicks, _proof, _walker, _reader, _data, _clock) = (player, act, walk, clicks, proof, walker, reader, data, clock);
        (_upkeep, _grid) = (upkeep, grid);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    private MainPlayer Player() => _player.Player();

    private void Log(string line) => InteractionLog.Line(_logger, line);

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    /// <summary>Where the player's level places an object (its first preset of that class), in world subtiles; null when it has none.</summary>
    // (The lookup moved to D2Dotnet.Maps.MapLevel.FindPreset, stage 11.)
    public Point? PresetPosition(ObjectId objectClass, AreaId? area = null) => _act.Act[area ?? Player().Area].FindPreset(objectClass);

    /// <summary>
    /// Walks up to the nearest object of the class (it must be in sight), and clicks it once the game says it is under
    /// the cursor; then waits up to 3 seconds for <paramref name="until"/>. False when there is no such object or it
    /// could not be clicked.
    /// </summary>
    public Task<bool> UseObjectAsync(ObjectId objectClass, Func<bool>? until = null, UnitId? only = null, CancellationToken cancellationToken = default) =>
        UseAsync(objectClass, until, only, Sides, ClicksFromOneSide, cancellationToken);

    /// <summary>
    /// <see cref="UseObjectAsync"/> as a routine (.claude/rules/flow-and-interrupts.md): a mark before the walk to where the
    /// level places it, before each side she comes at it from and before each click; <paramref name="used"/> says at its end
    /// whether it did what <paramref name="until"/> waits for.
    /// </summary>
    /// <param name="objectClass">The kind of object.</param>
    /// <param name="used">Set at the end: true when it was used.</param>
    /// <param name="until">What using it brings about; null: the click is enough.</param>
    /// <param name="only">That one object of the kind, when given.</param>
    public Routine Use(ObjectId objectClass, StrongBox<bool> used, Func<bool>? until = null, UnitId? only = null)
    {
        ArgumentNullException.ThrowIfNull(used);
        return Routines.Do("", cancellationToken => UseCore(objectClass, until, only, Sides, ClicksFromOneSide, used, cancellationToken));
    }

    // (Run to its end: the marks tell nobody, as the walk and the clicks tell the panel their own steps.)

    // What a player calls it ("the Waypoint", "the Chest"), from the game's strings; its kind's name without them.
    private string NameOf(ObjectId objectClass) => _data.Localization.NameOf(objectClass);

    /// <inheritdoc/>
    /// <remarks>
    /// One click: at the Cairn Stones each stone out of its turn took ten (five sides, two clicks each), some 12 s a stone
    /// and two minutes a round, with nothing to bring (run2942, 19:29-19:31, 16 December 2026).
    /// </remarks>
    public Task<bool> TouchObjectAsync(ObjectId objectClass, Func<bool> until, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(until);
        return UseAsync(objectClass, until, only: null, sides: 1, clicksFromOneSide: 1, cancellationToken);
    }

    // The sides she comes at an object from before giving up on it.
    private const int Sides = 5;

    private async Task<bool> UseAsync(ObjectId objectClass, Func<bool>? until, UnitId? only, int sides, int clicksFromOneSide, CancellationToken cancellationToken)
    {
        var used = new StrongBox<bool>();
        await Runner.RunAsync(Routines.Do("", ct => UseCore(objectClass, until, only, sides, clicksFromOneSide, used, ct)), cancellationToken: cancellationToken).ConfigureAwait(false);
        return used.Value;
    }

    private async Task UseCore(ObjectId objectClass, Func<bool>? until, UnitId? only, int sides, int clicksFromOneSide, StrongBox<bool> used,
        CancellationToken cancellationToken)
    {
        var name = NameOf(objectClass);
        var walked = false;
        for (var attempt = 0; attempt < sides; attempt++)
        {
            var player = Player();
            await _upkeep.DrinkIfNeededAsync(player, cancellationToken).ConfigureAwait(false);
            // (That one object when asked: of two doors of a kind, the far one must not get the near one's clicks.)
            if (_reader.ReadObjects().Where(o => o.Class == objectClass && (only is null || o.Id == only)).MinBy(o => player.Position.DistanceTo(o.Position)) is not { } target)
            {
                // Not in sight yet: walk to where the level places it, then look again.
                // (The walk is not one of the sides: looked again from the same first side.)
                if (!walked && attempt == 0 && PresetPosition(objectClass) is { } preset)
                {
                    await Runner.Scope.MarkAsync($"walking to where the {name} stands", cancellationToken).ConfigureAwait(false);
                    await _walker.WalkToAsync(_grid.GridHere(), preset, arriveWithin: 6, fight: !_walk.Retreating,
                        until: () => _reader.ReadObjects().Any(o => o.Class == objectClass && Player().Position.DistanceTo(o.Position) < 15), cancellationToken: cancellationToken).ConfigureAwait(false);
                    (walked, attempt) = (true, -1);
                    continue;
                }

                _proof.Failure($"No {objectClass} in sight.");
                return;
            }
            if (attempt > 0)
            {
                await Runner.Scope.MarkAsync($"coming at the {name} from another side", cancellationToken).ConfigureAwait(false);
                // Something (an NPC, a monster) stood in front of it: come at it from another side.
                await ToAnotherSideAsync(target, attempt - 1, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await Runner.Scope.MarkAsync($"going up to the {name}", cancellationToken).ConfigureAwait(false);
                await UpToAsync(target, player, cancellationToken).ConfigureAwait(false);
            }

            for (var click = 0; click < clicksFromOneSide; click++)
            {
                await Runner.Scope.MarkAsync($"clicking the {name}", cancellationToken).ConfigureAwait(false);
                await StandAsync(cancellationToken).ConfigureAwait(false);
                var (began, before) = (Now(), Player());
                if (!await ClickAsync(target, cancellationToken).ConfigureAwait(false))
                {
                    Log($"The {target.Class} at {target.Position} was never under the cursor (try {attempt + 1}).");
                    break;
                }

                if (until is null || await UsedAsync(until, began, cancellationToken).ConfigureAwait(false) is not { } nothing)
                {
                    used.Value = true;
                    return;
                }
                // (What the click met, to tell why it did nothing.)
                var (after, menus) = (Player(), _reader.ReadMenus());
                Log($"The click on the {target.Class} did nothing ({nothing}, {(Now() - began).TotalMilliseconds:0} ms): her mode {before.Mode} at the click and {after.Mode} now, "
                    + $"{before.Position.DistanceTo(target.Position):F0} away then and {after.Position.DistanceTo(target.Position):F0} now, hovered {_reader.ReadHover()?.ToString() ?? "nothing"}, "
                    + $"{(menus.IsAnyPanelOpen ? "a panel open" : "no panel open")}, the {target.Class}'s mode {target.Mode} -> {_reader.ReadObjects().FirstOrDefault(o => o.Id == target.Id)?.Mode.ToString() ?? "gone"}.");
            }
        }
    }

    // Until she stands, the steps of the walk here over: clicked while she still ran, Lut Gholein's waypoint was only run
    // onto (2 away at the click, on it a moment later, 09:56:57 of 2026-12-14), and nothing opened; once she stood, the same
    // click opened it at once. (Half a second at the most: a blow or a curse can hold her in another mode.)
    private async Task StandAsync(CancellationToken cancellationToken)
    {
        var until = Now() + Steps;
        while (!Player().IsIdle && Now() < until)
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(15), "UseObject.Stand", cancellationToken).ConfigureAwait(false);
    }

    private static readonly TimeSpan Steps = TimeSpan.FromMilliseconds(500);

    // The clicks one spot gets before she comes at it from another side.
    private const int ClicksFromOneSide = 2;

    // A use that did not begin within this of its click (the click itself takes some 300 ms of it) never does; one over for
    // this long without what it should bring brings nothing more; and the longest one lasts.
    private static readonly TimeSpan UseBegins = TimeSpan.FromMilliseconds(700), UseOver = TimeSpan.FromMilliseconds(700), UseLasts = TimeSpan.FromSeconds(4);

    // Until what the use should bring is there (null), or it is clear that it will not be (why). (Four seconds were waited
    // whatever she did: at Lut Gholein's waypoint, 09:31:31 of 2026-12-14, she stood idle for all of them, the click lost.)
    private async Task<string?> UsedAsync(Func<bool> until, DateTime began, CancellationToken cancellationToken)
    {
        DateTime? over = null;
        var acted = false;
        while (!until())
        {
            var now = Now();
            if (!Player().IsIdle)
                (acted, over) = (true, null);
            else if (acted)
                over ??= now;
            if (!acted && now - began >= UseBegins)
                return "she never moved for it";
            if (over is { } since && now - since >= UseOver)
                return "she moved, and it brought nothing";
            if (now - began >= UseLasts)
                return "she is still at it";
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(25), "UseObject", cancellationToken).ConfigureAwait(false);
        }

        return null;
    }

    // How long after a click her blow may take to begin, how long one lasts at most, and how long the game takes to say so.
    private static readonly TimeSpan BlowBegins = TimeSpan.FromMilliseconds(400), BlowLasts = TimeSpan.FromSeconds(2), Told = TimeSpan.FromSeconds(1);

    /// <inheritdoc/>
    /// <remarks>
    /// The next click goes as soon as her own blow is over (she stands idle again), not after a wait for what only the last
    /// one does: the orb and the forge took their blows with four seconds and a walk to another side between them.
    /// </remarks>
    public async Task<bool> StrikeObjectAsync(ObjectId objectClass, Func<bool> done, int maxStrikes = 8, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(done);
        var (missed, blows) = (0, 0);
        for (var click = 0; click < maxStrikes && !done(); click++)
        {
            var player = Player();
            await _upkeep.DrinkIfNeededAsync(player, cancellationToken).ConfigureAwait(false);
            if (_reader.ReadObjects().Where(o => o.Class == objectClass).MinBy(o => player.Position.DistanceTo(o.Position)) is not { } target)
            {
                _proof.Failure($"No {objectClass} in sight.");
                return false;
            }

            if (click == 0)
                await UpToAsync(target, player, cancellationToken).ConfigureAwait(false);
            var began = Now();
            if (!await ClickAsync(target, cancellationToken).ConfigureAwait(false))
            {
                Log($"The {target.Class} at {target.Position} was never under the cursor (click {click + 1}): from another side.");
                await ToAnotherSideAsync(target, missed++, cancellationToken).ConfigureAwait(false);
                continue;
            }

            var mode = await BlowOverAsync(done, began, cancellationToken).ConfigureAwait(false);
            Log($"Blow {++blows} at the {target.Class}: {(Now() - began).TotalMilliseconds:0} ms, her mode {(mode is { } m ? $"{m}" : "idle throughout")}, the {target.Class}'s "
                + $"{target.Mode} -> {_reader.ReadObjects().FirstOrDefault(o => o.Id == target.Id)?.Mode.ToString() ?? "gone"}{(done() ? ", done" : "")}.");
        }

        var deadline = Now() + Told;
        while (!done() && Now() < deadline)
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(25), "StrikeObject.Told", cancellationToken).ConfigureAwait(false);
        return done();
    }

    // Until her blow is over (or what it should do is done): the mode it was struck in, or null when none was seen.
    private async Task<uint?> BlowOverAsync(Func<bool> done, DateTime began, CancellationToken cancellationToken)
    {
        uint? struck = null;
        while (!done())
        {
            var her = Player();
            if (!her.IsIdle)
                struck = her.Mode;
            if (Now() - began >= (struck is null ? BlowBegins : BlowLasts) || (struck is not null && her.IsIdle))
                break;
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(25), "StrikeObject", cancellationToken).ConfigureAwait(false);
        }

        return struck;
    }

    // Up to a walkable spot near it (a door's own spot counts as solid: a walk to it finds no path).
    private async Task UpToAsync(GameObject target, MainPlayer player, CancellationToken cancellationToken)
    {
        if (player.Position.DistanceTo(target.Position) <= 5)
            return;
        var grid = _grid.GridHere();
        if (grid.FindPathTo(player.Position, p => p.DistanceTo(target.Position) <= 4, maxLength: 300) is { Count: > 1 } way)
            await _walker.WalkToAsync(grid, way[^1], arriveWithin: 1, fight: !_walk.Retreating, cancellationToken: cancellationToken).ConfigureAwait(false);
        else if (player.Position.DistanceTo(target.Position) > 10)
            await _walker.WalkToAsync(grid, target.Position, arriveWithin: 4, fight: !_walk.Retreating, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private async Task ToAnotherSideAsync(GameObject target, int which, CancellationToken cancellationToken)
    {
        var grid = _grid.GridHere();
        var sides = new[] { new Point(4, 0), new Point(0, 4), new Point(-4, 0), new Point(0, -4) };
        var side = sides[which % sides.Length];
        var spot = grid.NearestWalkable(new Point(target.Position.X + side.X, target.Position.Y + side.Y)) ?? target.Position;
        await _walker.WalkToAsync(grid, spot, arriveWithin: 1, fight: !_walk.Retreating, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    // The object clicked through the game's memory (see ClickTargets): no point on screen to find.
    private Task<bool> ClickAsync(GameObject target, CancellationToken cancellationToken)
    {
        var box = _data.Objects.Find(target.Class)?.Selection;
        return _clicks.ClickAsync(new UnitRef(UnitType.Object, target.Id, target.Position, $"Object:{(int)target.Class}", box is { IsEmpty: false } b ? b.Centre : null, (0, -30)), cancellationToken: cancellationToken);
    }
}
