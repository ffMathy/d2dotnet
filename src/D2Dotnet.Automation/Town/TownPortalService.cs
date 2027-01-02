using D2Dotnet.Automation.Steps.Commands;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Town;

// Stage 27 of the architecture's migration: the SampleBot's Bot.Portals.cs (TownPortalHome, EnterTownPortal, OwnPortalHere,
// OpenPortalHere, ReturnThroughPortal, TakePortalBack, ClearOfPortalArrival and CastTownPortal), moved verbatim with
// their comments. The area of the portal left standing is the PortalTracker's (was Bot._portalArea); the ambush rule and
// the step clear of the arrival are ArrivalOptions' numbers; the hit-and-run levels and the avoided areas are the
// Retreat's. Departures: the times come from the clock's TimeProvider (the system's in the bot, so the same), and the
// log lines go through [LoggerMessage] in the same words.
// Stage 69 (step 13): the ILegacyTownPortal seam is retired. What it forwarded to is the TownPortalRoles': them as the
// heartbeat reads them, the act's map (its town as the Traveler named it, the route's length as the ActMapCache counted it),
// the object click (the ObjectInteractor, through Lazy), the click through memory (IUnitClicks, with the UnitRef the bot
// made of the seam's arguments), the survival check (the FieldUpkeep, through Lazy), the cursor (the InventoryKeeper), the
// panels (the PanelCloser), the enemies (the MonsterQueries), the fight (the AreaClearer, through Lazy), the grid (the
// IPlayerGrid), the ground fire (the HazardService, and its InFire), the missile's half width (RangedPositioning's), the
// teleport (the TeleportMobility, through Lazy), the aim (IScreenAim) and the failures and moments (the ProofTrail): the
// same calls in the same order.

/// <summary>
/// Town portals (.claude/rules/projects-and-layers.md): home by one (cast from the tome's key, else a right click on it, or
/// into their own standing near), one left standing as a way out for a boss fight, and back through the one the character came home
/// by, clear of what waits at it.
/// </summary>
public sealed partial class TownPortalService : ITownPortalTrips, ITownPortalHere
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly IAreaTransitionWaiter _transitions;
    private readonly ISkillCaster _caster;
    private readonly InventoryPanel _inventory;
    private readonly GameUi _ui;
    private readonly IActivityReporter _reporter;
    private readonly PortalTracker _tracker;
    private readonly ArrivalOptions _options;
    private readonly Retreat _retreat;
    private readonly IMovement _movement;
    private readonly TownPortalRoles _roles;
    private readonly ILogger _logger;

    /// <summary>Town portals read through <paramref name="reader"/> and cast through <paramref name="caster"/>.</summary>
    /// <param name="reader">The inventory and the objects (the portals).</param>
    /// <param name="clock">The waits and the times.</param>
    /// <param name="transitions">The waits for the loading screen and for an area.</param>
    /// <param name="caster">The tome's key, or the aim at them and the click.</param>
    /// <param name="inventory">The inventory panel, opened for a right click on the tome or a scroll.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="reporter">The step shown, and the reason.</param>
    /// <param name="tracker">The area of the portal left standing in town.</param>
    /// <param name="options">The ambush rule and the step clear of an arrival.</param>
    /// <param name="retreat">The hit-and-run levels and the areas avoided.</param>
    /// <param name="movement">The step clear of an arrival: a teleport, else a straight run.</param>
    /// <param name="roles">Them, the act, the clicks, the potions, the panels, the monsters, the fight, the fire, the teleport, the pictures.</param>
    /// <param name="logger">The log lines.</param>
    public TownPortalService(GameReader reader, IGameClock clock, IAreaTransitionWaiter transitions, ISkillCaster caster, InventoryPanel inventory, GameUi ui,
        IActivityReporter reporter, PortalTracker tracker, ArrivalOptions options, Retreat retreat, IMovement movement,
        TownPortalRoles roles, ILogger<TownPortalService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(caster);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(tracker);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(retreat);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(transitions);
        _transitions = transitions;
        (_reader, _clock, _caster, _inventory, _ui, _reporter) = (reader, clock, caster, inventory, ui, reporter);
        (_tracker, _options, _retreat, _movement, _roles) = (tracker, options, retreat, movement, roles);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The area of the portal left standing in town.</summary>
    public PortalTracker Tracker => _tracker;

    /// <summary>How the portal the character opened is clicked on.</summary>
    public PortalClicking Clicking { get; set; } = PortalClicking.Repeated;

    /// <summary>The times of the last portal the character opened and took.</summary>
    public PortalTimes Last { get; private set; } = new();

    /// <summary>The arrival's rules.</summary>
    public ArrivalOptions Options => _options;

    /// <summary>
    /// True when the portal back to <paramref name="there"/> is worth taking on the way to <paramref name="destination"/>:
    /// fewer levels from there than from town, not into a hit-and-run level only to pass through it, and a portal standing
    /// (read last, only when the rest holds).
    /// </summary>
    /// <param name="there">The portal's area.</param>
    /// <param name="destination">Where the character is going.</param>
    /// <param name="fromThere">Levels from <paramref name="there"/> to the destination (0 when the same).</param>
    /// <param name="fromTown">Levels from town to the destination.</param>
    /// <param name="hitAndRunAreas">The hit-and-run levels (<see cref="RetreatOptions.HitAndRunAreas"/>).</param>
    /// <param name="portalStanding">Whether a town portal stands in town.</param>
    public static bool WorthTakingBack(AreaId there, AreaId destination, int fromThere, int fromTown, ISet<AreaId> hitAndRunAreas,
        Func<bool> portalStanding)
    {
        ArgumentNullException.ThrowIfNull(hitAndRunAreas);
        ArgumentNullException.ThrowIfNull(portalStanding);
        // (Into a boss's lair only to go there: levelling in the Worldstone Keep, back through the Throne of Destruction
        // each time, into Baal's fifth wave waiting at the portal.)
        return !(fromThere >= fromTown || (there != destination && hitAndRunAreas.Contains(there)) || !portalStanding());
    }

    /// <inheritdoc/>
    // (Counted by D2Dotnet.Game.InventoryExtensions.TownPortalCharges, stage 11; was the SampleBot's Bot.TownPortals.)
    public int ScrollsCarried() => _reader.ReadInventory().TownPortalCharges();

    /// <inheritdoc/>
    public void ForgetPortal() => _tracker.Forget();

    private bool Standing() => PortalBack() is not null;

    // In town: the portal that leads where they came from, and not another that stands there.
    // (Duriel's death leaves one to the empty lair in Lut Gholein: clicked for the Dry Hills, there and back again, eleven seconds; run4571 05:47:16-05:47:28, 31 December 2026.)
    private GameObject? PortalBack()
    {
        var player = Player();
        return _reader.ReadObjects().Where(o => o.IsPortal && (o.LeadsTo is not { } to || to == _tracker.Area))
            .OrderBy(o => o.LeadsTo is null).ThenBy(o => player.Position.DistanceTo(o.Position)).FirstOrDefault();
    }

    // Out of sight from where the visit ended (the game shows only what is near): back to where the character came out of it.
    // (Lut Gholein's bank, run 2653: "the portal back did not take them", and the way through two levels again.)
    private async Task IntoSightAsync(CancellationToken cancellationToken)
    {
        if (Standing() || _tracker.CameOutAt is not { } cameOut)
            return;
        Log(_logger, $"Their town portal is out of sight: back to where the character came out of it, {Player().Position.DistanceTo(cameOut):F0} away.");
        await _roles.Bus.InvokeAsync(new Navigation.WalkTo(_roles.Grid.GridHere(), cameOut, ArriveWithin: 6, Fight: false, Standing, "their town portal"), cancellationToken).ConfigureAwait(false);
    }

    // The trip back itself, which TakePortalBack's handler runs.
    internal async Task<bool> BackWorkAsync(AreaId destination, bool errand, CancellationToken cancellationToken)
    {
        // (Each refusal says why: one gave none, and a quest's try was lost for "the portal back to CatacombsLevel1 did not
        // take them", run3667 21:45:49, 19 December 2026.)
        if (_tracker.Area is not { } there || Player().Area != Town || !errand && _retreat.IsAvoided(there))
        {
            Log(_logger, _tracker.Area is null ? "Not back through a town portal: none of theirs is known."
                : Player().Area != Town ? $"Not back through the town portal to {_tracker.Area}: the character is in {Player().Area}, not in town."
                : $"Not back through the town portal to {_tracker.Area}: it is avoided for now.");
            // (Out of town again, whichever way was taken: nothing waits for the character to leave it any more.)
            if (_tracker.Area is null && Player().Area != Town)
                _tracker.Forget();
            return false;
        }
        // A boss that waited at their portal twice in a row, unhurt between, waits there again: the way on foot, where they have not.
        // (Run3812, 18:12-18:13, 21 December 2026: Kessra, a Trap Assassin, came out of their portal 2 from Andariel at 9% four
        // times, took their blow at once and went back through it, not a shot fired, Andariel at 9% throughout.)
        if (_tracker.BossWaitsAt(there) && _tracker.BesideBoss is { } waited)
        {
            Log(_logger, $"Not back to {there} through the town portal: {waited.Times} times in a row it opened beside {waited.Boss}, who waits at it; the way on foot.");
            _tracker.WalksInstead();
            return false;
        }

        var fromThere = there == destination ? 0 : RouteLength(there, destination) ?? int.MaxValue;
        var fromTown = FromTown(destination);
        // (By waypoint from town where one leads nearer, counted as a level itself: back through the portal to the Flayer Jungle,
        // three levels from the Ruined Temple, with the Kurast Bazaar's waypoint theirs, one from it; home again and there by the
        // waypoint, 13 s for nothing, run3867 18:50:59-18:51:12, 22 December 2026.)
        // (A boss's level the way from town leads through anyway is no detour into a lair: with Izual dead beside their portal the character walked
        // four levels to Hell's Forge, the Plains of Despair among them, where it was two from the portal; run4026 21:16:58, 24 December 2026.)
        // (By waypoint as well: the River of Flame's leads into it, and the Chaos Sanctuary lies beyond; its portals were refused at every trip home of eight, and the 80 steps from
        // the waypoint walked anew; run4395 01:16:46-01:21:55, 29 December 2026.)
        var lairs = _tracker.BesideBoss is null && fromThere != int.MaxValue && FromTown(there) + fromThere == fromTown
            ? new HashSet<AreaId>() : _retreat.Options.HitAndRunAreas;
        if (WorthTakingBack(there, destination, fromThere, fromTown, lairs, () => true))
            await IntoSightAsync(cancellationToken).ConfigureAwait(false);

        if (!WorthTakingBack(there, destination, fromThere, fromTown, lairs, Standing))
        {
            // (Why, for when the character had just come by it: run 2636, sold and refused the portal of 40 s before, nothing said.)
            Log(_logger, $"Not back to {there} through the town portal for {destination}: {(fromThere == int.MaxValue ? "no way on foot" : $"{fromThere} levels")} from there, {(fromTown == int.MaxValue ? "none" : fromTown)} from town; "
                + $"town portals in sight from {Player().Position}: {string.Join(", ", _reader.ReadObjects().Where(o => o.Class == ObjectId.TownPortal).Select(o => $"{o.Position} mode {o.Mode}").DefaultIfEmpty("none"))}.");
            _tracker.Forget();
            return false;
        }

        // (Out of the portal beside three Blood Lords without their Oak Sage, 1,113 life and not 1,963: 100 to 24 % in 2 s; so stood they at the death of 06:15:48 and at five of the
        // seven big blows on coming back. The game lets it be cast in town; run4408 06:18:26, 29 December 2026.)
        if (_roles.Ready is { } ready)
            await ready(cancellationToken).ConfigureAwait(false);
        Log(_logger, $"Back to {there} through the town portal.");
        var back = PortalBack()?.Id;
        _tracker.Forget();
        if (!await _roles.Bus.InvokeAsync<bool>(new Interaction.UseObject(ObjectId.TownPortal, () => _reader.ReadMainPlayer() is { } p && p.Area == there, back), cancellationToken).ConfigureAwait(false))
        {
            _roles.Proof.Failure("Could not take the town portal back.");
            return false;
        }

        await Steps.MarkAsync("", cancellationToken).ConfigureAwait(false);
        await _transitions.WaitWhileLoadingAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        // Out among a pack that waits at the portal: clear of them, at once. (Never back through it: their own portal closes
        // as the character comes back by it, diablowiki's Portals; a second was spent looking for it among 9 monsters, and in each of
        // the four times on record none stood there.)
        _cameBackAt = Now();
        await CameThroughAsync(there, cancellationToken).ConfigureAwait(false);
        return true;
    }

    // The trip home itself, which TakePortalHome's handler runs: into their standing portal, or one opened and gone through.
    internal async Task<bool> HomeWorkAsync(bool errand, CancellationToken cancellationToken) => await HomeWorkAsync(errand, again: false, cancellationToken).ConfigureAwait(false);

    private async Task<bool> HomeWorkAsync(bool errand, bool again, CancellationToken cancellationToken)
    {
        var items = _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
        var book = items.FirstOrDefault(i => i.Class == ItemId.TomeOfTownPortal && (i.GetStat(StatId.Quantity) ?? 0) > 0)
            ?? items.FirstOrDefault(i => i.Class == ItemId.ScrollOfTownPortal);
        // Their own portal standing near (opened on meeting an act boss): into it, no cast under the blows. Farther off a
        // new one here is quicker (26 steps to the old one under Mephisto's lightning, and the character died on the way).
        var here = Player();
        // (One teleport covers as much as those 26 steps in 0.4 s: so far off when the character can cast it.)
        // (Shut in by a Bone Prison, one standing beyond its bars is out of their reach: another is opened between them. Diablo's,
        // run3877 22:03:18, 22 December 2026: 3 off, and the clicks took them nowhere until the game had to be left.)
        var caged = Caged(here);
        var within = caged ? OwnPortalWithinBars(here) : null;
        if (caged && within is null)
            Log(_logger, "Shut in by a Bone Prison: a town portal opened between its bars.");
        if ((caged ? within : OwnPortalHere(here, StandingTaken) ?? OwnPortalOneHopOff(here)) is { } standing && PortalToTake(here, standing, book is not null) is { } besetThere)
        {
            besetThere = AtAWaypoint(standing.Position) ? 0 : besetThere == 0 ? LeftAmong(standing.Position, here.Area) : besetThere;
            var (leftAt, beatenHere) = (Now(), Beaten(here, besetThere));
            _tracker.StoodRound = _roles.Monsters.Enemies(standing.Position, ClearToOpen).Count();
            await Steps.MarkAsync("into their standing town portal", cancellationToken).ConfigureAwait(false);
            Log(_logger, $"To their town portal standing at {standing.Position} ({here.Position.DistanceTo(standing.Position):F0} away).");
            if (here.Position.DistanceTo(standing.Position) > 8 && _movement.Can(MobilityKind.Blink, new MoveContext(here, Fleeing: true)))
                await _roles.Teleport.Value.TeleportToAsync(standing.Position, quick: false, fleeing: true, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (await EnterTownPortalAsync(here.Area, reach: 45, openAnother: book is not null, which: null, stepAside: false, cancellationToken).ConfigureAwait(false))
            {
                // (Where in town it stands, as for one opened anew: without it the way back was "none in sight", and Duriel was gone to
                // by the waypoint and the tomb, 50 s each time; run3906 09:55:22-09:57:47, 23 December 2026.)
                await _transitions.WaitWhileLoadingAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                Leave(here.Area, besetThere, beatenHere || Beaten(Player() with { Area = here.Area }, besetThere), !errand && DrivenStraightOut(leftAt), Player() is { } home && home.Area == Town ? home.Position : null);
                return true;
            }

            Log(_logger, "Their standing town portal did not take them: opening another.");
        }

        if (book is null)
        {
            Log(_logger, "No town portal: their tome is empty and the character carries no scroll.");
            return false;
        }

        // Clear of a pack round them first, as on coming out of a portal: one opened among them is cast under their blows, and
        // the way back through it comes out among them again, where they stand still while the character is gone. (Travincal, Hell,
        // run3375 02:06:05: a portal opened among four of the High Council at full life; back through it at 02:06:41 the character lost
        // 57 % under the loading screen and left the game, the ninth try driven out.)
        // (No step out of a bolt while the ring is held: the stun lasts two seconds, and the portal needs them. Chilled, half a second went on such a step beside a unique
        // Grotesque and its pack, which came to: 59 % to 7 %, the portal not yet cast; run4487 03:12:50-03:12:51, 30 December 2026.)
        var held = !caged && await ClearOfPackCore("away from them before the town portal", "Before the town portal", cancellationToken, leaving: true).ConfigureAwait(false);
        if (!held)
            await OutOfLightningAsync(cancellationToken).ConfigureAwait(false);
        await Steps.MarkAsync("opening a town portal", cancellationToken).ConfigureAwait(false);
        var from = Player().Area;
        await _roles.Upkeep.Value.DrinkIfNeededAsync(Player(), cancellationToken: cancellationToken).ConfigureAwait(false);
        await _roles.Cursor.ClearCursorAsync(cancellationToken).ConfigureAwait(false);
        // Twice: a cast can be lost to a blow (stunned by a champion in Tal Rasha's tomb); the second time from the
        // inventory, whatever the key did.
        var opened = false;
        // The portals already standing (their old one the character could not get into): the new one is another, and only it is taken.
        // (Travincal, Hell, 18 December 2026: their old portal stood 5 off beyond the temple's wall; the new one was taken as
        // up after 0.0 s for the old one by them, and 76 clicks went to the old one again, 17 s a try, 19 tries.)
        var standingBefore = _reader.ReadObjects().Where(o => o.Class == ObjectId.TownPortal).Select(o => o.Id).ToHashSet();
        bool New(GameObject portal) => !standingBefore.Contains(portal.Id);
        for (var attempt = 0; attempt < 2 && !opened; attempt++)
        {
            if (attempt > 0 || !await CastTownPortalAsync(book, cancellationToken: cancellationToken).ConfigureAwait(false))
            {
                // No key for the tome (or a loose scroll only, or the key's cast lost): a right click on it in the inventory.
                book = _reader.ReadInventory().Items.FirstOrDefault(i => i.Id == book.Id) ?? book;
                await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                var charges = ChargesOf(book);
                _ui.ClickRightPanel(_inventory.CentreOf(book), right: true);
                // (Until the tome has a charge fewer, or the scroll is gone; 300 ms caps a click the game did not take.)
                await _clock.UntilAsync(() => ChargesOf(book) < charges, TimeSpan.FromMilliseconds(300), "TownPortalHome", cancellationToken).ConfigureAwait(false);
                await _inventory.CloseAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                _roles.Panels.ClosePanels();
            }

            // The portal rises in front of the player within a second or so: by them, or where the character cast it from (a step out of
            // fire meanwhile takes them away from it).
            var deadline = Now().AddSeconds(3);
            var castAt = Player().Position;
            using var home = _roles.Hazards.OnTheWayHome(castAt);
            while (Now() < deadline && !(opened = _reader.ReadObjects().Any(o => o.Class == ObjectId.TownPortal && New(o)
                       && (Player().Position.DistanceTo(o.Position) < 8 || castAt.DistanceTo(o.Position) < 8))))
            {
                await _roles.Upkeep.Value.DrinkIfNeededAsync(Player(), cancellationToken: cancellationToken).ConfigureAwait(false); // the blows go on while the portal rises
                await _clock.DelayAsync(TimeSpan.FromMilliseconds(150), "TownPortalHome", cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            if (!opened)
            {
                _roles.Proof.Failure($"The town portal did not open{(attempt == 0 ? "; trying again" : "")}.");
                Log(_logger, $"No town portal: {Navigation.RefusedToLeave.Of(_reader, Player())}.");
            }
            else
                Log(_logger, $"The town portal is up after {(Now() - deadline.AddSeconds(-3)).TotalSeconds:F1} s.");
        }

        if (!opened)
            return false;

        var beset = LeftAmong(Player().Position, from);
        _tracker.StoodRound = _roles.Monsters.Enemies(Player().Position, ClearToOpen).Count();
        var (beaten, straightOut) = (Beaten(Player(), beset), !errand && DrivenStraightOut(Now()));
        await Steps.MarkAsync("through the town portal", cancellationToken).ConfigureAwait(false);
        if (!await EnterTownPortalAsync(from, reach: 12, openAnother: false, which: New, stepAside: !held, cancellationToken).ConfigureAwait(false))
        {
            if (!again && _reader.ReadMainPlayer() is { } still && still.Area == from && !_roles.Monsters.Enemies(still.Position, RoomForAnother).Any())
                return await HomeWorkAsync(errand, again: true, cancellationToken).ConfigureAwait(false);
            _roles.Proof.Failure("Could not go through the town portal.");
            return false;
        }

        await _transitions.WaitWhileLoadingAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (Player().Area == Town)
            Leave(from, beset, beaten || Beaten(Player() with { Area = from }, beset), straightOut, Player().Position);
        return Player().Area == Town;
    }

    // How far off a portal of theirs is walked to rather than another opened: the way there takes no longer than the cast and the portal's rise.
    // (Twelve, while the fight counted on one some thirteen off: the bear called at one beetle of a pack of nine, a walk clear of them to open another, and dead 1.5 s after the
    // decision to leave at 42 %; run4408 06:24:30, 29 December 2026.)
    private const int StandingTaken = 17;

    // With nobody this near there is time for another portal: about a second, and what comes at them comes some ten subtiles in it.
    private const int RoomForAnother = 10;

    // The fight for the way into a portal, looked at again after so many seconds, so many times at most.
    private const int FoughtAtATime = 3, FoughtTimes = 4;

    // Those about fought until none is near enough to keep the character from the portal: not until they are dead, as the character is on the way home.
    // (An Urdar 4 off the portal, "clearing the way": 25 s of fighting it, 23 off the portal in the end, at 100 % life with room round them on the way, and out of the game at 26 %, the
    // whole River of Flame cleared and the Chaos Sanctuary's first hall with it; run4493 04:43:00-04:43:26, 30 December 2026.)
    private async Task ClearTheWayAsync(bool besideALeader, CancellationToken cancellationToken)
    {
        for (var times = 0; times < FoughtTimes; times++)
        {
            var here = Player();
            if (_roles.Monsters.Enemies(here.Position, times == 0 ? 12 : RoomForAnother).Where(m => !_roles.Monsters.IsImmune(here, m) && !(besideALeader && Leads(m)))
                    .MinBy(m => m.Position.DistanceTo(here.Position)) is not { } nearest)
                return;
            await _roles.Bus.InvokeAsync(new Combat.FightMonster(nearest.Id, FoughtAtATime), cancellationToken).ConfigureAwait(false);
        }
    }

    private static bool Leads(Monster monster) => monster.Type is MonsterType.Unique or MonsterType.SuperUnique;

    // So long no nearer to their portal, and it is no blow of a boss's that loses the clicks but those who stand in the way: the plain ones beside them are fought, never the boss.
    // (Shut in by Black Locusts with a unique one among them, the portal 5 off: 76 clicks in 8.5 s, not a step made nor a blow struck, and one hammer killed each of them right after;
    // run4653 04:14:47-04:14:58, 2 January 2027.)
    private static readonly TimeSpan HeldForGood = TimeSpan.FromSeconds(1.5);

    internal static bool FightsBesideALeader(TimeSpan? held, int plainBeside) => held >= HeldForGood && plainBeside > 0;

    // How many clicks at a portal a lone boss's blows may cost them before it counts as out of reach: some 1.5 s of them.
    private const int LostToBlows = 8;

    // Out of the lightning that strikes them, before the cast and while the portal rises (a second and more, all of it stood in the beam):
    // the fight's own dodge, which ends with the fight as they leave for town.
    // (Diablo's red lightning took them from 81 % to 37 % beside the portal they opened in it, and the game was left with Diablo at 42 %;
    // run3873, 21:12:22, 22 December 2026.)
    // (On foot, beside the portal risen for them, only out of a great boss's beam, which goes on where it strikes: from the bolts of others the way back costs more than they do. Two steps
    // aside among eight Black Souls, the portal at their feet, 54 % to dead in 3 s; run4706 18:35:21-18:35:24, 2 January 2027. Of 375 ways in with no step seven were lost, of 16 with
    // one two; runs 4560 to 4706.)
    private Task<bool> OutOfLightningAsync(CancellationToken cancellationToken, bool besideIt = false)
    {
        var here = Player();
        if (Caged(here) || besideIt && !_movement.Can(MobilityKind.Blink, new MoveContext(here, Fleeing: true))
                && !_roles.Monsters.Enemies(here.Position, 40).Any(m => DefaultSurvivalPolicy.ActBosses.Contains(m.Class)))
            return Task.FromResult(false);
        var boss = _roles.Monsters.Enemies(here.Position, 40).Where(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique).MinBy(m => here.Position.DistanceTo(m.Position));
        return _roles.Hazards.DodgeLightningAsync(here, boss, cancellationToken);
    }

    /// <summary>How long ago the character last came out of their town portal in the field; null: never yet.</summary>
    public TimeSpan? SinceArrival => _arrivedAt is { } at ? Now() - at : null;

    private DateTime? _arrivedAt;

    /// <summary>Whether <paramref name="player"/> is shut in by a Bone Prison with no teleport out of it: no step aside, nor to a portal beyond its bars.</summary>
    /// <param name="player">Them.</param>
    public bool ShutIn(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return Caged(player);
    }

    // How far off the portal the clicks on it took the character no nearer for the monsters about, on the way in now; null: on their way to it.
    private double? _keptOff;

    /// <summary>Whether monsters keep the character from the portal they are on their way into, so that it is no quick way out.</summary>
    // (Of 43 flights held up so in runs 4560 to 4709 five ended with the character dead, of all 989 fifteen. The portal 5 off and eighteen Soul Killers between, the game not left at 33 %
    // as the portal was so near, dead two seconds later; run4708 19:24:20, 2 January 2027.)
    internal bool KeptFromPortal => _keptOff is not null;

    // The portal opened between the bars of the prison the character was last shut in by.
    private UnitId? _withinBars;

    /// <summary>Their own portal between the bars they are shut in by, if it stands; null otherwise.</summary>
    /// <param name="player">Them.</param>
    // (Also one the bars closed round with them: opened on coming back to Diablo and at their feet when the prison came, it was not counted, and
    // another was cast in Diablo's lightning, half their life; run3970 01:04:24, 24 December 2026.)
    public GameObject? OwnPortalWithinBars(MainPlayer player) =>
        OwnPortalHere(player, WithinBars) is { } portal
        && (portal.Id == _withinBars || Inside(portal.Position, [.. _roles.Monsters.ConjuredWalls(player.Position, WithinBars).Select(b => b.Position)])) ? portal : null;

    // Nearer the middle of the bars than any of them.
    internal static bool Inside(Point spot, IReadOnlyList<Point> bars)
    {
        if (bars.Count < 4)
            return false;
        var (x, y) = (bars.Average(b => b.X), bars.Average(b => b.Y));
        double FromTheMiddle(Point p) => Math.Sqrt((p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y));
        return FromTheMiddle(spot) < bars.Min(FromTheMiddle);
    }

    // No farther than a prison's own bars stand.
    private const int WithinBars = 3;

    /// <summary>
    /// Shut in by a Bone Prison in a level fought hit and run, a town portal opened between the bars at once (the one beyond them closes): the
    /// way out before what follows strikes, since no step aside is left. False when none was opened, or one stands there already.
    /// </summary>
    // (Diablo turns the lightning on whoever the prison holds: Osmund's portal stood a step beyond the bars, and at 44 %, losing 137 a second,
    // the game was left with Diablo at 46 %; run3927 15:46:27-15:46:32, 23 December 2026. Opened then, it takes 1.7 s; one that stands, 0.7.)
    public async Task<bool> OpenWithinBarsAsync(CancellationToken cancellationToken = default)
    {
        var player = Player();
        if (!_retreat.IsHitAndRun(player.Area) || !Caged(player) || OwnPortalWithinBars(player) is not null
            || !await OpenHereAsync(player, TimeSpan.FromSeconds(1.2), cancellationToken).ConfigureAwait(false)
            || OwnPortalHere(Player(), WithinBars) is not { } portal)
            return false;
        _withinBars = portal.Id;
        Log(_logger, $"Shut in by a Bone Prison: the way out stands between its bars, {Player().Position.DistanceTo(portal.Position):F1} off.");
        return true;
    }

    private bool Caged(MainPlayer here) =>
        _roles.Monsters.CagedBy(here.Position) is not null && !_roles.Teleport.Value.CanUse(new MoveContext(here) { Fleeing = true });

    // The portal remembered for the way back; not one a pack stands round in a level the character clears from its entrance on: by the
    // waypoint and over the ground the character cleared the character comes at them from where the character chooses, with what the character killed still dead.
    // (2026-12-14, the Chaos Sanctuary: back out among them at 09:04, 09:07, 09:10 and 09:22, out of the game 6 to 30 s later
    // each time; back where it was quiet at 09:21, the fight went on.)
    private void Leave(AreaId area, int beset, bool beaten, bool straightOut, Point? cameOutAt)
    {
        // (The Chaos Sanctuary, 2026-12-14 12:03:01: fled from ten at 61%, healed, back through the portal among the same ten, at
        // 38% three seconds later and out of the game, all of it to do again. Its waypoint is a level away.)
        if (ClosedBy(area, beset, beaten, straightOut))
        {
            _tracker.ByTheGround(area);
            Log(_logger, $"{beset} monsters round their portal in {area}: not back through it, but over the ground, from the waypoint.");
        }
        else if (cameOutAt is { } at)
            _tracker.Remember(area, at);
        else
            _tracker.Remember(area);
    }

    // (Nor where that way leads past a boss, alive again or alive still: seven of fifteen Maulers and dolls dead by the Durance's second level, the portal given up for the way "from the
    // waypoint", which is Travincal's, past the High Council; run4363 17:31:50, 28 December 2026.)
    // (Where they were run past, but the way back crosses no other level, it is taken: back out of the portal in the Outer Steppes among the eleven that had driven the character home at
    // 46 %, and home again ten seconds later; run4468 22:55:31-22:56:02. In that day's runs 42 ways back among a pack lasted 20 s in the middle, 17 of them under 15 s, and 68 where
    // nobody stood 77 s; 29 December 2026.)
    // (So too with a ring of them at it: among so many the game is lost, and a new one runs the same way past the same places. Fourteen Death Clans and their like round the portal in the
    // Frozen Tundra, come back among 100 % to 31 % of Kessra's life in a second, and out of the game; run4529 17:49:29, 30 December 2026.)
    // (And from however far, with a ring of them at it: seven Ghosts round the portal by the Countess, five levels from a waypoint; out of it 3 steps from them twice, home again after three
    // seconds and dead after thirty, the levels between long empty; run4570 05:36:42-05:38:06, 31 December 2026.)
    // (With a level or more between, and fewer than a ring: back through it. After 91 flights from five or six come back from over the ground 9 games were lost within a minute and 11 levels
    // never reached again; after 65 come back from through the portal 3 and 9, and sooner there; runs 4600 to 4712. From four Burning Souls and two Horadrim Ancients in Baal's throne room two
    // levels of the Worldstone Keep were walked anew, to the same six and out of the game; run4712 20:08:43-20:09:54, 2 January 2027.)
    private bool ClosedBy(AreaId area, int beset, bool beaten, bool straightOut) => beset > 0 && (straightOut || beaten) && !_tracker.IsBehindABoss(area)
        && (beset >= Ring || (straightOut ? _roles.WaypointNear(area) : _roles.NothingBetween(area)));

    // Whether the character leaves almost as soon as they came back by the portal: a pack stands at it, and stands there again the next time.
    // (Among eleven of the Chaos Sanctuary's, champions with them: left after 2 s at 74 %, back among them and out at 16 %, and back among them a third time; run4395
    // 01:55:50-01:56:21, 29 December 2026.)
    // (Not when they left on an errand: with a mercenary at 30 % two seconds after coming back to Baal's mummies, the character whole, the portal was given up for 50 s on foot, and the
    // mummies healed meanwhile; run4722 22:04:34-22:05:39, 2 January 2027.)
    private bool DrivenStraightOut(DateTime leaving) => _cameBackAt is { } back && leaving - back < StraightOut;

    // (Shorter than a fight that got anywhere: a pack of a dozen takes the character half a minute.)
    private static readonly TimeSpan StraightOut = TimeSpan.FromSeconds(5);

    private DateTime? _cameBackAt;

    // Whether those they stand before have truly taken of their life, and are not only reckoned to.
    // (With their waypoint in the very level a little of it is enough: six round the portal at the Hellforge, left at 63 %, come back among three times for 3, 7 and 1 s and then
    // out of the game with ten of the way's dead lost, their waypoint 154 steps off; run4475 00:35:15-00:36:23, 30 December 2026.)
    // (So too among seven or more, wherever the waypoint is: 30 ways back in among so many lasted 14 s in the middle, 13 of them under 8 s, half a monster killed in each and the game
    // lost in six. Ten round the portal in the Chaos Sanctuary, left at 68 %, come back among ten seconds later: 100 % to 27 % in 2 s; run4512 10:54:18-10:54:26, 30 December 2026.)
    // (Whatever life a rejuvenation just gave is the potion's: three drunk in two seconds among the fourteen in the Frozen Tundra, and home at 100 %; the same run, 17:48:54.)
    private bool Beaten(MainPlayer here, int beset) => beset >= Ring && _roles.Rejuvenated?.Invoke() == true || (here.LifePercent ?? 0) < (_roles.NothingBetween(here.Area) || beset >= Ring
        ? Math.Max(HurtALittle, _options.WayBackClosedUnder) : _options.WayBackClosedUnder);

    private const int HurtALittle = 80;

    // So many round a portal are all about whoever comes out of it.
    private const int Ring = 7;

    // How many the portal is left among (BesetAt): fewer make a pack where the way from the waypoint is all in this level.
    // (Four Pit Lords round it, champions among them, left at 51 %, come back among two minutes of killing on, and 100 % to 59 % of Kessra's life within 2 s of
    // coming out: out of the game; run4479 01:30:37-01:30:59, 30 December 2026.)
    // (And those whose shots take a tenth of their life each, from as far as such a shot flies, whatever the forecast says of them: five Black Souls 21 to 25 from the portal in the
    // Worldstone Keep, 75 % of their lightning resisted, left at 60 % and come back to whole: 45 % four seconds later, and out of the game; run4692 16:03:26-16:03:39. Of six ways
    // back under such fire in the runs from 4650, three met it again within 12 s and two ended in a death; 2 January 2027.)
    private int LeftAmong(Point portal, AreaId area) => AtAWaypoint(portal) ? 0 : Math.Max(BesetAt(portal, least: _roles.NothingBetween(area) ? APack : Crowd), UnderFireAt(portal));

    private int UnderFireAt(Point portal) =>
        Player() is var here && _roles.Monsters.Enemies(portal, HardShotFlies).Count(m => _roles.Monsters.ShootsHard(here, m)) is >= APack and var shooters ? shooters : 0;

    // As far as the Black Souls' bolts were seen to come from (36 to 43 off, run4688 15:28:36 and 15:28:52).
    private const int HardShotFlies = 40;

    // Whether a waypoint stands so near a portal that who stands round the one stands round the other: the way over the ground from it is no better.
    // (Four Urdars round the portal, left at 44 %, and "over the ground" from the waypoint 6 from it, among the same four: 63 % to 22 % before the character had taken
    // a step; run4480 01:59:18-01:59:41, 30 December 2026.)
    private bool AtAWaypoint(Point portal, int within = ClearToOpen) => _reader.ReadObjects().Any(o => o.IsWaypoint && o.Position.DistanceTo(portal) <= within);

    // As far as a pack runs while the level loads round whoever comes back into it.
    // (Eight Zealots left round the character 18 from the Halls of Pain's waypoint stood at it under the loading screen, 2.6 s: 100 % to 73 % before the first key, and 19 % three
    // seconds on; run4668 11:23:37-11:23:55, 2 January 2027.)
    private const int RunUnderALoad = 25;

    /// <summary>
    /// How many stand round the character here, a danger to them that has truly hurt them, with the waypoint of the way back over the ground among them as well as any
    /// portal opened here: both ways back lead in among them. 0: there is a way back.
    /// </summary>
    public int NoWayBackAmong() => Player() is var here && (here.LifePercent ?? 100) < _options.WayBackClosedUnder && AtAWaypoint(here.Position, RunUnderALoad)
        ? BesetAt(here.Position, told: false, least: APack) : 0;

    /// <summary>Whether a portal opened here now would stand among a pack that is a danger to the character and has hurt them: one who can hop opens it clear of them.</summary>
    public bool WayBackClosedHere() => Player() is var here && BesetAt(here.Position, told: false) is > 0 and var beset && Beaten(here, beset) && !_tracker.IsBehindABoss(here.Area)
        && (beset >= Ring || _roles.WaypointNear(here.Area));

    /// <summary>Whether a pack that is a danger to the character stands round them here: no moment to open a portal for an errand, whether it would be come back through or not.</summary>
    // (As many as would close the portal behind them, LeftAmong: four stood round it in the Frigid Highlands, too few for this and enough for that, and the way back from the sale of
    // a magic Splint Mail was the whole level again; run4601 16:01:31-16:01:55, 31 December 2026.)
    public bool BesetHere() => Player() is var here && BesetAt(here.Position, told: false, least: _roles.NothingBetween(here.Area) ? APack : Crowd) > 0;

    // (None with an act boss there: they are worn down through the portal, and walks after them anyway. None either where the
    // fight with them is no danger to them: five monsters said to take 3 % of their life closed the Disused Reliquary to them, the
    // rest of their best area with it, 2026-12-14, 23:23:04.)
    private int BesetAt(Point portal, bool told = true, int least = Crowd)
    {
        // (Those that shoot reach whoever comes out of it from farther off: seven Burning Souls 5 to 17 from the portal in the Plains of Despair, too few of them within 15 to count, left at 25 %,
        // come back among whole, and dead 1.6 s later; run4584 11:10:10-11:10:24, 31 December 2026.)
        var near = _roles.Monsters.Enemies(portal, MonsterStrength.ShotReach).Where(m => m.Position.DistanceTo(portal) <= ClearToOpen || _roles.Monsters.ShootsFar(m)).ToList();
        // (Three are enough where none of their skills hurts them: nobody clears the way in. Four Sand Warriors immune to lightning were left standing round it, and the mercenary, just
        // brought back for 24,426 gold, was dead seven seconds after the way back through it; run4426 12:30:10-12:30:58, 29 December 2026.)
        if (near.Count < least && (near.Count < APack || Player() is var here && near.Count(m => _roles.Monsters.IsImmune(here, m)) < APack)
            || near.Exists(m => _options.AmbushBosses.Contains(m.Class)))
            return 0;
        if (_roles.Threats is not { } threats)
            return near.Count;
        var met = threats.Assess(Player(), portal, near, ThreatStay.Fighting);
        var closed = met.IsDanger || met.MetAtOnce >= _options.PortalClosedFrom;
        if (told)
            Log(_logger, $"{near.Count} round their portal would take {met.MetAtOnce:P0} of their life, all at them at once: {(closed ? "a danger to them" : "no danger to them")}.");
        return closed ? near.Count : 0;
    }

    // How many stand round their standing portal (BesetAt), or null when the character is not to go to it: a pack round it the character would have
    // to go among, with a portal of their own to open instead. (The Chaos Sanctuary's door, run3596 00:05:39: to town at 51 %,
    // their portal 15 off with 15 round it, Venom Lords' fire and a Conviction aura among them; teleported in among them, at 15 %
    // a second later and out of the game.)
    private int? PortalToTake(MainPlayer here, GameObject standing, bool canOpen)
    {
        var beset = BesetAt(standing.Position);
        if (beset == 0 || !canOpen || here.Position.DistanceTo(standing.Position) <= AmongThem || AllUponThem(here, standing))
            return beset;
        Log(_logger, $"Not to their town portal {here.Position.DistanceTo(standing.Position):F0} off: {beset} stand round it; clear of them and another opened.");
        return null;
    }

    /// <summary>Whether their own portal standing here is passed by for a new one, for those that stand round it (as <see cref="PortalToTake"/> decides it).</summary>
    internal bool OwnPortalBeset(MainPlayer player) => OwnPortalHere(player, WholeLevel) is { } standing && player.Position.DistanceTo(standing.Position) > AmongThem
        && ScrollsCarried() > 0 && BesetAt(standing.Position, told: false) > 0 && !AllUponThem(player, standing);

    // Whether one who walks meets no pack at their portal that is not upon them already: another opened at their feet stands among the same ones, and costs its cast on top.
    // (One who can hop opens it clear of them. Five Gloams round a portal 10 off, most of them within 5 of the character: passed by, another cast under their lightning, and out of
    // the game at 12 % life beside it, 2.5 s later; run4406 06:03:22-06:03:25, 29 December 2026.)
    // (And with some upon them already, a portal nearer than another takes to cast and rise is the sooner way out, whoever else stands about. Doom Knights and Venom Lords 3 to 8 off
    // in the Outer Steppes, eleven round the portal 4 off: passed by at 51 %, and out of the game at 14 % a second later; run4584 11:08:06, 31 December 2026.)
    private bool AllUponThem(MainPlayer here, GameObject standing) => !_movement.Can(MobilityKind.Blink, new MoveContext(here, Fleeing: true))
        && (_roles.Monsters.Enemies(standing.Position, ClearToOpen).Count(m => m.Position.DistanceTo(here.Position) > UponThem) < Crowd
            || here.Position.DistanceTo(standing.Position) <= SoonerThanAnother && _roles.Monsters.Enemies(here.Position, UponThem).Any());

    // A pack this near is met within a second, with the character running at it and it at the character.
    private const int AboutToMeet = 18;

    // The steps walked in the time another portal is cast in and rises, about a second.
    private const int SoonerThanAnother = 8;

    // As far as a monster runs up while another portal is cast and rises.
    private const int UponThem = 10;

    private const int WholeLevel = 400;

    // Already as near their portal as they are: in at once.
    private const int AmongThem = 3;

    // So many round a portal are a pack.
    private const int Crowd = 5;

    /// <summary>
    /// Into the portal the character just opened (theirs, or one with no owner, within <paramref name="reach"/>), from
    /// <paramref name="from"/>; true once in town.
    /// </summary>
    // Into the portal the character just opened: clicked through the game's memory (it walks them there), and clicked again every
    // 0.7 s until the character has left the level: a click while the portal still rises is lost, and the general object click
    // then waited 4 s and came at it from another side (5 to 9 s from the cast to town). A second click on a portal is
    // harmless. Logs how long each part took, and the portal's modes.
    public Task<bool> EnterTownPortalAsync(AreaId from, int reach = 12, CancellationToken cancellationToken = default) =>
        EnterTownPortalAsync(from, reach, openAnother: false, which: null, stepAside: true, cancellationToken);

    // openAnother: the character can open a portal of their own where the character stands, so a crowd between them and this one is not fought
    // through: false at once, and the caller opens one at their feet. (Run 2786, the Chaos Sanctuary: blocked 26 off by
    // Doom Knights, three rounds of "clearing the way" and 84 clicks in 9 s, life 73% -> 4%, the mercenary dead and the
    // game left; a new portal rises in about a second.)
    // which: the portal to go into among those standing (the one just opened); null: the nearest of theirs.
    // stepAside: out of lightning while it rises, a second and more after its cast. Not on the way to one that stood before: it counts as rising
    // for a while after it lets them in, and the way through it is the way out of the lightning. (At their portal, Diablo at 64 %, the
    // step aside took the time of the click that led home, and the game was left at 43 %; run3969 00:46:37, 24 December 2026.)
    private async Task<bool> EnterTownPortalAsync(AreaId from, int reach, bool openAnother,
        Func<GameObject, bool>? which, bool stepAside, CancellationToken cancellationToken)
    {
        var started = Now();
        var deadline = started.AddSeconds(8);
        var clicks = 0;
        var fights = 0;
        var lastDistance = double.MaxValue;
        var modes = new List<uint>();
        // Their own mode and distance to it at each change on the way in: what holds them once it is open (a swing, a blow, the walk).
        var own = new List<string>();
        (uint Mode, int Away)? seen = null;
        Point? goal = null;
        DateTime? open = null, leaving = null, held = null;
        var hopped = false;
        _keptOff = null;
        // On this side of it still: a portal leads into town or out of it, so a step over the border of two levels on the way to it is none.
        // (Opened on the edge of the Kurast Bazaar and Upper Kurast, "in after 0.7 s", and 10 s waited for town beside it, three monsters
        // about; run3993 10:49:41-10:49:52, 24 December 2026.)
        bool Here(MainPlayer p) => p.Area == from || (p.Area != AreaId.None && !p.Area.IsTown() && !from.IsTown());

        // Gone from the level: three reads in a row (one read with no player, or a flicker of the loading screen, said
        // the character was in with no click made, and the character stood 10 s under the High Council's fire waiting for town).
        async Task<bool> LeftAsync()
        {
            for (var read = 0; read < 3; read++)
            {
                if (read > 0)
                    await _clock.DelayAsync(TimeSpan.FromMilliseconds(100), "Left", cancellationToken: cancellationToken).ConfigureAwait(false);
                if (_reader.ReadMainPlayer() is { } p && Here(p) && !_reader.ReadMenus().LoadingScreen)
                    return false;
            }

            return true;
        }

        // The first sign of it, asked between two clicks: no click goes after it, into the town behind the loading screen.
        bool Leaving()
        {
            if (_reader.ReadMainPlayer() is { } p && Here(p) && !_reader.ReadMenus().LoadingScreen)
            {
                if (goal is { } to && ((uint)p.Mode, (int)p.Position.DistanceTo(to)) is var now && now != seen && own.Count < 24)
                {
                    seen = now;
                    own.Add($"{(Now() - started).TotalMilliseconds:F0} ms {p.Mode} {now.Item2}");
                }

                return false;
            }

            leaving ??= Now();
            return true;
        }

        while (Now() < deadline)
        {
            if (Leaving() && await LeftAsync().ConfigureAwait(false))
                break;
            leaving = null;
            if (_reader.ReadMainPlayer() is not { } me || !Here(me))
                continue;
            if (_reader.ReadObjects().Where(o => o.Class == ObjectId.TownPortal && me.Position.DistanceTo(o.Position) < reach
                        && (o.Owner.Length == 0 || o.Owner == me.Name) && (which is null || which(o)))
                    .MinBy(o => me.Position.DistanceTo(o.Position)) is not { } portal)
                return false;
            using var home = _roles.Hazards.OnTheWayHome(portal.Position);
            if (modes.Count == 0 || modes[^1] != portal.Mode)
                modes.Add(portal.Mode);
            if (portal.Mode != 1)
                open ??= Now();
            // (A step aside while it rises may take them farther off than the reach: the portal is the one meant all the same.)
            else if (stepAside && await OutOfLightningAsync(cancellationToken, besideIt: true).ConfigureAwait(false))
            {
                reach = Math.Max(reach, 45);
                continue;
            }

            await _roles.Upkeep.Value.DrinkIfNeededAsync(me, cancellationToken: cancellationToken).ConfigureAwait(false);
            // Still rising (mode 1): a click now is lost; clicked the moment it is open (mode 2).
            // (The old way, kept for the measurement against clicking on it from the first sight of it: PortalClicking.)
            if (portal.Mode == 1 && Clicking == PortalClicking.OnceOpen)
            {
                await _clock.DelayAsync(TimeSpan.FromMilliseconds(50), "EnterTownPortal", cancellationToken: cancellationToken).ConfigureAwait(false);
                continue;
            }

            // Clicked twice and no nearer (monsters between them and it, or round them): they are fought off first, and
            // the portal gets its time from then on, wherever the fight took them. (Counted from the start, a pack beaten in 16 s
            // left it none: "not in after 17,3 s, 0 clicks", 91 % life, and off on foot for the waypoint two levels away; run3916
            // 13:05:27, 23 December 2026. Three fights at most, so it ends.)
            var distance = me.Position.DistanceTo(portal.Position);
            var noNearer = clicks >= 2 && distance > 3 && distance >= lastDistance - 1;
            held = noNearer ? held ?? Now() : null;
            // (A lone boss's blows only lose the clicks: nothing stands in the way.)
            if (noNearer && _roles.Monsters.Enemies(me.Position, 12).ToList() is { Count: > 0 } between && between is not [{ Type: MonsterType.Unique or MonsterType.SuperUnique }])
                _keptOff ??= distance;
            else if (distance <= 3 || distance <= _keptOff - 2)
                _keptOff = null;
            // (Shut in among them, and a staff that teleports on their weapon swap: onto the portal.)
            if (noNearer && !hopped && portal.Mode != 1 && _roles.HopWithStaff is { } hop && _roles.Monsters.Enemies(me.Position, 12).Any())
            {
                hopped = true;
                if (await hop(portal.Position, cancellationToken).ConfigureAwait(false))
                {
                    Log(_logger, $"The town portal is {distance:F0} away and monsters keep them from it: a hop onto it with their staff.");
                    continue;
                }
            }

            // Clicked twice and no nearer with no monster about: the portal stands where their clicks do not take them (beyond a
            // wall the game's walk does not go round). One opened where the character stands is quicker than 8 s of clicks.
            // (Travincal, Hell, 18 December 2026: 5 off beyond the temple's wall, 72 clicks in 8.5 s, the character never moved.)
            if (clicks >= 2 && distance > 3 && distance >= lastDistance - 1 && openAnother && !_roles.Monsters.Enemies(me.Position, 12).Any())
            {
                Log(_logger, $"The town portal is {distance:F0} away and their clicks take them no nearer: opening one where the character stands instead.");
                return false;
            }

            // (Nor for a lone boss about: its blow stuns them and loses the clicks, nothing stands in the way. Kessra, 7 from the portal at 38 % life, struck once by Hephasto, gave it
            // up after two clicks, had another to open and died 2 s later; run4491 04:15:48-04:15:51, 30 December 2026.)
            if (clicks >= 2 && distance > 3 && distance >= lastDistance - 1 && openAnother && _roles.Monsters.Enemies(me.Position, 12).ToList() is { Count: > 0 } barring
                && (clicks >= LostToBlows || barring is not [{ Type: MonsterType.Unique or MonsterType.SuperUnique }]))
            {
                Log(_logger, $"The town portal is {distance:F0} away and monsters keep them from it: opening one where the character stands instead.");
                return false;
            }

            // (Never a boss: it is what the character leaves, and it is the blow that stuns them that loses the clicks, not a wall of monsters.
            // Clicked on. Kessra, 4 from the portal at 61 % life, stunned by Duriel, fought Duriel for 2 s "to clear the way" and left the game at 20 %,
            // Duriel's lost life gone with it, run4096 14:48:17-14:48:20, 25 December 2026; Osmund the same, 23 December, 10:47:28.)
            // (Nor one none of their skills hurts: clicked on until it steps aside. Two Scarabs, immune to lightning, in a passage of the Maggot Lair, the portal 5 off: "clearing the way"
            // twice, 42 % to 19 % of Kessra's life, and out of the game; run4422 11:35:10-11:35:15, 29 December 2026.)
            if (clicks >= 2 && distance > 3 && distance >= lastDistance - 1 && fights < 3 && _roles.Monsters.Enemies(me.Position, 12).Where(m => !_roles.Monsters.IsImmune(me, m)).ToList() is { Count: > 0 } about
                && (!about.Any(Leads) || FightsBesideALeader(Now() - held, about.Count(m => !Leads(m) && m.Position.DistanceTo(me.Position) <= AmongThem))))
            {
                fights++;
                Log(_logger, $"The town portal is {distance:F0} away and monsters keep them from it: clearing the way.");
                await ClearTheWayAsync(besideALeader: about.Any(Leads), cancellationToken).ConfigureAwait(false);
                deadline = Now().AddSeconds(8);
                reach = Math.Max(reach, 45);
                clicks = 0;
                lastDistance = double.MaxValue;
                continue;
            }

            // (Led away by that fight, with room round the character: another opened there is quicker than the way back past them.)
            if (fights > 0 && distance > StandingTaken && !_roles.Monsters.Enemies(me.Position, RoomForAnother).Any())
            {
                Log(_logger, $"The way to the town portal cleared {distance:F0} off it, nobody within {RoomForAnother}: another is quicker.");
                return false;
            }

            lastDistance = distance;
            goal = portal.Position;

            var unit = new UnitRef(UnitType.Object, portal.Id, portal.Position);
            if (Clicking == PortalClicking.Repeated && _roles.Clicks is IRepeatedUnitClicks repeated)
            {
                // (Their life, the monsters that keep them from it and the portal itself looked at again in between.)
                clicks += await repeated.InteractUntilAsync(unit, Leaving, TimeSpan.FromMilliseconds(700), cancellationToken).ConfigureAwait(false);
                continue;
            }

            await _roles.Clicks.InteractAsync(unit, cancellationToken: cancellationToken).ConfigureAwait(false);
            clicks++;
            var next = Now().AddMilliseconds(350);
            while (Now() < next && !Leaving())
                await _clock.DelayAsync(TimeSpan.FromMilliseconds(15), "EnterTownPortal", cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        var left = await LeftAsync().ConfigureAwait(false);
        Log(_logger, $"Into the town portal: {(left ? "in" : "not in")} after {(Now() - started).TotalSeconds:F1} s, {clicks} clicks, portal modes [{string.Join(", ", modes)}]"
            + $"{(open is { } o && leaving is { } l ? $"; open {(o - started).TotalMilliseconds:F0} ms after it was seen, leaving {(l - started).TotalMilliseconds:F0} ms after" : "")}{(own.Count > 0 ? $"; their mode and distance: {string.Join(", ", own)}" : "")}.");
        Last = Last with { Seen = started, Open = open, Leaving = left ? leaving ?? Now() : null, Clicks = clicks };
        if (!left)
            return false;
        await _transitions.WaitWhileLoadingAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        // (A load under way keeps this wait going by itself; without one the click took them nowhere, and the next is not kept waiting.)
        return await _transitions.WaitForAreaAsync(Town, seconds: 3, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Their own town portal in this level within <paramref name="reach"/>, if one stands.</summary>
    public GameObject? OwnPortalHere(MainPlayer player, int reach)
    {
        ArgumentNullException.ThrowIfNull(player);
        return _reader.ReadObjects().Where(o => o.Class == ObjectId.TownPortal && o.Owner == player.Name && player.Position.DistanceTo(o.Position) <= reach)
            .MinBy(o => player.Position.DistanceTo(o.Position));
    }

    /// <summary>Their own town portal in this level where one teleport from where the character stands lands, if one stands and the character can cast it.</summary>
    /// <param name="player">Them.</param>
    public GameObject? OwnPortalOneHopOff(MainPlayer player) =>
        OwnPortalHere(player, OneHop) is { } portal && _roles.Reaches(player.Position, portal.Position)
            && _movement.Can(MobilityKind.Blink, new MoveContext(player, Fleeing: true)) && _roles.Teleport.Value.CanUse(new MoveContext(player) { Fleeing = true }) ? portal : null;

    // No teleport goes farther.
    private const int OneHop = 40;

    /// <summary>
    /// Opens a town portal where the character stands and leaves it standing (not taken): a way out ready for a boss fight, to walk
    /// into instead of casting one under the blows, and back through from town with the boss still hurt (a level with
    /// no player in it stands still: its monsters do not heal). False when none could be opened.
    /// </summary>
    public async Task<bool> OpenPortalHereAsync(CancellationToken cancellationToken = default)
    {
        // (On foot one 43 steps off was too far with four of the High Council beside the character; run4355 14:37:49, 28 December 2026.)
        if (Player() is var here && OwnPortalHere(here, _movement.Can(MobilityKind.Blink, new MoveContext(here, Fleeing: true)) ? 60 : OnFootWithin) is not null)
            return true;
        // Clear of a pack first, as before a town trip: the cast and the portal's coming stand them still for half a second and
        // more. (At the Chaos Sanctuary's entrance the character opened it beside four Doom Knights on the stairs, and 3 s later stood
        // among them at 59 %, run3584 22:09:04-22:09:07; six tries ended the same way, and the character went levelling.)
        await ClearOfPackCore("clear of them before the way out", "Before the way out", cancellationToken, leaving: true).ConfigureAwait(false);
        return await OpenHereAsync(Player(), TimeSpan.FromSeconds(3), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Opens a town portal where the character stands at once, whoever is beside them: for a portal that ends the fight by opening, as it turns the Ancients to stone.
    /// Anywhere else <see cref="OpenPortalHereAsync"/>, which gets clear of a pack first. False when none could be opened.
    /// </summary>
    /// <param name="cancellationToken">Ends the cast early.</param>
    // (Of the 1.4 s from a roll refused to the three being stone, 0.9 went on a Shadow Master beside them and a walk clear of them: 91 % of their life to 39 meanwhile, out of the game
    // half a second before the portal would have stood, and the mercenary dead a few rolls before; run4532 18:32:38-18:32:40, 30 December 2026.)
    public Task<bool> OpenPortalAtOnceAsync(CancellationToken cancellationToken = default) => OpenHereAsync(Player(), TimeSpan.FromSeconds(3), cancellationToken);

    /// <summary>
    /// In a hit-and-run level, with nothing near and their own portal some teleports behind (on foot: 25 steps, and a pack a short run ahead), another opened where the character
    /// stands (the old one closes): the way out, and the way back to where the character had got to, come along with them.
    /// </summary>
    // (2026-12-14, 08:54:30: 200 steps and 13 kills into the Chaos Sanctuary, at 46% and cursed, their portal still stood at the
    // entrance: out of the game, and everything killed was back.)
    public async Task BringPortalAlongAsync(CancellationToken cancellationToken = default)
    {
        var player = Player();
        // (On foot it is a way out only a run away: within what the survival policy counts as close, 40.)
        var hops = _movement.Can(MobilityKind.Blink, new MoveContext(player, Fleeing: true));
        var within = hops ? BroughtWithin : OnFootWithin;
        // (Before a pack that strikes hard as near as in a fight: of 337 flights on foot to a portal within 15 steps five were lost, of two to one 16 off with a crowd about both; runs 4640 to
        // 4704. Seven dead in Baal's throne room, and four Soul Killers met 27 steps on, no other opened on the way as the last was within 25: the game left; run4704 18:19:47-18:19:51,
        // 2 January 2027.)
        // (And once such a pack is about to be met, one no farther than another takes to open: seen 26 off, the portal opened there and then, and met 26 steps past it. Of the flights after
        // one opened with the nearest 24 to 28 off 12 of 30 came out of the game, with it 14 to 18 off 4 of 34; runs 4650 to 4707. A unique Serpent Magus and its pack in Baal's throne
        // room: run4707 18:56:47-18:56:52, 2 January 2027.)
        var hard = _roles.Monsters.Enemies(player.Position, FoughtHere).Where(m => _roles.Monsters.StrikesHard(player, m)).ToList();
        var near = hard.Exists(m => m.Position.DistanceTo(player.Position) <= AboutToMeet) ? SoonerThanAnother : ByOwnPortalInAFight;
        if (!_retreat.IsHitAndRun(player.Area) || Now() < _bringNotBefore
            || StandsWithin(player, within) && (hops || StandsWithin(player, near) || hard.Count < APack)
            || ScrollsCarried() <= ScrollsKept)
            return;
        // (On foot as near as in a fight, StruckWithin: of 34 games left in runs 4690 to 4702, three came within 6 s of a portal not opened for the nearest 12 or 13 off, the last one far
        // behind; run4702 18:10:32, a Horadrim Ancient 13 off and the portal 54 behind three seconds later, 2 January 2027.)
        if (_roles.Threats.Disturbed(_roles.Monsters, player, hops ? ClearToOpen : StruckWithin))
        {
            NotBrought(player, "one within reach or a shot on its way");
            return;
        }

        // (One who walks needs it for the fight ahead, and opens it once that is in sight: through ground already cleared eight were opened in 28 s, half a second and a
        // scroll each; run4388 22:50:17-22:50:45, 28 December 2026.)
        // (Nor for a straggler or two, who send nobody home: 19 opened in five minutes of Hell's Jail, fights of 0 to 1 % of a life; run4389 23:21-23:22, 28 December 2026.)
        // (Nor as soon as a pack is in sight, 45 off: the character ran on to it, and the portal just opened stood 41 behind them among ten in the Chaos Sanctuary, too far to flee
        // to at 56 % of their life; run4400 03:51:31-03:51:47, 29 December 2026.)
        // (But for two once the last is no way out any more: two archers fought 47 steps past it, a unique Infidel and its pack come up to them, and out of the game at 56 % with
        // a dozen killed for nothing; run4406 05:55:08-05:55:20, 29 December 2026.)
        // (But for one that strikes hard: ordinary Venom Lords one at a time, three more behind the first, and no portal could be opened with them in reach: out of the game at 52 %
        // after seven minutes in the Chaos Sanctuary; run4509 09:43:28-09:43:36, 30 December 2026.)
        if (!hops && !WorthAWayOut(player, [.. _roles.Monsters.Enemies(player.Position, FoughtHere)], StandsWithin(player, WalkedTo) ? APack : AFew))
            return;
        // (Nor for a pack that can do next to nothing to them: 36 opened in six minutes of Hell's Black Marsh and Tower, a scroll and half a second each, before Devilkin and
        // Ghosts foreseen to take 0 to 2 % of a life; run4583 10:27:57-10:34:10, 31 December 2026.)
        if (!hops && NextToNothing(player, [.. _roles.Monsters.Enemies(player.Position, FoughtHere)]))
            return;
        // (Nor with a pack running up at one whose traps are still to be laid: 0.6 s for the portal, four champion Urdars 3 off as it stood and a unique one's pack the next time, no trap
        // laid before they were there, none of them killed, and the game left twice; run4489 03:39:57-03:40:06 and 03:40:49-03:40:55, 30 December 2026. The fight opens one after its first
        // traps: WayOutKeptNear.)
        if (!hops && _roles.TrapsFirst is { } first && _roles.Monsters.Enemies(player.Position, FoughtHere).Any(m => MonsterQueries.OnTheMove(m) && first(player, m)))
            return;
        // (Nor in the line of one whose shots hit hard, who hits whoever stands still for the cast: of 29 opened in sight of Black Souls, 13 were followed by a loss of 15 % of their life
        // or more within 6 s, of 1,082 others 129; runs 4650 to 4693, 2 January 2027. Behind a wall first; with none near, here and now all the same: waited for, until out of the line, 0.64
        // were opened a visit to Hell's Worldstone Keep Level 2 instead of 1.7 to 2, and 2 of 15 games came past it instead of 11 of 32; held back before seven Black Souls 26 off, and the
        // game left two seconds later for want of it, run4700 17:28:04.)
        if (!hops && HardShotsInLine(player) is { Count: > 0 } shooters)
        {
            if (Combat.TakeCover.Spot(_roles.Grid.GridHere(), player.Position, shooters, [.. _roles.Monsters.Enemies(player.Position, FoughtHere)]) is { Seen: 0 } cover)
            {
                await Steps.MarkAsync("behind a wall, before opening the way out", cancellationToken).ConfigureAwait(false);
                await _movement.MoveAsync(new MoveRequest(cover.At) { Quick = true, Straight = true, OnFootFirst = true, OnTheSpot = true }, cancellationToken).ConfigureAwait(false);
                // (Where they stood, where to, where they got to, and how far those who see them now have walked meanwhile: the step not made, or the spot no cover any more?)
                var (from, seeing) = (player.Position, HardShotsInLine(player = Player()));
                Log(_logger, $"Behind a wall from {shooters.Count} whose shots hit hard, before the way out is opened: {seeing.Count} see the character there. From {from} to {cover.At}, {player.Position.DistanceTo(cover.At):F1} off it now"
                    + string.Concat(seeing.Take(3).Select(m => $"; {m.Class} {m.Position.DistanceTo(player.Position):F0} off{(shooters.FirstOrDefault(s => s.Id == m.Id) is { } was ? $", walked {was.Position.DistanceTo(m.Position):F0}" : ", not among them before")}")) + ".");
            }
        }

        _heldSince = null;
        // (How far the one left behind was, if it is seen at all: the game drops objects of rooms far off.)
        var behind = OwnPortalHere(player, int.MaxValue) is { } old ? $"{player.Position.DistanceTo(old.Position):F0} behind" : "out of sight";
        Log(_logger, $"Their portal brought along: the last one {behind}{(hops ? "" : $"; for {ForWhom(player)}")}.");
        if (!await OpenHereAsync(player, TimeSpan.FromSeconds(1.2), cancellationToken).ConfigureAwait(false))
            _bringNotBefore = Now().AddSeconds(10);
    }

    /// <summary>
    /// On a walk through a hit-and-run level, on foot: a pack that strikes hard comes at the character, and their portal stands a short run behind, clear of it: back there first, so that the
    /// fight is beside the way out. True when the character went.
    /// </summary>
    /// <param name="cancellationToken">Ends the run early.</param>
    // (Of the 41 games left or lost in runs 4695 to 4712, 14 had a portal opened within the ten seconds before, for that very pack, and 13 to 60 steps behind by then: opened with Doom Knights
    // and two unique ones' packs 22 off, the character went on for a shrine, met nineteen of them 21 steps past it, and a cleared way through two levels was lost; run4712 19:59:15-19:59:22,
    // 2 January 2027.)
    public async Task<bool> MeetAtPortalAsync(CancellationToken cancellationToken = default)
    {
        var player = Player();
        if (Now() < _notBackBefore || _movement.Can(MobilityKind.Blink, new MoveContext(player, Fleeing: true)) || !_retreat.IsHitAndRun(player.Area)
            || OwnPortalHere(player, BackAtMost) is not { Position: var portal } || player.Position.DistanceTo(portal) is var off && off <= SoonerThanAnother)
            return false;
        var hard = _roles.Monsters.Enemies(player.Position, SeenComing).Where(m => _roles.Monsters.StrikesHard(player, m)).ToList();
        if (hard.Count < APack || !hard.Exists(MonsterQueries.OnTheMove) || !StandsBehind(off, [.. _roles.Monsters.Enemies(portal, BackAtMost + SeenComing).Select(m => m.Position.DistanceTo(portal))]))
            return false;
        // (Once for a pack: one that does not follow there is met where it stands.)
        _notBackBefore = Now() + OnceForAPack;
        await Steps.MarkAsync("back to their portal, to fight beside it", cancellationToken).ConfigureAwait(false);
        Log(_logger, $"Back to their portal {off:F0} behind, to fight beside it: {ForWhom(player)}.");
        var grid = _roles.Grid.GridHere();
        for (var left = off; left > BesideIt;)
        {
            var path = grid.FindPathTo(player.Position, p => p.DistanceTo(portal) <= BesideIt - 1, maxLength: _options.MaxPath);
            if (path is not { Count: > 1 })
                break;
            await _movement.MoveAsync(new MoveRequest(path[Math.Min(path.Count - 1, _options.WalkSteps)]) { Quick = true, Straight = true, OnFootFirst = true }, cancellationToken).ConfigureAwait(false);
            player = Player();
            // (Held up: whoever holds the character there is fought there.)
            if (player.Position.DistanceTo(portal) is var now && now > left - 2)
                break;
            left = now;
        }

        Log(_logger, $"Beside their portal, {player.Position.DistanceTo(portal):F0} off it: life {player.LifePercent}%, the nearest {_roles.Monsters.Enemies(player.Position, FoughtHere).Select(m => m.Position.DistanceTo(player.Position)).DefaultIfEmpty(FoughtHere).Min():F0} off.");
        return true;
    }

    // Whether a portal so far off is behind the character, seen from every monster: each farther from it (theirs) than the character is, by a few steps.
    internal static bool StandsBehind(double off, IReadOnlyCollection<double> theirs) => theirs.All(t => t >= off + 2);

    // From how far off a pack is seen to come, how far back the character goes to meet it, how near the portal is beside it, and for how long it is not done again.
    private const int SeenComing = 22, BackAtMost = 32, BesideIt = 5;
    private static readonly TimeSpan OnceForAPack = TimeSpan.FromSeconds(15);
    private DateTime _notBackBefore;

    /// <summary>
    /// In a fight of a hit-and-run level, on foot, with the character's own portal more than a second's run off: another opened where they stand, the monsters about them or not. False when none
    /// was opened. (One who can hop opens it clear of them.)
    /// </summary>
    /// <param name="cancellationToken">Ends the cast early.</param>
    public async Task<bool> BringPortalIntoFightAsync(CancellationToken cancellationToken = default)
    {
        var player = Player();
        if (_movement.Can(MobilityKind.Blink, new MoveContext(player, Fleeing: true)) || !_retreat.IsHitAndRun(player.Area) || Now() < _bringNotBefore || StandsWithin(player, ByOwnPortalInAFight)
            || !WorthAWayOut(player, [.. _roles.Monsters.Enemies(player.Position, OnFootWithin)], AFew) || ScrollsCarried() <= ScrollsKept
            || NextToNothing(player, [.. _roles.Monsters.Enemies(player.Position, OnFootWithin)]))
            return false;
        if (WaitsForRoom())
        {
            NotBrought(player, $"in the fight, with one that strikes hard within {StruckWithin}");
            return false;
        }

        _heldSince = null;
        await Steps.MarkAsync("opening another way out", cancellationToken).ConfigureAwait(false);
        Log(_logger, "The fight has led away from their portal: another opened here.");
        if (await OpenHereAsync(player, TimeSpan.FromSeconds(1.2), cancellationToken).ConfigureAwait(false))
            return true;
        _bringNotBefore = Now().AddSeconds(10);
        return false;
    }

    /// <summary>
    /// Whether a way out opened among the monsters waits until the character is out of the reach of those that strike hard: the cast stands them still for half a second and more.
    /// For a few seconds at most, as one that keeps up with the character never gives them room.
    /// </summary>
    // (Three opened among Venom Lords in five minutes, each the end of its try: 93 % of their life to 52, 76 to 44 and 80 to 53 within 3 s, home by the portal that had cost it;
    // run4471 23:24:02, 23:28:02 and 23:29:25, 29 December 2026.)
    public bool WaitsForRoom()
    {
        var player = Player();
        // (One that shoots, behind a wall, hits nobody from there: round a corner from nine Black Souls for two seconds, and no way out opened, as they stood within 10; the game left at
        // 23 % of their life, run4699 17:19:03-17:19:07, 2 January 2027.)
        if (!_roles.Monsters.Enemies(player.Position, StruckWithin).Any(m => _roles.Monsters.StrikesHard(player, m)
            && (!_roles.Monsters.ShootsFar(m) || HardShotsInLine(player).Exists(s => s.Id == m.Id))))
            return false;
        if (_heldSince is not { } since || Now() - since > 2 * LongestHeld)
            _heldSince = since = Now();
        return Now() - since < LongestHeld;
    }

    /// <summary>Whether a wall stands between the character and every monster about, and none is at arm's length: a portal's cast is time the character has there, whatever their life.</summary>
    public bool SeenByNone()
    {
        var player = Player();
        var about = _roles.Monsters.Enemies(player.Position, HardShotFlies).ToList();
        if (about.Exists(m => m.Position.DistanceTo(player.Position) <= ArmsLength))
            return false;
        var grid = _roles.Grid.GridHere();
        return !about.Exists(m => grid.IsLineClear(m.Position, player.Position));
    }

    private const int ArmsLength = 4;

    // Those whose shots hit hard, as far off as such a shot flies, with nothing between them and the character.
    private List<Monster> HardShotsInLine(MainPlayer player)
    {
        var shooters = _roles.Monsters.Enemies(player.Position, HardShotFlies).Where(m => _roles.Monsters.ShootsHard(player, m)).ToList();
        if (shooters.Count == 0)
            return shooters;
        var grid = _roles.Grid.GridHere();
        return [.. shooters.Where(m => grid.IsLineClear(m.Position, player.Position))];
    }

    // As near as every step back in a fight keeps to it. (At 25 steps, 35 of 58 games left in a night had their portal more than 14 off, over a second's run: hemmed in by three
    // champion Venom Lords, 89 % to 43 % life in 2 s, the portal 21 off; run4502 08:20:48, 30 December 2026.)
    private const int ByOwnPortalInAFight = Combat.ByOwnPortal.Near;

    // As far as a blow or a breath of fire reaches while the cast lasts, and the most a way out waits for room.
    private const int StruckWithin = 10;
    private static readonly TimeSpan LongestHeld = TimeSpan.FromSeconds(5);
    private DateTime? _heldSince;

    // Why no way out is opened with a pack about that is worth one: told once in two seconds.
    private DateTime _notBroughtTold;

    private void NotBrought(MainPlayer player, string why)
    {
        if (Now() - _notBroughtTold < TimeSpan.FromSeconds(2) || !WorthAWayOut(player, [.. _roles.Monsters.Enemies(player.Position, FoughtHere)], APack))
            return;
        _notBroughtTold = Now();
        Log(_logger, $"No way out opened here yet: {why}; {ForWhom(player)}.");
    }

    // Whether their portal stands within (reach): the one seen, or the last one opened, which the game drops from its objects some way off.
    private bool StandsWithin(MainPlayer player, int reach) => OwnPortalHere(player, reach) is not null
        || _tracker.Opened is { } left && left.Area == player.Area && player.Position.DistanceTo(left.At) <= reach;

    private bool WorthAWayOut(MainPlayer player, IReadOnlyCollection<Monster> inSight, int pack) =>
        inSight.Count >= pack || inSight.Any(m => m.Type is MonsterType.Champion or MonsterType.Unique or MonsterType.SuperUnique || _roles.Monsters.StrikesHard(player, m));

    // Those a portal is opened for, nearest first: their kind, how far off, and what makes one alone enough.
    private string ForWhom(MainPlayer player) => string.Join(", ", _roles.Monsters.Enemies(player.Position, FoughtHere).OrderBy(m => m.Position.DistanceTo(player.Position)).Take(5)
        .Select(m => $"{m.Class} {m.Position.DistanceTo(player.Position):F0} off{(m.Type == MonsterType.Normal ? "" : $" ({m.Type})")}{(_roles.Monsters.StrikesHard(player, m) ? " that strikes hard" : "")}"));

    // Whether they are ordinary ones that a whole fight with takes no more than a scratch: nobody flees from those.
    // (Those that strike hard too: a blow of theirs is counted in what the fight takes. Seventeen were opened in three minutes of Hell's Arreat Plateau, most of them for an Imp or
    // two foreseen to take 0 to 2 % of a life, and the character went home for more scrolls; run4660 09:01:38-09:04:28, 2 January 2027. Of 5,897 packs foreseen to take under 5 %,
    // 41 took half a life or more, the Ancients and other bosses' fights among them.)
    private bool NextToNothing(MainPlayer player, List<Monster> inSight) =>
        !inSight.Exists(m => m.IsElite)
        && _roles.Threats?.Assess(player, player.Position, inSight, ThreatStay.Fighting) is { Grade: ThreatGrade.Harmless or ThreatGrade.Nuisance, LifeShare: < AScratch };

    // The share of their life.
    private const double AScratch = 0.05;

    // Back among several that shoot, whom a level with nobody in it keeps where the character left them: out of their lines before the next way out is
    // opened, which the character then also comes back by. (Out beside three of Baal's cold mages, half a second spent opening it there, and at each of the next three
    // returns out among them again: 100 % to 48 % of their life in 7 s, 70 % in 1 s, 46 % in 7 s, home each time; run4286 00:20:37-00:21:29, 28 December 2026.)
    private async Task OutOfTheirSightAsync(CancellationToken cancellationToken)
    {
        var player = Player();
        if (!_retreat.IsHitAndRun(player.Area) || _roles.OutOfSight?.Invoke(player) is not { } to)
            return;
        await Steps.MarkAsync("out of the sight of those that shoot, before opening the way out", cancellationToken).ConfigureAwait(false);
        if (await _movement.MoveAsync(new MoveRequest(to) { CastTo = to, Quick = true, Only = MobilityKind.Blink }, cancellationToken).ConfigureAwait(false) != MobilityKind.Blink)
            return;
        _roles.LandedClear?.Invoke();
        Log(_logger, $"Out of the portal among several that shoot: hopped to {to}, {player.Position.DistanceTo(to):F0} off, out of their sight.");
    }

    // Back in a hit-and-run level, where the portal the character came by closed behind them: another at once, whatever is near. (2026-12-14,
    // 09:10:40: back 320 steps into the Chaos Sanctuary, never again with nothing near to open one; at 50% out of the game.)
    private async Task AnotherWayOutAsync(CancellationToken cancellationToken)
    {
        var player = Player();
        if (!_retreat.IsHitAndRun(player.Area) || OwnPortalHere(player, 12) is not null || ScrollsCarried() <= ScrollsKept)
            return;
        // (Clear of those that followed first, as before any portal, where that takes a hop: opened with Blood Lords 11 off, it stood among them; run4293 01:29:40, 28 December 2026.)
        if (_movement.Can(MobilityKind.Blink, new MoveContext(player, Fleeing: true)))
        {
            await ClearOfPackCore("clear of them before the next way out", "Before the next way out", cancellationToken, leaving: true).ConfigureAwait(false);
            player = Player();
        }

        await OpenHereAsync(player, TimeSpan.FromSeconds(1.2), cancellationToken).ConfigureAwait(false);
    }

    // How far behind their portal may stand, how clear it is to be round them to open another, and the scrolls not used for it.
    // Three teleports back is still a way out: at 35 (one hop) the character opened one after nearly every hop, 6 in 30 s in the
    // Chaos Sanctuary (run2777, 09:04:06-09:05:22), each one closing the last. And the one left behind is measured where
    // it was opened (PortalTracker.Opened): the game drops it from its objects a hop or two later, and the character opened 5 in 7 s
    // with it "out of sight" (run2780 10:18:43-10:18:50, run2781).
    // (A pack within FoughtHere is met some OnFootWithin steps on at the farthest: they are struck at, or strike, from a few steps off.)
    private const int BroughtWithin = 3 * OneHop, OnFootWithin = 25, FoughtHere = OnFootWithin + 7, ClearToOpen = 15, APack = 3, AFew = 2;

    // The scrolls left for a flight: no portal is brought along with them.
    internal const int ScrollsKept = 3;

    // As far as one who walks still flees to it (the survival policy's own "close").
    private const int WalkedTo = 40;

    // Within how far of the portal come out of two monsters are a pack to be clear of by a whole hop: what runs up in the second the next portal takes.
    private const int PackAbout = 25;

    private DateTime _bringNotBefore;

    // The town portals the tome still holds (1 for a scroll), 0 once it is gone.
    private int ChargesOf(Item book) =>
        _reader.ReadInventory().Items.FirstOrDefault(i => i.Id == book.Id) is { } now ? now.GetStat(StatId.Quantity) ?? 1 : 0;

    private async Task<bool> OpenHereAsync(MainPlayer player, TimeSpan wait, CancellationToken cancellationToken)
    {
        var items = _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
        var book = items.FirstOrDefault(i => i.Class == ItemId.TomeOfTownPortal && (i.GetStat(StatId.Quantity) ?? 0) > 0)
            ?? items.FirstOrDefault(i => i.Class == ItemId.ScrollOfTownPortal);
        if (book is null)
            return false;
        // (The one that stands closes as the new one opens: taken for the new one, nothing was waited for.)
        // (And wherever it stands: it opens where the character was as the charge went, and a step out of a storm meanwhile leaves it behind. Looked for within 12
        // only, 25 steps out of a Blizzard, it was waited for 3 s among the High Council; run4215 03:45:07-11, 27 December 2026.)
        List<GameObject> Own() => [.. _reader.ReadObjects().Where(o => o.Class == ObjectId.TownPortal && o.Owner == player.Name)];
        var before = Own().Select(o => o.Id).ToHashSet();
        GameObject? New() => Own().Find(o => !before.Contains(o.Id));
        if (!await CastTownPortalAsync(book, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            var charges = ChargesOf(book);
            _ui.ClickRightPanel(_inventory.CentreOf(book), right: true);
            // (Until the tome has a charge fewer, or the scroll is gone; 300 ms caps a click the game did not take.)
            await _clock.UntilAsync(() => ChargesOf(book) < charges, TimeSpan.FromMilliseconds(300), "OpenPortalHere", cancellationToken).ConfigureAwait(false);
            await _inventory.CloseAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            _roles.Panels.ClosePanels();
        }

        await _clock.UntilAsync(() => New() is not null, wait, "OpenPortalHere", cancellationToken).ConfigureAwait(false);
        var portal = New();
        var opened = portal is not null;
        if (portal is not null)
            _tracker.Open(player.Area, portal.Position);
        Log(_logger, opened ? $"A town portal opened in {player.Area}, left standing as the way out." : "The town portal to leave standing did not open.");
        return opened;
    }

    /// <summary>In town with their portal to <paramref name="area"/> standing: through it (true once there).</summary>
    public async Task<bool> ReturnThroughPortalAsync(AreaId area, CancellationToken cancellationToken = default)
    {
        if (Player().Area != Town || _tracker.Area != area)
            return false;
        await IntoSightAsync(cancellationToken).ConfigureAwait(false);
        if (!Standing())
            return false;
        if (_roles.Ready is { } ready)
            await ready(cancellationToken).ConfigureAwait(false);
        Log(_logger, $"Back to {area} through their town portal.");
        if (!await _roles.Bus.InvokeAsync<bool>(new Interaction.UseObject(ObjectId.TownPortal, () => _reader.ReadMainPlayer() is { } p && p.Area == area, PortalBack()?.Id), cancellationToken).ConfigureAwait(false))
            return false;
        await _transitions.WaitWhileLoadingAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        await CameThroughAsync(area, cancellationToken).ConfigureAwait(false);
        return Player().Area == area;
    }

    // Just come through their portal: clear of who waits at it, and another way out opened.
    private async Task CameThroughAsync(AreaId area, CancellationToken cancellationToken)
    {
        // (A level run through on foot: on at once, away from whoever stands there. A bear called beside one of the High Council and a walk clear of it took two seconds, and
        // two of its blows, cursed, all but 28 % of their life, 51 steps from the stairs they had come for; run4366 18:21:57-18:22:00, 28 December 2026.)
        if (_tracker.IsBehindABoss(area) && !_movement.Can(MobilityKind.Blink, new MoveContext(Player(), Fleeing: true)))
        {
            _arrivedAt = Now();
            return;
        }

        // (Before the step clear: out among sixteen Black Rogues the mercenary had two seconds to live, and the cast came as they fell; run4420 10:39:29-10:39:31, 29 December 2026.)
        if (_roles.BlindCrowd is { } blind)
            await blind(cancellationToken).ConfigureAwait(false);
        await ClearOfPortalArrivalAsync(cancellationToken).ConfigureAwait(false);
        await OutOfTheirSightAsync(cancellationToken).ConfigureAwait(false);
        await AnotherWayOutAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Just through a town portal into danger (the portal the character left beside a boss, the boss waiting on it): away at
    /// once, before anything else. A boss within 15 or 4 monsters within 8: a teleport 18 or more from them, out of
    /// fire, with a clear line back (else away anyway), else a walk. (Back through the portal beside Diablo, the character
    /// stood in their lightning at 8% the next second and died.)
    /// </summary>
    public Task ClearOfPortalArrivalAsync(CancellationToken cancellationToken = default)
    {
        _arrivedAt = Now();
        // (Which boss waited at the portal, for the next way back: BackWorkAsync.)
        var player = Player();
        var waits = _roles.Monsters.Enemies(player.Position, _options.BossRange).FirstOrDefault(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique);
        _tracker.CameOut(player.Area, waits?.Class, waits?.LifePercent ?? 100);
        return ClearOfPackCore("away from the portal", "Out of the portal", cancellationToken);
    }


    // Clear of a pack round them, as on coming out of a portal: the step `doing` only when the character moves, the log line `said`.
    // True when they were not walked clear of but stand stunned round the character.
    private async Task<bool> ClearOfPackCore(string doing, string said, CancellationToken cancellationToken, bool leaving = false)
    {
        var player = Player();
        // On the way out, a monster whose blows reach past the keep is not escaped by a walk: it only adds time under them
        // before the portal or the way out. (Diablo at 11 off: "walked clear" under their red lightning, life 82 % to 33 % in
        // 2 s, the portal then too late and the game left, their life at 32 %; run3778 12:22:42-12:22:43, 21 December 2026.)
        // (With a hop to make, one at arm's length is escaped however far it shoots: its blows are what a hop ends. Six of the High Council, whose hydras reach far, counted as
        // none to get clear of, and the portal was cast among them: 71 % of their life in 0.7 s and dead; run4229 07:06:50, 27 December 2026.)
        var blinks = _movement.Can(MobilityKind.Blink, new MoveContext(player, Fleeing: true));
        var hops = leaving && blinks;
        // (And from as many as would close the way back, however far they shoot: the portal opened among five of Baal's cold mages 9 to 15 off, half dead, could not be come back
        // through, and the walk back through the Worldstone Keep ended the game with two of their five waves beaten; run4297 02:17:04-02:17:36, 28 December 2026.)
        var closing = hops && WayBackClosedHere();
        bool Escaped(Monster m) => !leaving || closing || _roles.ReachOf(m) < _options.BossKeep || hops && m.Position.DistanceTo(player.Position) <= _options.PackRange;
        var bosses = _roles.Monsters.Enemies(player.Position, _options.BossRange).Where(m => (m.Type is MonsterType.Unique or MonsterType.SuperUnique || _options.AmbushBosses.Contains(m.Class)) && Escaped(m)).ToList();
        // (On the way out with a hop to make, all that a hop gets them clear of: it costs one cast, and the portal takes a second and more to open. Six of Pitspawn
        // Fouldog's guard throwing lightning from 6 to 18 off, one of them within the eight looked at: no hop clear, seven steps out of a bolt instead, and dead from
        // 46 % before the portal; run4227 06:17:25-06:17:27, 27 December 2026.)
        var pack = _roles.Monsters.Enemies(player.Position, closing ? ClearToOpen : hops ? Combat.OutOfThePack.Clear : _options.PackRange).Where(Escaped).ToList();
        // (A pack is what it can do to them while the character looks round, where that is known, not its number.)
        var beset = hops ? pack.Count > 0 ? Math.Max(pack.Count, _options.PackSize) : 0
            : _roles.Threats is { } assess
            ? pack.Count > 0 && assess.Assess(player, player.Position, pack, ThreatStay.Working).IsDanger ? Math.Max(pack.Count, _options.PackSize) : 0
            : pack.Count;
        if (!_options.NeedsClearing(bosses.Count, beset))
            return false;
        // On foot nobody gets out of a ring: held where they stand, and the portal opened there, up and gone through within the stun's two seconds.
        // (Nine Flayers round Kessra in their dungeon: four of them thrown back one by one, each replaced at once, the character on the same spot for 4 s, 80 % to 49 % with
        // three rejuvenations drunk, and the game left; run4447 17:57:31-17:57:36, 29 December 2026.)
        if (leaving && !hops && _roles.StunCrowd is { } stun && await stun(cancellationToken).ConfigureAwait(false))
        {
            Log(_logger, $"{said}, hemmed in by {pack.Count} monsters: stunned, and the portal opened among them.");
            return true;
        }

        // Back beside the boss alone, a character who fights at arm's length strikes at once. (Aldren walked clear of Duriel, opened the
        // way out and walked back up to them: 2 s of a visit of 3.5, stunned meanwhile, home at 57, 64 and 43 % life with no blow struck in
        // three visits of four, run3954 21:27:32-21:28:11, 23 December 2026.)
        if (!leaving && pack.All(bosses.Contains) && _roles.FightsBesideBosses())
            return false;
        // The boss given something else to strike before anything: the walk clear, the portal and its clicks all go under its blows otherwise.
        // (Osmund came out beside Duriel, walked clear, opened the way out and was struck and stunned from 100 % to 35 % of their life
        // in 3 s, the portal 3 away never reached; the golem came only then, and the game was left with Duriel at 50 %, run3909
        // 10:47:24-10:47:32, 23 December 2026.)
        // (On the way out of a pack, one of whom is its leader, it holds one of many: the cast is time under the others.)
        if (_roles.HoldBoss is { } hold && !(leaving && pack.Count(m => !bosses.Contains(m)) >= APack) && bosses.MinBy(b => player.Position.DistanceTo(b.Position)) is { } nearest)
        {
            await hold(player, nearest, cancellationToken).ConfigureAwait(false);
            player = Player();
        }

        // (As far as the spot may lie and a monster's keep beyond it: the fallback's spot is up to MaxPath off, and one 40 off checked
        // only against those within 30 of them may stand among others; Kite landed so among Doom Knights, run3588 22:46:42.)
        var threats = _roles.Monsters.Enemies(player.Position, Math.Max(_options.ThreatRange, _options.MaxPath + Math.Max(_options.BossKeep, _options.MonsterKeep))).ToList();
        var grid = _roles.Grid.GridHere();
        var fire = _roles.Hazards.GroundFire();
        // (Only a boss's distance is the keep: without one, every monster is kept MonsterKeep away.)
        var keep = bosses.Count > 0 ? _options.BossKeep : 12;
        bool Safe(Point p) => threats.All(m => p.DistanceTo(m.Position) >= (bosses.Any(b => b.Id == m.Id) ? keep : _options.MonsterKeep)) && !HazardService.InFire(p, fire);
        // (On the way out with a hop to make: the farthest landing from where each of them will be by then, as the fight's hop out picks it, not the
        // nearest spot far enough from where they stand. Six steps off among Zealots, "teleported clear", and dead from 56 % before the portal
        // stood; run4215 03:46:38, 27 December 2026.)
        // (So too on coming out among a pack, not beside a boss alone, who is to stay in a shot's line: the nearest spot 12 clear of a unique Blood Lord's extra fast pack, and they
        // were round the character within the second the new portal took, 100 % to 46 % and to 50 % in 2 s; run4293 01:29:40 and 01:30:01, 28 December 2026.)
        var hop = hops || blinks && threats.Count(m => m.Position.DistanceTo(player.Position) <= PackAbout && !_options.AmbushBosses.Contains(m.Class)) >= 2
            ? Combat.OutOfThePack.LandingAhead(grid, player, threats, _roles.Monsters, p => _roles.Reaches(player.Position, p) && !HazardService.InFire(p, fire)) : null;
        var to = hop is { } landing ? [player.Position, landing]
                 : grid.FindPathTo(player.Position, p => Safe(p) && p.DistanceTo(player.Position) <= _options.MaxHop
                     && grid.IsLineClear(p, (bosses.FirstOrDefault() ?? pack[0]).Position, RangedPositioning.MissileHalfWidth), maxLength: _options.MaxPath)
                 ?? grid.FindPathTo(player.Position, Safe, maxLength: _options.MaxPath);
        if (to is not { Count: > 1 })
        {
            Log(_logger, $"{said} beside {(bosses.Count > 0 ? bosses[0].Class.ToString() : $"{pack.Count} monsters")}: no safe spot found.");
            return false;
        }

        await Steps.MarkAsync(doing, cancellationToken).ConfigureAwait(false);
        // (Stage 29 of the architecture's migration: IMovement.Move, a quick teleport to the far spot (not fleeing), else a straight
        // run some steps along the way; was CanCast(Teleport) && TeleportTo(quick), else MoveTo.)
        var teleported = await _movement.MoveAsync(new MoveRequest(to[Math.Min(to.Count - 1, _options.WalkSteps)])
            { CastTo = to[^1], Quick = true, Straight = true }, cancellationToken: cancellationToken).ConfigureAwait(false) == MobilityKind.Blink;
        if (teleported)
            _roles.LandedClear?.Invoke();
        Log(_logger, $"{said} beside {(bosses.Count > 0 ? $"{bosses[0].Class} ({player.Position.DistanceTo(bosses[0].Position):0.#} away)" : $"{pack.Count} monsters")}: {(teleported ? "teleported" : "walked")} clear to {to[^1]}.");
        _roles.Proof.Proof(doing);
        return false;
    }

    // The Tome of Town Portal cast from its skill key (bound in the skill selection like the attack skills), with no
    // inventory to open and close. Spammed: the key again while the right skill is not the tome, a right click every
    // 40 ms (a click during a cast or a stun is ignored, so none is wasted) until the tome loses a charge, then only
    // the wait for the portal. (One key press, a wait for the switch and one click lost the click to a stun, and the
    // portal came seconds later.) True once the portal stands by them; false when the tome has no key or none opened.
    // How long after its charge a portal is there to see, at most: of 3,452 opened in Hell, 99 % stood within a second of the first key, the cast's own half second in it.
    // (A cap: the game says nothing of a cast struck short.)
    private static readonly TimeSpan OpensWithin = TimeSpan.FromMilliseconds(500);

    private async Task<bool> CastTownPortalAsync(Item book, CancellationToken cancellationToken = default)
    {
        if (book.Class != ItemId.TomeOfTownPortal || _caster.KeyFor(SkillId.TomeOfTownPortal) is not { } key)
            return false;
        _roles.Panels.ClosePanels();
        int Charges() => ChargesOf(book);
        var before = Charges();
        var cast = false;
        // Where the character stood as the charge went: the portal opens there, and a step out of fire meanwhile takes them away from it.
        // (Travincal, 17 December 2026: cast at 19:10:14, four hydra step-outs of 10 to 20, and 4 s of waiting by them for a
        // portal standing where the character had been.)
        Point? castAt = null;
        var castSeen = DateTime.MaxValue;
        var started = Now();
        Last = new PortalTimes { Cast = started };
        var deadline = started.AddSeconds(4);
        // (Only a new one: the old one 3 off beyond the bars of a Bone Prison was taken for it, "open after 2 ms", with no cast made;
        // run3879 22:24:10, 22 December 2026.)
        var standingBefore = _reader.ReadObjects().Where(o => o.Class == ObjectId.TownPortal).Select(o => o.Id).ToHashSet();
        while (Now() < deadline)
        {
            var me = Player();
            if (_reader.ReadObjects().Any(o => o.Class == ObjectId.TownPortal && !standingBefore.Contains(o.Id)
                    && (me.Position.DistanceTo(o.Position) < 8 || castAt is { } at && at.DistanceTo(o.Position) < 8)))
            {
                Log(_logger, $"Town portal open {(Now() - started).TotalMilliseconds:F0} ms after the first key.");
                return true;
            }

            await _roles.Upkeep.Value.DrinkIfNeededAsync(me, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!cast && Charges() < before)
                (cast, castAt, castSeen) = (true, me.Position, Now());
            // Struck out of the cast after the charge went: none comes of it, so cast again at once, with the charges left.
            // (3 s waited for it among five Scarabs, 40 % to 6 % of Kessra's life; run4423 11:52:53-11:52:57, 29 December 2026.)
            if (cast && me.Mode != Combat.CastSign.Casting && Now() - castSeen >= OpensWithin && Charges() is > 0 and var left)
            {
                Log(_logger, $"No town portal of the cast {(Now() - castSeen).TotalMilliseconds:F0} ms after its charge went (mode {me.Mode}): cast again.");
                (cast, before) = (false, left);
            }

            if (cast)
            {
                await _clock.DelayAsync(TimeSpan.FromMilliseconds(15), "CastTownPortal", cancellationToken: cancellationToken).ConfigureAwait(false);
                continue;
            }

            // (Stage 20 of the architecture's migration: the key, or the aim at them and the click, is the library's SkillCaster.)
            await _caster.PressOrCastAsync(me, SkillId.TomeOfTownPortal, key, () => _roles.Aim.Aim(me.Position, me.Position, aimHeight: 0), "CastTownPortal", cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        Log(_logger, $"Town portal: none opened from the skill key in 4 s (cast {cast}).");
        return false;
    }

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    // Their read afresh at a safe point (was the seam's Player, the bot's Player()).
    private MainPlayer Player() => _roles.Player.Player();

    // The town of the act the character is in: the act's first town level (was the seam's Town, the bot's Traveler.Town).
    private AreaId Town => _roles.Act.Act.Levels.First(l => l.Id.IsTown()).Id;

    // How many levels the act's map takes from one to the other, or null without a way (was the seam's RouteLength:
    // the bot's ActMapCache.RouteLength).
    // The levels from town, a waypoint counted as one; int.MaxValue: no way.
    private int FromTown(AreaId to)
    {
        var onFoot = RouteLength(Town, to) ?? int.MaxValue;
        return _roles.LeftByWaypoint?.Invoke(to) is { } left && left < onFoot ? left + 1 : onFoot;
    }

    private int? RouteLength(AreaId from, AreaId to) => _roles.Act.Act.FindRoute(from, to)?.Count;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}

/// <summary>Home by a town portal: into their own standing near, or one opened and gone through; gives whether the character is in town.</summary>
/// <param name="Why">Why the character goes, in a player's words: the panel's task while it runs.</param>
public sealed record TakePortalHome(string Why) : ITellsPanel, ITimed
{
    /// <inheritdoc/>
    public string Doing => Why;

    /// <summary>Whether the character goes for an errand, driven off by nothing: the portal is taken back however soon they left.</summary>
    public bool Errand { get; init; }

    /// <inheritdoc/>
    // (A cast, the portal's opening and the loading screen: some 3 s; a teleport to a standing one first, 4.)
    public TimeSpan Budget => TimeSpan.FromSeconds(6);
}

/// <summary>Back through the town portal the character came home by, when it is on the way to <see cref="Destination"/>; gives whether the character went.</summary>
/// <param name="Destination">Where the character is bound.</param>
public sealed record TakePortalBack(AreaId Destination) : ITellsPanel, ITimed
{
    /// <inheritdoc/>
    public string Doing => "back through their town portal";

    /// <summary>True after an errand the character went to town for unhurt (a sale, the mercenary): back also to an area avoided since two retreats from it.</summary>
    // (To town with a Set Cuirass from the River of Flame, on their way to the Hellforge, and not back: "it is avoided for now", all the way
    // walked again; run4100 16:13:22-16:13:54, 25 December 2026.)
    public bool Errand { get; init; }

    /// <inheritdoc/>
    // (A walk to the portal across a town, the click and the loading screen.)
    public TimeSpan Budget => TimeSpan.FromSeconds(8);
}

/// <summary>Runs <see cref="TakePortalHome"/> and <see cref="TakePortalBack"/>.</summary>
public static class TownPortalTripHandler
{
    /// <summary>Takes them home.</summary>
    /// <param name="command">The command.</param>
    /// <param name="portals">The town portals.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(TakePortalHome command, TownPortalService portals, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(portals);
        return portals.HomeWorkAsync(command.Errand, cancellationToken);
    }

    /// <summary>Takes them back.</summary>
    /// <param name="command">The command.</param>
    /// <param name="portals">The town portals.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(TakePortalBack command, TownPortalService portals, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(portals);
        return portals.BackWorkAsync(command.Destination, command.Errand, cancellationToken);
    }
}
