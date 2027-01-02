using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Items;

// Stage 39 of the architecture's migration: the SampleBot's Runewords.MakeAll and Make, moved verbatim with their comments. The
// runes come out of the stash through the Town's StashService (StashPanel.Take forwarded there since stage 38), the clicks
// go through the inventory panel and the bot's own GameUi (was bot.Ui), the waits are the game's clock with their old names;
// a base the rune did not go into is the planner's (Refuse). The panels' close, the cursor, Failure and Proof were
// the bot's (ILegacyTownServices), the TownServiceRoles' since stage 69 (step 14). The log lines go through [LoggerMessage] in the same words.

/// <summary>In town: the runewords their runes make in the bases the character has, carried or stashed, made (the runes put in, in order).</summary>
public sealed partial class RunewordCrafter
{
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly RunewordPlanner _planner;
    private readonly Wolverine.IMessageBus _bus;
    private readonly InventoryPanel _inventory;
    private readonly GameUi _ui;
    private readonly TownServiceRoles _roles;
    private readonly ILogger _logger;

    /// <summary>The cube, for the sockets of a plain base; null: only bases with their sockets are used.</summary>
    public ITransmuter? Cube { get; init; }

    /// <summary>The crafter over the planner's plans.</summary>
    /// <param name="reader">The inventory.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="planner">The runewords worth making, and the bases refused.</param>
    /// <param name="bus">The commands' bus: the runes taken from the stash.</param>
    /// <param name="inventory">The inventory panel.</param>
    /// <param name="ui">The panels' clicks (the bot's own).</param>
    /// <param name="roles">The roles that were the SampleBot's (them, the town, what the character carries, the cursor, the panels, the clicks, the pictures).</param>
    /// <param name="logger">The log lines.</param>
    public RunewordCrafter(GameReader reader, IGameClock clock, RunewordPlanner planner, Wolverine.IMessageBus bus, InventoryPanel inventory, GameUi ui,
        TownServiceRoles roles, ILogger<RunewordCrafter>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(planner);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(roles);
        (_reader, _clock, _planner, _bus, _inventory, _ui, _roles) = (reader, clock, planner, bus, inventory, ui, roles);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>
    /// In town: every base of theirs, carried or on any page of the stash, whose best runeword is worth making gets it: the runes taken from the stash, put in
    /// in order (a rune picked up and put on the base), then worn by the usual upgrade checks. True when one was made.
    /// </summary>
    internal async Task<bool> MakeAllAsync(CancellationToken cancellationToken = default)
    {
        _parked = false;
        var made = await MakeRoundsAsync(cancellationToken).ConfigureAwait(false);
        if (_parked)
            await _bus.InvokeAsync(new ReturnParked(), cancellationToken).ConfigureAwait(false);
        return made;
    }

    private async Task<bool> MakeRoundsAsync(CancellationToken cancellationToken)
    {
        var made = false;
        for (var round = 0; round < 4; round++)
        {
            // (Those in the stash too, on any of its pages: a base waits there for its runes.)
            var carried = _reader.ReadInventory().Items.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Stash or ItemLocation.SharedStash).ToList();
            // (A plain one for Larzuk's reward waits for them.)
            var plan = _planner.BestFor(carried.Where(RunewordPlanner.IsPlain))
                .Where(p => p.Route == SocketRoute.Socketed || (p.Route == SocketRoute.Cube && Cube is not null && !carried.Exists(i => i.Location == ItemLocation.Inventory && i.Class == p.Base.Class && i.Id != p.Base.Id)))
                .Where(p => !WaitsForBetterBase(p))
                .MaxBy(p => p.Gain * p.Chance);
            if (plan is null)
                return made;
            // Room in the bag for the base and every rune from the stash at once, before any is taken: else the base went out of
            // the stash and back in at every visit, the runes finding no room after it. (Run3817, 20:40:42, 20:41:41 and
            // 20:45:52, 21 December 2026: a Large Shield for Ancients' Pledge taken and stashed again three times, "No room to
            // take the Normal RalRune", their bag at 6 cells free: Khalim's Will and the spares.)
            // (What else is carried parked in the stash for it where that does it, as for a craft: a Chain Mail's sockets for Stealth wanted two
            // runes and a gem beside it, two cells were free, and both stayed in the stash; run3991 10:37:41, 24 December 2026.)
            var incoming = Incoming(plan, _reader.ReadInventory().Items);
            if (!InventoryRoom.FitsLaidOut(Bag(), incoming))
            {
                _parked = true;
                // (With sockets already the runes go in one after another, each out of the stash as its turn comes: room for one is enough. The Voulge for
                // Insight had its four sockets and lay in a full bag, a Grand Charm parked made three cells, and it waited; run4213 03:18:55,
                // 27 December 2026.)
                if (plan.Route == SocketRoute.Socketed)
                    incoming = OneRuneAtATime(incoming, plan.Base.Id);
                if (!InventoryRoom.FitsLaidOut(Bag(), incoming) && !await _bus.InvokeAsync<bool>(new ParkInStash(incoming, Bag().Where(i => i.Id == plan.Base.Id || Needs(plan).Contains(i.Class)).Select(i => i.Id).ToHashSet()), cancellationToken).ConfigureAwait(false))
                {
                    if (_noRoomSaid.Add(plan.Runeword.Name))
                        _roles.Proof.Failure($"Runeword: no room in their bag for the {WantedGuard.NameOf(plan.Base)} and the runes of {plan.Runeword.Name} at once ({InventoryRoom.FreeCellsOf(carried.Where(i => i.Location == ItemLocation.Inventory).ToList())} cells free): it waits.");
                    return made;
                }
            }

            if (plan.Base.Location != ItemLocation.Inventory)
            {
                if (!await _bus.InvokeAsync<bool>(new TakeFromStash([plan.Base], $"for {plan.Runeword.Name}"), cancellationToken).ConfigureAwait(false))
                {
                    _roles.Proof.Failure($"Runeword: no room in their bag for the {WantedGuard.NameOf(plan.Base)} out of the stash: {plan.Runeword.Name} waits.");
                    return made;
                }

                plan = plan with { Base = _reader.ReadInventory().Items.FirstOrDefault(i => i.Id == plan.Base.Id) ?? plan.Base };
            }

            if (plan.Route == SocketRoute.Cube)
            {
                if (!await SocketInCubeAsync(plan, cancellationToken).ConfigureAwait(false))
                    return made;
                continue;
            }

            Log(_logger, $"Runeword: making {plan}.");
            if (!await MakeAsync(plan, cancellationToken: cancellationToken).ConfigureAwait(false))
                return made;
            made = true;
        }

        return made;
    }

    // Said once a runeword and game run: no room for it.
    private readonly HashSet<string> _noRoomSaid = [];

    // Whether something was parked in the stash for this visit's runewords.
    private bool _parked;

    private List<Item> Bag() => [.. _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory)];

    // What goes into the base next: the cube's runes and gem for its sockets, or the runeword's own runes.
    private IReadOnlyList<ItemId> Needs(RunewordPlan plan) =>
        plan.Route == SocketRoute.Cube && plan.Base.Info is { } kind && _planner.RecipeFor(kind) is { } recipe ? recipe.Inputs : plan.Runeword.Runes;

    // What comes into the bag for it: the base (from the stash) and what of its needs is not carried.
    private List<Item> Incoming(RunewordPlan plan, IReadOnlyList<Item> items)
    {
        var bag = items.Where(i => i.Location == ItemLocation.Inventory).ToList();
        var taken = new List<Item>();
        if (plan.Base.Location != ItemLocation.Inventory)
            taken.Add(plan.Base);
        foreach (var group in Needs(plan).GroupBy(r => r))
        {
            var missing = group.Count() - bag.Count(i => i.Class == group.Key);
            taken.AddRange(items.Where(i => i.Location is ItemLocation.Stash or ItemLocation.SharedStash or ItemLocation.StackedStash && i.Class == group.Key)
                .Take(Math.Max(0, missing)));
        }

        return taken;
    }

    // Of what comes into the bag for a runeword, the base and one rune.
    internal static List<Item> OneRuneAtATime(IReadOnlyList<Item> incoming, UnitId @base) =>
        [.. incoming.Where(i => i.Id == @base), .. incoming.Where(i => i.Id != @base).Take(1)];

    // A runeword their runes make once is not put in a poor base when a shop here sells a far better one (see
    // RunewordPlanner.BetterBaseToWaitFor): the runes cannot be had back. Said once a runeword and base.
    private bool WaitsForBetterBase(RunewordPlan plan)
    {
        if (_planner.BetterBaseToWaitFor(plan) is not { } better)
            return false;
        if (_toldWaiting.Add($"{plan.Runeword.Name}|{plan.Base.Class}"))
            Log(_logger, $"Runeword: {plan.Runeword.Name} waits for a better base: a {WantedGuard.NameOf(better.Base)} would add {better.Gain:0}, "
                         + $"the {WantedGuard.NameOf(plan.Base)} the character has {plan.Gain:0}, and their runes make it only once.");
        return true;
    }

    private readonly HashSet<string> _toldWaiting = new(StringComparer.Ordinal);

    /// <summary>
    /// In town: <paramref name="plan"/>'s plain base through the Horadric Cube with its recipe's two runes and perfect gem, for
    /// sockets. True when it came back with some, the wanted count or not: what it is good for then is planned anew (another
    /// runeword, or sold). Once only: the recipe takes no base with sockets.
    /// </summary>
    internal async Task<bool> SocketInCubeAsync(RunewordPlan plan, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (Cube is null || plan.Base.Info is not { } kind || _planner.RecipeFor(kind) is not { } recipe)
            return false;
        Log(_logger, $"Runeword: {plan}: the {kind.Name} into the cube with {string.Join(", ", recipe.Inputs)}.");
        if (_planner.StepsFor(recipe) is not { } steps)
        {
            _roles.Proof.Failure($"No sockets for the {kind.Name} from the cube: the character has no {recipe.First} and {recipe.Second} for it, nor what makes them.");
            return false;
        }

        if (steps.Count > 0 && !await _bus.InvokeAsync<bool>(new Town.MakeRunesInCube(steps), cancellationToken).ConfigureAwait(false))
            return false;
        if (!await TakeAsync(recipe.Inputs, "for sockets in the cube", cancellationToken).ConfigureAwait(false))
            return false;
        try
        {
            await Cube.TransmuteAsync([kind.Id, .. recipe.Inputs], kind.Id, makeRoom: false, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (NavigationStuckException stuck)
        {
            _roles.Proof.Failure($"Sockets for the {kind.Name} from the cube failed: {stuck.Message}");
            _planner.Refuse(plan.Base.Id);
            return false;
        }

        var back = _reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Inventory && i.Class == kind.Id);
        if (back is not { IsSocketed: true })
        {
            _roles.Proof.Failure($"The {kind.Name} came out of the cube without sockets: it is left alone from now on.");
            _planner.Refuse(back?.Id ?? plan.Base.Id);
            return false;
        }

        _planner.RememberSockets(back);
        Log(_logger, $"Runeword: the cube gave the {kind.Name} {_planner.Sockets(back)} sockets ({plan.Runeword.Runes.Count} wanted for {plan.Runeword.Name}, a chance of {plan.Chance:P0}).");
        _roles.Proof.Proof($"sockets from the cube: {kind.Name}");
        return true;
    }

    // The items into the inventory: those carried first, the rest from the stash.
    private async Task<bool> TakeAsync(IEnumerable<ItemId> wanted, string why, CancellationToken cancellationToken)
    {
        var items = _reader.ReadInventory().Items;
        var fromStash = new List<Item>();
        foreach (var group in wanted.GroupBy(r => r))
        {
            var missing = group.Count() - items.Count(i => i.Location == ItemLocation.Inventory && i.Class == group.Key);
            fromStash.AddRange(items.Where(i => i.Location is ItemLocation.Stash or ItemLocation.StackedStash && i.Class == group.Key).Take(Math.Max(0, missing)));
        }

        // (Room for them all first. A Studded Leather bought in Normal for the cube's sockets, no cell left for two runes and a gem in a bag of potions and charms, and both trips between
        // the difficulties for nothing; run4712 20:01:00, 2 January 2027.)
        if (fromStash.Count > 0 && !InventoryRoom.FitsLaidOut(Bag(), fromStash))
            await _bus.InvokeAsync<bool>(new ParkInStash(fromStash, Bag().Where(i => i.IsSocketed || RunewordPlanner.IsPlain(i) || wanted.Contains(i.Class)).Select(i => i.Id).ToHashSet()), cancellationToken).ConfigureAwait(false);
        if (fromStash.Count == 0 || await _bus.InvokeAsync<bool>(new TakeFromStash(fromStash, why), cancellationToken).ConfigureAwait(false))
            return true;
        _roles.Proof.Failure($"Runeword: could not take the {string.Join(", ", fromStash.Select(i => i.Class))} {why} from the stash.");
        return false;
    }

    /// <summary>
    /// In town: <paramref name="plan"/>'s runeword made in its carried base: the runes taken from the stash, put in in order.
    /// True when the base is the runeword after them. (Public from stage 59, for the GameAgent's runeword asked by name.)
    /// </summary>
    internal async Task<bool> MakeAsync(RunewordPlan plan, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var atOnce = InventoryRoom.FitsLaidOut(Bag(), Incoming(plan, _reader.ReadInventory().Items));
        if (atOnce && !await TakeAsync(plan.Runeword.Runes, $"for {plan.Runeword.Name}", cancellationToken).ConfigureAwait(false))
            return false;

        foreach (var rune in plan.Runeword.Runes)
        {
            if (!atOnce && !await TakeAsync([rune], $"for {plan.Runeword.Name}", cancellationToken).ConfigureAwait(false))
                return false;
            var inventory = _reader.ReadInventory().Items;
            if (inventory.FirstOrDefault(i => i.Location == ItemLocation.Inventory && i.Class == rune) is not { } stone
                || inventory.FirstOrDefault(i => i.Id == plan.Base.Id && i.Location == ItemLocation.Inventory) is not { } @base)
            {
                _roles.Proof.Failure($"Runeword: no {rune} or base to socket for {plan.Runeword.Name}.");
                return false;
            }

            _roles.Panels.ClosePanels();
            await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            // (Until the rune is on the cursor, then until it left it for the socket; 400 and 600 ms, the fixed waits they
            // were, cap a click the game did not take.)
            _ui.ClickRightPanel(_inventory.CentreOf(stone));
            await _clock.UntilAsync(() => CursorItem.Held(_reader) == stone.Id, TimeSpan.FromMilliseconds(400), "Runewords.Make", cancellationToken).ConfigureAwait(false);
            _ui.ClickRightPanel(_inventory.CentreOf(@base));
            await _clock.UntilAsync(() => CursorItem.Held(_reader) != stone.Id, TimeSpan.FromMilliseconds(600), "Runewords.Make", cancellationToken).ConfigureAwait(false);
            await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            if (_reader.ReadInventory().Items.Any(i => i.Id == stone.Id && i.Location == ItemLocation.Socket))
                Log(_logger, $"Runeword: {rune} is in the {@base.Class}.");
            else
            {
                _roles.Proof.Failure($"Runeword: {rune} did not go into the {@base.Class}: that base is left alone from now on.");
                _planner.Refuse(plan.Base.Id);
                _roles.Panels.ClosePanels();
                return false;
            }
        }

        _roles.Panels.ClosePanels();
        var done = _reader.ReadInventory().Items.Any(i => i.Id == plan.Base.Id && i.IsRuneword);
        if (done)
            Log(_logger, $"Runeword: {plan.Runeword.Name} is made.");
        else
            _roles.Proof.Failure($"Runeword: the {plan.Base.Class} is no runeword after the runes of {plan.Runeword.Name}.");
        _roles.Proof.Proof(done ? $"{plan.Runeword.Name} made" : $"{plan.Runeword.Name} not made");
        return done;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
