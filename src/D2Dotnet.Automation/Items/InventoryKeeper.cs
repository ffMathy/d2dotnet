using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Items;

// Moved verbatim at stage 69 (step 4) of the architecture's migration from the SampleBot's Bot.Loot (ClearCursorAsync, SwapPlace,
// MakeRoomForAsync with its cost table, LowestDurability and HasItem) and Bot.Portals (KeysCarried, TownPortals). What
// they asked of the bot is given to it: the reader, the clock, the inventory panel and the panels' clicks, them
// (the bot's Player, which beats the heartbeat), the guard of what is wanted (the drop at their feet), the pick-up (to leave a dropped item lying) and the
// sell policy (what may be dropped). The bot's log lines go through ILogger in the same words; the deadline reads the
// clock's time (the system's in the bot, as DateTime.UtcNow was). The bot kept forwarders while the seams called them.

/// <summary>
/// What the character carries and the room for more: an item held on the cursor put back (or swapped in, or dropped), room made
/// for an item by dropping what costs least to give up, and the counts and checks over their inventory.
/// </summary>
public sealed partial class InventoryKeeper : ICursorClearer, ICarriedItems
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(Reporter); init => _steps = value; }

    private readonly GameReader _reader;
    private readonly GameDatabase _data;
    private readonly IGameClock _clock;
    private readonly InventoryPanel _panel;
    private readonly GameUi _ui;
    private readonly Func<MainPlayer> _player;
    private readonly Lazy<LootCollector> _loot;
    private readonly SellPolicy _selling;
    private readonly WantedGuard _guard;
    private readonly ILogger _logger;

    /// <summary>An inventory keeper clicking through <paramref name="ui"/> in <paramref name="panel"/>.</summary>
    /// <param name="reader">Reads the inventory.</param>
    /// <param name="data">The game's tables (the throws left in their javelins).</param>
    /// <param name="clock">The waits.</param>
    /// <param name="panel">The inventory panel, opened and closed, and where its cells are.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="player">Them, read anew (where an item is dropped, whose charms are good).</param>
    /// <param name="loot">The pick-up: an item dropped is left lying (made late: the pick-up makes room through this keeper).</param>
    /// <param name="selling">What is sold, and what a good charm is (what may be dropped first, or never).</param>
    /// <param name="guard">What the character wants now (never given up for room), and the drop of what is not wanted.</param>
    /// <param name="logger">Where its lines go.</param>
    public InventoryKeeper(GameReader reader, GameDatabase data, IGameClock clock, InventoryPanel panel, GameUi ui,
        Func<MainPlayer> player, Lazy<LootCollector> loot, SellPolicy selling, WantedGuard guard, ILogger<InventoryKeeper>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(panel);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(loot);
        ArgumentNullException.ThrowIfNull(selling);
        ArgumentNullException.ThrowIfNull(guard);
        (_reader, _data, _clock, _panel, _ui, _player, _loot, _selling, _guard) = (reader, data, clock, panel, ui, player, loot, selling, guard);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>
    /// Puts an item held on the cursor back in the inventory (the first free place it fits), or drops it when none:
    /// with an item held, every click to walk tries to put it down instead.
    /// </summary>
    /// <param name="cancellationToken">Stops the waits.</param>
    public async Task ClearCursorAsync(CancellationToken cancellationToken = default)
    {
        if (_reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is not { } held)
            return;
        Log(_logger, $"Holding {held.Class}: putting it back.");
        // (Closed again only if it was closed: with the bag the stash goes too. A diamond the full stack refused, put back in the middle of storing, and the ruby after it was
        // clicked for in a closed bag, 2 s at each of nine visits; run4395 01:31:51-01:37:15, 29 December 2026.)
        var wasOpen = _reader.ReadMenus().Inventory;
        await _panel.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        await PutAwayAsync(held, cancellationToken).ConfigureAwait(false);

        // No room in the bag, and its place on the character is empty: worn again. (Tal Rasha's belt, taken off for Anya: its potions filled the
        // bag, and it was put down in Harrogath; run4118 22:43:50, 25 December 2026.)
        if (CursorItem.Held(_reader) is not null && EmptyPlaceOf(held, _player(), _reader.ReadInventory().Items, _selling.Gear) is { } own)
        {
            var rect = QuestWeapons.SlotRects[own];
            _ui.ClickRightPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
            await CursorItem.ChangedAsync(_clock, _reader, held.Id, TimeSpan.FromMilliseconds(400), "ClearCursor", cancellationToken).ConfigureAwait(false);
            if (CursorItem.Held(_reader) is null)
                Log(_logger, $"No room for {held.Class}: worn, its place was empty.");
        }

        // No room for a quest item: swapped in for one droppable item (a place it covers that only item), which then
        // goes to the ground in its stead (a transmuted Horadric Staff was dropped in town). (Any wanted item likewise.)
        if (_reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Cursor) && (held.IsQuestItem || KeepPolicy.IsTreasure(held) || _guard.Wishes.For(held) is not null)
            && SwapPlace(held) is { } swap)
        {
            var holding = CursorItem.Held(_reader);
            _ui.ClickRightPanel(_panel.CentreOfCells(swap.Cell, held.Info?.InventoryWidth ?? 1, held.Info?.InventoryHeight ?? 1));
            // (Until the cursor holds the item swapped out; 400 ms caps a click the game did not take.)
            await CursorItem.ChangedAsync(_clock, _reader, holding, TimeSpan.FromMilliseconds(400), "ClearCursor", cancellationToken).ConfigureAwait(false);
            Log(_logger, $"No room for {held.Class}: swapped it in for {swap.Out.Class}.");
            if (_reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is { } now)
            {
                held = now;
                // (A small one swapped out for a long one goes in elsewhere: a rejuvenation potion was dropped for the Horadric Staff with
                // five cells free; run4019 19:23:10, 24 December 2026.)
                await PutAwayAsync(held, cancellationToken).ConfigureAwait(false);
                if (CursorItem.Held(_reader) is not null)
                    _loot.Value.Ignore(held.Id);
            }
        }

        if (!wasOpen || CursorItem.Held(_reader) is not null)
            await _panel.CloseAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (_reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Cursor))
        {
            // No room: drop it at the player's feet.
            _guard.DropHeld(held, _player().Position);
            // (Until the cursor is empty; 300 ms caps a drop the game did not take.)
            await _clock.UntilAsync(() => CursorItem.Held(_reader) is null, TimeSpan.FromMilliseconds(300), "ClearCursor", cancellationToken).ConfigureAwait(false);
            Log(_logger, $"No room for {held.Class}: dropped it.");
        }
    }

    /// <summary>The place on the character that is empty and takes the held item; null when it is taken, or the character cannot wear it.</summary>
    /// <param name="held">The item held on the cursor.</param>
    /// <param name="player">Them.</param>
    /// <param name="items">Their items.</param>
    /// <param name="gear">The gear rules.</param>
    // (A weapon only into two empty hands, a shield not at all: what the other hand holds may not go with it. A ring always finds a cell.)
    internal static GearSlot? EmptyPlaceOf(Item held, MainPlayer player, IReadOnlyList<Item> items, IItemEvaluator gear)
    {
        var slot = gear.SlotOf(held);
        if (held.IsQuestItem || !held.IsIdentified || slot is GearSlot.Shield || !QuestWeapons.SlotRects.ContainsKey(slot) || !gear.CanWear(player, held))
            return null;
        return items.Any(i => i.Location == ItemLocation.Equipped && !WeaponSkills.IsOnSwap(i)
            && (gear.SlotOf(i) == slot || slot == GearSlot.Weapon && gear.SlotOf(i) == GearSlot.Shield)) ? null : slot;
    }

    // The held item put in the first free place it fits; left on the cursor when there is none.
    private async Task PutAwayAsync(Item held, CancellationToken cancellationToken)
    {
        int width = held.Info?.InventoryWidth ?? 1, height = held.Info?.InventoryHeight ?? 1;
        if (InventoryPanel.FreePlace(_reader.ReadInventory().Items, width, height) is not { } place)
            return;
        _ui.ClickRightPanel(_panel.CentreOfCells(place, width, height));
        // (Until it left the cursor; 300 ms caps a click the game did not take.)
        await CursorItem.ChangedAsync(_clock, _reader, held.Id, TimeSpan.FromMilliseconds(300), "ClearCursor", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Where the held item can go in for exactly one droppable item (the game swaps them): the cell, and that item.</summary>
    /// <param name="held">The item held on the cursor.</param>
    /// <returns>The top-left cell and the item it goes in for; null when no place covers exactly one droppable item.</returns>
    public ((int X, int Y) Cell, Item Out)? SwapPlace(Item held)
    {
        ArgumentNullException.ThrowIfNull(held);
        int width = held.Info?.InventoryWidth ?? 1, height = held.Info?.InventoryHeight ?? 1;
        var inventory = _reader.ReadInventory();
        var player = _player();
        var equipped = inventory.Items.Where(i => i.Location == ItemLocation.Equipped).ToList();
        var grid = ItemGrid.Inventory(inventory.Items);
        // (A spare potion, wanted as it is, gives way to anything but another potion: a shop sells it again.)
        bool Droppable(Item i) => (_guard.Wishes.For(i) is null || (i.IsPotion && !held.IsPotion)) && !KeepPolicy.IsKept(i) && !(KeepPolicy.IsSupply(i) && !i.IsPotion) && !_selling.IsKeptCharm(i, player, inventory.Items);
        // (What is sold first, a rejuvenation potion last: no shop has one.)
        int Cost(Item i) => _selling.IsToSell(i, player, equipped) ? 0 : i.IsRejuvenationPotion ? 2 : 1;
        ((int X, int Y) Cell, Item Out)? best = null;
        foreach (var (x, y) in grid.Positions(width, height))
        {
            var under = grid.Covering(x, y, width, height);
            if (under is [var only] && Droppable(only)
                && (best is null || Cost(only) < Cost(best.Value.Out)))
                best = ((x, y), only);
        }

        return best;
    }

    /// <summary>
    /// Drops carried items at the player's feet until an item of <paramref name="width"/> by <paramref name="height"/>
    /// fits: those to sell first, then other unkept items, then spare potions (never tomes, scrolls, quest items or
    /// good charms). A quest item is never left lying for want of room (a full inventory left the Staff of Kings):
    /// with <paramref name="dropKept"/> kept items (runes, gems, keys) go too, dearly; without it (the free block kept
    /// for a big find) never (Tir, Ral, the Leaf staff itself and five Tal runes were dropped for that block).
    /// </summary>
    /// <param name="width">The item's width, in cells.</param>
    /// <param name="height">The item's height, in cells.</param>
    /// <param name="dropKept">Kept items may go too (for a quest item).</param>
    /// <param name="keepPotions">No potion goes.</param>
    /// <param name="sparePotionsOnly">Nothing goes but healing and mana potions.</param>
    /// <param name="cancellationToken">Stops the waits.</param>
    internal async Task MakeRoomForAsync(int width, int height, bool dropKept = false, bool keepPotions = false, bool sparePotionsOnly = false, CancellationToken cancellationToken = default)
    {
        if (InventoryRoom.Fits(_reader.ReadInventory().Items, width, height))
            return;
        using (Steps.Task($"making room for a {width}x{height} find"))
            await MakingRoom(width, height, dropKept, keepPotions, sparePotionsOnly, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Lays the bag out anew where that alone makes the room; null: room is made by giving things up only.</summary>
    public Lazy<ItemMover>? Mover { get; init; }

    // Whether moving what is carried makes the room, nothing given up. ("Still no free 2x4 block (only kept items left)" 99 times in the runs
    // of 21 to 24 December 2026, with up to 28 cells free: things were dropped and sold for a hole that lay there in pieces.)
    private bool LaidOutFits(IReadOnlyList<Item> carried, int width, int height) =>
        Mover is not null && Packing.ItemPacking.RoomInBag([.. carried.Where(i => i.Location == ItemLocation.Inventory)], width, height) is not null;

    /// <summary>What the panel says the character is doing (the tree's task "making room"); null, nothing is said.</summary>
    public IActivityReporter? Reporter { get; init; }

    // The task "making room for a find", a step for each item dropped.
    private async Task MakingRoom(int width, int height, bool dropKept, bool keepPotions, bool sparePotionsOnly,
        CancellationToken cancellationToken)
    {
        for (var dropped = 0; dropped <= 8; dropped++)
        {
            // (Looked at again after each drop: potions given up here and there leave a room in pieces.)
            if (LaidOutFits(_reader.ReadInventory().Items, width, height))
            {
                await Steps.MarkAsync("moving things together in the bag", cancellationToken).ConfigureAwait(false);
                await Mover!.Value.RoomInBagAsync(_ui, width, height, cancellationToken).ConfigureAwait(false);
                await _panel.CloseAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            var inventory = _reader.ReadInventory();
            if (InventoryRoom.Fits(inventory.Items, width, height))
                return;
            var drop = GivenUp(width, height, dropKept, keepPotions, sparePotionsOnly);
            if (dropped == 8 || drop is null || !_guard.MayDrop(drop, dropKept))
                return;
            await Steps.MarkAsync($"dropping the {WantedGuard.NameOf(drop)}", cancellationToken).ConfigureAwait(false);
            await _panel.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            _ui.ClickRightPanel(_panel.CentreOf(drop));
            // (Until it is on the cursor, 2 s capping a click the game did not take; then until it left it, 400 ms
            // capping a drop it did not take.)
            await _clock.UntilAsync(() => CursorItem.Held(_reader) == drop.Id, TimeSpan.FromSeconds(2), "MakeRoomFor", cancellationToken).ConfigureAwait(false);
            await _panel.CloseAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            _guard.DropHeld(drop, _player().Position);
            await _clock.UntilAsync(() => CursorItem.Held(_reader) != drop.Id, TimeSpan.FromMilliseconds(400), "MakeRoomFor", cancellationToken).ConfigureAwait(false);
            _loot.Value.Ignore(drop.Id);
            Log(_logger, $"Dropped {drop.Class} to make room for a {width}x{height} item.");
        }
    }

    /// <summary>
    /// The carried item given up next for an item of <paramref name="width"/> by <paramref name="height"/>: the cheapest
    /// one in the place whose items cost least (see <see cref="MakeRoom"/>, which drops it; in town it is sold).
    /// </summary>
    /// <param name="width">The item's width, in cells.</param>
    /// <param name="height">The item's height, in cells.</param>
    /// <param name="dropKept">Kept items may go too (for a quest item).</param>
    /// <param name="keepPotions">No potion goes.</param>
    /// <returns>The item, or null when it fits already, moving things makes the room, or no place is free of items that never go.</returns>
    public Item? GivenUpFor(int width, int height, bool dropKept = false, bool keepPotions = false) =>
        GivenUp(width, height, dropKept, keepPotions, sparePotionsOnly: false);

    internal Item? GivenUp(int width, int height, bool dropKept, bool keepPotions, bool sparePotionsOnly)
    {
        var inventory = _reader.ReadInventory();
        if (InventoryRoom.Fits(inventory.Items, width, height) || LaidOutFits(inventory.Items, width, height))
            return null;
        var player = _player();
        var equipped = inventory.Items.Where(i => i.Location == ItemLocation.Equipped).ToList();
        var carried = inventory.Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
        // What giving an item up costs: one to sell least, then other unkept items, then potions, a rejuvenation
        // (none is sold: made in the cube) most; tomes, scrolls, quest items and good charms never go.
        // (Gems, keys, loose scrolls and good charms too, dearly, before a quest item is left lying: Khalim's Flail,
        // 2x3, found no place free of them, and the game was left with it on the ground. Tomes, the cube and quest
        // items never.)
        // (Nothing on the wish list goes, but spare potions, and to a quest item what else a shop sells again: WantedGuard.GivesWay.)
        double? Cost(Item i) =>
            sparePotionsOnly && !WantedGuard.IsSparePotion(i) ? null
            : _guard.Wishes.For(i) is not null && !(dropKept && WantedGuard.YieldsToQuestItem(i)) && !WantedGuard.IsSparePotion(i) ? null
            : i.IsQuestItem || i.Class is ItemId.TomeOfIdentify or ItemId.TomeOfTownPortal or ItemId.HoradricCube ? null
            // (A unique or set item gives way to a quest item alone, dearer than anything else that may go, a charm worn in the bag
            // dearest: with the cube, the tomes, Mephisto's Soulstone, their charms and a Set Kite Shield the full stash would not
            // take, no 2x3 place was free of what never went, and the Hellforge Hammer was left by Hephasto, the kill lost,
            // run3542 13:18:38.)
            : KeepPolicy.IsTreasure(i) ? (dropKept && !i.IsRuneword ? (_selling.IsKeptCharm(i, player, inventory.Items) ? 200 : 50) : null)
            : i.IsRuneword || (!dropKept && KeepPolicy.IsKept(i)) ? null
            : i.Class is ItemId.ScrollOfIdentify or ItemId.ScrollOfTownPortal ? 2
            : i.IsChippedGem || i.IsStandardGem || i.Class == ItemId.Key ? 15
            : _selling.IsKeptCharm(i, player, inventory.Items) ? 25
            : KeepPolicy.IsKept(i) ? 30
            : _selling.IsToSell(i, player, equipped) ? 1
            : keepPotions && i.IsPotion ? null
            : i.IsRejuvenationPotion ? 20
            : i.IsPotion ? 3 : 2;
        // The place whose items cost least to give up (dropping single cells here and there never made a 2x2 hole:
        // eight potions went, three rejuvenations among them, and the tome still did not fit): its items go, the
        // cheapest first, until the place is free.
        var grid = ItemGrid.Inventory(carried);
        IReadOnlyList<Item>? cheapest = null;
        var cheapestCost = double.MaxValue;
        foreach (var (x, y) in grid.Positions(width, height))
        {
            var under = grid.Covering(x, y, width, height);
            var costs = under.Select(Cost).ToList();
            if (costs.Any(c => c is null) || costs.Sum(c => c!.Value) is var total && total >= cheapestCost)
                continue;
            cheapest = under;
            cheapestCost = total;
        }

        // (Potions lie where they were picked up: no place is of them alone, and yet the rest moved together leaves it.)
        if (cheapest is null && sparePotionsOnly && LaidOutFits([.. carried.Where(i => !WantedGuard.IsSparePotion(i))], width, height))
            return carried.Where(WantedGuard.IsSparePotion).MinBy(i => i.Class);
        return cheapest?.OrderBy(Cost).FirstOrDefault();
    }

    /// <summary>The worn items' lowest durability, as a share of their maximum (1 when nothing wears out).</summary>
    /// <returns>The lowest share, from 0 to 1.</returns>
    // (Measured by D2Dotnet.Game.InventoryExtensions.LowestDurability over one read of the inventory, stage 11; it was
    // read twice, once for a broken item and once for the rest.)
    // (Stage 47: or the share of throws left in the javelins in their hands, which the smith's repair fills again.)
    public double LowestDurability()
    {
        var inventory = _reader.ReadInventory();
        return Math.Min(inventory.LowestDurability(), WeaponSkills.ThrowsLeft(_data, inventory.Items));
    }

    /// <summary>True when the player carries an item of the class (inventory, belt or cursor).</summary>
    /// <param name="item">The item's class.</param>
    /// <returns>Whether one is carried.</returns>
    public bool HasItem(ItemId item) =>
        _reader.ReadInventory().Items.Any(i => i.Class == item && i.Location is ItemLocation.Inventory or ItemLocation.Cursor or ItemLocation.Equipped);

    /// <summary>The keys carried (the stacks' quantities).</summary>
    /// <returns>How many keys.</returns>
    // (Counted by D2Dotnet.Game.InventoryExtensions.KeyCount, stage 11.)
    public int KeysCarried() => _reader.ReadInventory().KeyCount();

    /// <summary>The town portal scrolls carried: the Tome of Town Portal's charges and loose scrolls.</summary>
    /// <returns>How many town portals.</returns>
    // (Counted by D2Dotnet.Game.InventoryExtensions.TownPortalCharges, stage 11.)
    public int TownPortals() => _reader.ReadInventory().TownPortalCharges();

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
