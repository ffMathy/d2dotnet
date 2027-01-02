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

/// <summary>The objects the character uses: walked up to, clicked through the game's memory, and what the click should do waited for.</summary>
public sealed class ObjectInteractor : IObjectUse, IObjectTouch
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    /// <summary>What the character puts on and calls in town before a red portal takes them out of it (null: nothing).</summary>
    public Func<CancellationToken, Task>? Ready { get; init; }

    /// <summary>The input's held buttons, let go of when click after click moves nothing (null: never let go of).</summary>
    public IButtonHold? Held { get; init; }

    /// <summary>The loading screen waited out behind an object that leads to another area (null: not waited for).</summary>
    public Navigation.IAreaTransitionWaiter? Transitions { get; init; }

    private readonly HeartbeatPlayer _player;
    private readonly IFieldUpkeep _upkeep;
    private readonly IPlayerGrid _grid;
    private readonly IActMap _act;
    private readonly IWalkState _walk;
    private readonly IUnitClicks _clicks;
    private readonly ProofTrail _proof;
    private readonly Wolverine.IMessageBus _bus;
    private readonly GameReader _reader;
    private readonly GameDatabase _data;
    private readonly IGameClock _clock;
    private readonly ILogger _logger;

    /// <summary>Objects used through <paramref name="clicks"/>.</summary>
    /// <param name="player">Them, read afresh at a safe point.</param>
    /// <param name="upkeep">The survival check between the steps.</param>
    /// <param name="grid">The level's grid where the character stands.</param>
    /// <param name="act">The act's map (where the level places an object).</param>
    /// <param name="walk">The retreat (nothing fought on the way).</param>
    /// <param name="clicks">The click on the object, through the game's memory.</param>
    /// <param name="proof">The failure, pictured.</param>
    /// <param name="bus">The walk up to an object.</param>
    /// <param name="reader">The objects in sight.</param>
    /// <param name="data">The objects' selection boxes.</param>
    /// <param name="clock">The wait for what the click should do.</param>
    /// <param name="logger">The log lines.</param>
    public ObjectInteractor(HeartbeatPlayer player, IFieldUpkeep upkeep, IPlayerGrid grid, IActMap act, IWalkState walk, IUnitClicks clicks, ProofTrail proof, Wolverine.IMessageBus bus,
        GameReader reader, GameDatabase data, IGameClock clock, ILogger<ObjectInteractor>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(upkeep);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(clicks);
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(clock);
        (_player, _act, _walk, _clicks, _proof, _bus, _reader, _data, _clock) = (player, act, walk, clicks, proof, bus, reader, data, clock);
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

    // The sides the character comes at an object from before giving up on it.
    private const int Sides = 5;

    // Walks to where the level places an object not in sight, while each ends short of it.
    private const int MostWalks = 3;

    private async Task<bool> UseAsync(ObjectId objectClass, Func<bool>? until, UnitId? only, int sides, int clicksFromOneSide, CancellationToken cancellationToken)
    {
        return await UseCore(objectClass, until, only, sides, clicksFromOneSide, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> UseCore(ObjectId objectClass, Func<bool>? until, UnitId? only, int sides, int clicksFromOneSide, CancellationToken cancellationToken)
    {
        var name = NameOf(objectClass);
        var (walks, unmoved) = (0, 0);
        for (var attempt = 0; attempt < sides; attempt++)
        {
            var player = Player();
            await _upkeep.DrinkIfNeededAsync(player, cancellationToken).ConfigureAwait(false);
            // (That one object when asked: of two doors of a kind, the far one must not get the near one's clicks.)
            if (_reader.ReadObjects().Where(o => o.Class == objectClass && (only is null || o.Id == only)).MinBy(o => player.Position.DistanceTo(o.Position)) is not { } target)
            {
                // Not in sight yet: walk to where the level places it, then look again.
                // (The walk is not one of the sides: looked again from the same first side.)
                // (Walked again while still short of it: a walk the fight on the way ended early stopped 60 away from Diablo's
                // third seal, and it was given up as "not in sight"; run3770, 08:37:39, 21 December 2026.)
                if (attempt == 0 && walks < MostWalks && PresetPosition(objectClass) is { } preset && (walks == 0 || player.Position.DistanceTo(preset) > 10))
                {
                    await Steps.MarkAsync($"walking to where the {name} stands", cancellationToken).ConfigureAwait(false);
                    await _bus.InvokeAsync(new Navigation.WalkTo(_grid.GridHere(), preset, ArriveWithin: 6, Fight: !_walk.Retreating, Until: () => _reader.ReadObjects().Any(o => o.Class == objectClass && Player().Position.DistanceTo(o.Position) < 15)), cancellationToken).ConfigureAwait(false);
                    (walks, attempt) = (walks + 1, -1);
                    continue;
                }

                _proof.Failure($"No {objectClass} in sight.");
                return false;
            }
            if (attempt > 0)
            {
                await Steps.MarkAsync($"coming at the {name} from another side", cancellationToken).ConfigureAwait(false);
                // Something (an NPC, a monster) stood in front of it: come at it from another side.
                await ToAnotherSideAsync(target, attempt - 1, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await Steps.MarkAsync($"going up to the {name}", cancellationToken).ConfigureAwait(false);
                await UpToAsync(target, player, cancellationToken).ConfigureAwait(false);
            }

            // (Opened on the way up to it, by a fight that broke into the walk: no click on an open door.)
            if (target.IsDoor && until?.Invoke() == true)
                return true;

            // (Anya's portal into Nihlathak's Temple: seven seconds of casting on the other side, the dead there coming; run4409 06:49:54, 29 December 2026.)
            if (attempt == 0 && target.IsRedPortal && Ready is { } ready && Player().Area.IsTown())
                await ready(cancellationToken).ConfigureAwait(false);

            for (var click = 0; click < clicksFromOneSide; click++)
            {
                await Steps.MarkAsync($"clicking the {name}", cancellationToken).ConfigureAwait(false);
                await StandAsync(cancellationToken).ConfigureAwait(false);
                var (began, before) = (Now(), Player());
                if (!await ClickAsync(target, cancellationToken).ConfigureAwait(false))
                {
                    Log($"The {target.Class} at {target.Position} was never under the cursor (try {attempt + 1}).");
                    break;
                }

                if (await (until is null ? CameAsync(target, before, began, cancellationToken) : UsedAsync(until, target, before, began, cancellationToken)).ConfigureAwait(false) is not { } nothing)
                {
                    // (From where, beside where the clicks that do nothing are made from: a Casket's did nothing eight times from 4 away
                    // and opened from the next side, run3907 10:09:24-10:18:40, 23 December 2026.)
                    Log($"The {target.Class} answered a click from {OffsetFrom(before, target)} of it (try {attempt + 1}, click {click + 1}, {(Now() - began).TotalMilliseconds:0} ms after it).");
                    // (In the new area by the game's memory, its loading screen still up: for two seconds no key was taken in Nihlathak's Temple, and the character's auras
                    // were given up on for ten more, into the fight with Pindleskin; run4667 11:11:19-11:11:31, 2 January 2027.)
                    if (Transitions is { } transitions && Player().Area != before.Area)
                        await transitions.WaitWhileLoadingAsync(cancellationToken).ConfigureAwait(false);
                    return true;
                }

                // Opened by the click, and to be clicked again once it is open: the portal to the Arcane Sanctuary took no click while it
                // opened, and two went into it, the second from a walk round to its other side (run4128 00:48:27, 26 December 2026).
                // (Not one touched only once: a stone out of its turn.)
                if (clicksFromOneSide > 1 && target.Mode == 0 && _data.Objects.Find(target.Class) is { UsedOnceOpen: true }
                    && await OpenedAsync(target.Id, cancellationToken).ConfigureAwait(false) is { } open)
                {
                    Log($"The {target.Class} is open {(Now() - began).TotalMilliseconds:0} ms after the click: clicked again, to be used.");
                    if (until?.Invoke() == true)
                        return true;
                    (target, click) = (open, -1);
                    continue;
                }

                // (A button the game takes for held keeps every click from it: fourteen clicks at Harrogath's waypoint and gate in 27 s, and the first after the buttons were let go of for a
                // walk that stalled was answered; run4694 16:26:01-16:26:28, 2 January 2027.)
                if (nothing == NeverMoved && ++unmoved % 2 == 0 && Held is { } held)
                {
                    held.LetGoOfHeld();
                    Log($"{unmoved} clicks the character never moved for: the buttons and Shift let go of, should the game take one for held.");
                }

                // (What the click met, to tell why it did nothing.)
                var (after, menus) = (Player(), _reader.ReadMenus());
                Log($"The click on the {target.Class} did nothing ({nothing}, {(Now() - began).TotalMilliseconds:0} ms): their mode {before.Mode} at the click and {after.Mode} now, "
                    + $"{before.Position.DistanceTo(target.Position):F0} away then and {after.Position.DistanceTo(target.Position):F0} now, from {OffsetFrom(before, target)} of it, hovered {_reader.ReadHover()?.ToString() ?? "nothing"}, "
                    + $"{(menus.IsAnyPanelOpen ? "a panel open" : "no panel open")}, the {target.Class}'s mode {target.Mode} -> {_reader.ReadObjects().FirstOrDefault(o => o.Id == target.Id)?.Mode.ToString() ?? "gone"}.");
            }
        }
        return false;
    }

    // The object once it stands open, waited for while it opens; null when it is not opening.
    private async Task<GameObject?> OpenedAsync(UnitId id, CancellationToken cancellationToken)
    {
        var until = Now() + OpensWithin;
        while (_reader.ReadObjects().FirstOrDefault(o => o.Id == id) is { Mode: > 0 } now)
        {
            if (now.Mode > 1)
                return now;
            if (Now() >= until)
                return null;
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(25), "UseObject.Opened", cancellationToken).ConfigureAwait(false);
        }

        return null;
    }

    // A cap on a wait that ends on the object's own mode (the slowest, the Arcane Sanctuary's portal, opens in 1.5 s).
    private static readonly TimeSpan OpensWithin = TimeSpan.FromSeconds(3);

    private const string NeverMoved = "the character never moved for it";

    private static string OffsetFrom(MainPlayer player, GameObject target) => $"{player.Position.X - target.Position.X},{player.Position.Y - target.Position.Y}";

    // Until the character stands, the steps of the walk here over: clicked while the character still ran, Lut Gholein's waypoint was only run
    // onto (2 away at the click, on it a moment later, 09:56:57 of 2026-12-14), and nothing opened; once the character stood, the same
    // click opened it at once. (Half a second at the most: a blow or a curse can hold them in another mode.)
    private async Task StandAsync(CancellationToken cancellationToken)
    {
        var until = Now() + StandAtMost;
        while (!Player().IsIdle && Now() < until)
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(15), "UseObject.Stand", cancellationToken).ConfigureAwait(false);
    }

    private static readonly TimeSpan StandAtMost = TimeSpan.FromMilliseconds(500);

    // The clicks one spot gets before the character comes at it from another side.
    private const int ClicksFromOneSide = 2;

    // A use that did not begin within this of its click (the click itself takes 120 ms of it) never does: a cap on what the character's own
    // mode tells sooner. (Every click that worked was answered within 204 to 282 ms, doors, chests, shrines, portals and the stash,
    // run3912, 23 December 2026; at 700 ms a click the game lost cost that much at each casket, one in three.) One over for
    // this long without what it should bring brings nothing more; and the longest one lasts.
    private static readonly TimeSpan UseBegins = TimeSpan.FromMilliseconds(400), UseOver = TimeSpan.FromMilliseconds(700), UseLasts = TimeSpan.FromSeconds(4);

    // The modes of a character on their way: walking, running, walking in town.
    private static readonly IReadOnlyList<uint> OnTheirWay = [2, 3, 6];

    private const string RunsInVain = "the character runs and comes no nearer";

    // Whether a character near an object already runs for it and comes no nearer: something stands between, and another side is tried.
    // (Rat's nests, clicked from 5 off and run at for the whole four seconds, twice in a row; run4274 20:12:32-20:12:40, 27 December 2026.)
    // (From farther off too, where the character runs and stays on the spot: a cellar door clicked from 6 and 7 off, their own conjured bones between, was run at for four seconds twice;
    // run4570 05:09:47-05:09:56, 31 December 2026.)
    internal sealed class Nearing(GameObject target, double away, DateTime began)
    {
        private (double Away, DateTime At) _nearest = (away, began);
        private (Point? Spot, DateTime At) _stays = (null, began);

        public bool InVain(MainPlayer player, DateTime now)
        {
            var off = player.Position.DistanceTo(target.Position);
            if (!OnTheirWay.Contains(player.Mode) || off <= AtHand || off < _nearest.Away - 0.5)
                _nearest = (Math.Min(off, _nearest.Away), now);
            if (!OnTheirWay.Contains(player.Mode) || off <= AtHand || _stays.Spot is not { } spot || player.Position.DistanceTo(spot) > OnTheSpot)
                _stays = (player.Position, now);
            return away <= UpTo + 1 && now - _nearest.At >= UseOver || now - _stays.At >= UseOver;
        }
    }

    // As near as the game uses an object from without a step, and as near as the walk up to one ends (UpToAsync).
    private const int AtHand = 3, UpTo = 5;

    // As far as one who runs against something is moved about by it.
    private const double OnTheSpot = 1.5;

    // For a use that brings nothing to look for: until the character has come up to the object (null), or it is clear that they will not (why).
    // (The click alone was taken for the use: Anya, frozen, was clicked from 8 away and the town portal opened at once in place of the walk
    // up to them, so they were never spoken to and Malah had no potion; run4010 15:41:05-20, 24 December 2026.)
    private async Task<string?> CameAsync(GameObject target, MainPlayer before, DateTime began, CancellationToken cancellationToken)
    {
        var away = before.Position.DistanceTo(target.Position);
        if (away <= AtHand)
            return null;
        var nearing = new Nearing(target, away, began);
        for (var moved = false; ;)
        {
            var (now, player) = (Now(), Player());
            if (nearing.InVain(player, now))
                return RunsInVain;
            if (!player.IsIdle)
                moved = true;
            else if (moved)
                return null;
            if (!moved && now - began >= UseBegins)
                return away <= UpTo ? null : NeverMoved;
            if (now - began >= UseLasts)
                return "the character is still at it";
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(25), "UseObject", cancellationToken).ConfigureAwait(false);
        }
    }

    // Until what the use should bring is there (null), or it is clear that it will not be (why). (Four seconds were waited
    // whatever the character did: at Lut Gholein's waypoint, 09:31:31 of 2026-12-14, the character stood idle for all of them, the click lost.)
    private async Task<string?> UsedAsync(Func<bool> until, GameObject target, MainPlayer before, DateTime began, CancellationToken cancellationToken)
    {
        var nearing = new Nearing(target, before.Position.DistanceTo(target.Position), began);
        DateTime? over = null;
        var acted = false;
        while (!until())
        {
            var (now, player) = (Now(), Player());
            if (nearing.InVain(player, now))
                return RunsInVain;
            if (!player.IsIdle)
                (acted, over) = (true, null);
            else if (acted)
                over ??= now;
            if (!acted && now - began >= UseBegins)
                return NeverMoved;
            if (over is { } since && now - since >= UseOver)
                return "the character moved, and it brought nothing";
            if (now - began >= UseLasts)
                return "the character is still at it";
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(25), "UseObject", cancellationToken).ConfigureAwait(false);
        }

        return null;
    }

    // How long after a click their blow may take to begin, how long one lasts at most, and how long the game takes to say so.
    private static readonly TimeSpan BlowBegins = TimeSpan.FromMilliseconds(400), BlowLasts = TimeSpan.FromSeconds(2), Told = TimeSpan.FromSeconds(1);

    /// <inheritdoc/>
    /// <remarks>
    /// The next click goes as soon as their own blow is over (the character stands idle again), not after a wait for what only the last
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
            Log($"Blow {++blows} at the {target.Class}: {(Now() - began).TotalMilliseconds:0} ms, their mode {(mode is { } m ? $"{m}" : "idle throughout")}, the {target.Class}'s "
                + $"{target.Mode} -> {_reader.ReadObjects().FirstOrDefault(o => o.Id == target.Id)?.Mode.ToString() ?? "gone"}{(done() ? ", done" : "")}.");
        }

        var deadline = Now() + Told;
        while (!done() && Now() < deadline)
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(25), "StrikeObject.Told", cancellationToken).ConfigureAwait(false);
        return done();
    }

    // Until their blow is over (or what it should do is done): the mode it was struck in, or null when none was seen.
    private async Task<uint?> BlowOverAsync(Func<bool> done, DateTime began, CancellationToken cancellationToken)
    {
        uint? struck = null;
        while (!done())
        {
            var character = Player();
            if (!character.IsIdle)
                struck = character.Mode;
            if (Now() - began >= (struck is null ? BlowBegins : BlowLasts) || (struck is not null && character.IsIdle))
                break;
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(25), "StrikeObject", cancellationToken).ConfigureAwait(false);
        }

        return struck;
    }

    // Up to a walkable spot near it (a door's own spot counts as solid: a walk to it finds no path).
    private async Task UpToAsync(GameObject target, MainPlayer player, CancellationToken cancellationToken)
    {
        var grid = _grid.GridHere();
        // (With no wall between: a chest five steps off in the cell next door was clicked twice for nothing, 3 s, before the walk round by the secret door; ten such in
        // the Jail's levels, run4387 22:41:34-22:41:37, 28 December 2026. A door is a wall itself, and what stands in one has no open side: those are as near as they were.)
        bool Open(Point p) => target.IsDoor || grid.IsLineClear(p, target.Position);
        var near = player.Position.DistanceTo(target.Position) <= UpTo;
        if (near && Open(player.Position))
            return;
        // (Near enough wherever a fight on the way has left the character: on a gate's other side, two steps from it, the walk went back for the spot it had
        // set out to, through the closed gate, 12 s of it; run4217 04:21:37-04:21:49, 27 December 2026.)
        IReadOnlyList<Point>? Way(Func<Point, bool> at, float maxLength) => grid.FindPathTo(player.Position, p => p.DistanceTo(target.Position) <= AtIt && at(p), maxLength);
        var open = Way(Open, near ? RoundAWall : FarOff);
        if (open is null && near)
            return;
        bool Beside() => Player().Position is var here && here.DistanceTo(target.Position) <= AtIt && (open is null || Open(here));
        if ((open ?? Way(_ => true, FarOff)) is { Count: > 1 } way)
            await _bus.InvokeAsync(new Navigation.WalkTo(grid, way[^1], ArriveWithin: 1, Fight: !_walk.Retreating, Until: Beside), cancellationToken).ConfigureAwait(false);
        else if (player.Position.DistanceTo(target.Position) > 10)
            await _bus.InvokeAsync(new Navigation.WalkTo(grid, target.Position, ArriveWithin: AtIt, Fight: !_walk.Retreating), cancellationToken).ConfigureAwait(false);
    }

    // How near it a walk up to it ends.
    private const int AtIt = 4;

    // How long a walk to it is looked for: to one far off, and round the wall to one just behind it.
    private const float FarOff = 300, RoundAWall = 120;

    private async Task ToAnotherSideAsync(GameObject target, int which, CancellationToken cancellationToken)
    {
        var grid = _grid.GridHere();
        var sides = new[] { new Point(4, 0), new Point(0, 4), new Point(-4, 0), new Point(0, -4) };
        var side = sides[which % sides.Length];
        var spot = grid.NearestWalkable(new Point(target.Position.X + side.X, target.Position.Y + side.Y)) ?? target.Position;
        await _bus.InvokeAsync(new Navigation.WalkTo(grid, spot, ArriveWithin: 1, Fight: !_walk.Retreating), cancellationToken).ConfigureAwait(false);
    }

    // The object clicked through the game's memory (see ClickTargets): no point on screen to find.
    private Task<bool> ClickAsync(GameObject target, CancellationToken cancellationToken)
    {
        var box = _data.Objects.Find(target.Class)?.Selection;
        return _clicks.ClickAsync(new UnitRef(UnitType.Object, target.Id, target.Position, $"Object:{(int)target.Class}", box is { IsEmpty: false } b ? b.Centre : null, (0, -30)), cancellationToken: cancellationToken);
    }
}
