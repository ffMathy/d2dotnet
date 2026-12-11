using System.Collections.Frozen;
using System.Collections.Immutable;
using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Automation.World;

/// <summary>
/// What the bot does with items in town: stashes its gold, identifies with the Tome of Identify, wears upgrades, and
/// sells what it does not need (while total gold is below <see cref="D2Dotnet.Automation.Items.SellPolicy.SellingBelowGold"/>, or when the
/// inventory is nearly full). Every step is checked through memory.
/// </summary>
/// <remarks>
/// Positions from the HD layouts (reference pixels from the panel's corner): the inventory (playerinventory*layouthd,
/// a right panel) has a 10 by 4 grid from (93, 897) with 98-pixel cells, the gold button at (429, 1347), and slots
/// head (482, 185, 196x196), neck (718, 353, 98x98), torso (482, 428, 196x294), weapon (108, 232, 196x392), shield
/// (860, 232, 196x392), rings (344, 770) and (718, 770) (98x98), belt (483, 769, 196x98), feet (859, 672, 196x196),
/// gloves (107, 672, 196x196). A shop's goods (vendorpanellayouthd, a left panel) are from (91, 233).
/// </remarks>
internal sealed class TownChores(Bot bot, GameUi ui, D2Dotnet.Automation.Items.GearEvaluator rules)
{
    private const int GridX = 93, GridY = 897, Cell = 98, Columns = 10, Rows = 4;

    // Potions kept in the inventory besides the belt; more are sold.
    private const int PotionReserve = 11;
    private static readonly (int X, int Y) ShopDropPoint = (91 + 5 * Cell, 233 + 4 * Cell);

    internal static readonly FrozenDictionary<Slot, (int X, int Y, int Width, int Height)> SlotRects = new Dictionary<Slot, (int X, int Y, int Width, int Height)>()
    {
        [Slot.Head] = (482, 185, 196, 196), [Slot.Neck] = (718, 353, 98, 98), [Slot.Torso] = (482, 428, 196, 294),
        [Slot.Weapon] = (108, 232, 196, 392), [Slot.Shield] = (860, 232, 196, 392), [Slot.Belt] = (483, 769, 196, 98),
        [Slot.Feet] = (859, 672, 196, 196), [Slot.Gloves] = (107, 672, 196, 196),
    }.ToFrozenDictionary();

    private static readonly ImmutableArray<(int X, int Y, int Width, int Height)> RingRects = [(344, 770, 98, 98), (718, 770, 98, 98)];

    // Stage 37 of docs/architecture.md: the visit is the library's Activities.TownRoutine, its steps the town tasks of
    // TownTasks.cs, in exactly this method's old order (TownVisitProfile.Full and Quick); this stays a forwarder until
    // stage 69. The old body's pieces that were no method of their own are below (PickUpCorpseInTown, LogCarried,
    // AnnounceQuickVisit, HasLeftoversToIdentify, BeltRunsShort, EndVisit), moved verbatim.

    /// <summary>Everything, in order: identify, wear upgrades, sell, buy potions, potions from the inventory to the belt, the gold left to the stash.</summary>
    public async Task RunAsync(bool quick = false, CancellationToken cancellationToken = default) =>
        await bot.TownTasks.VisitAsync(quick ? D2Dotnet.Automation.Activities.TownVisitProfile.Quick : D2Dotnet.Automation.Activities.TownVisitProfile.Full, ui, cancellationToken: cancellationToken);

    /// <summary>The quick visit announced in the log (back from a hit-and-run fight, healed already).</summary>
    public void AnnounceQuickVisit() =>
        Bot.Log("A quick town visit: the belt refilled, then back to the fight.");

    // Something worn broken (the reason for the trip, often): repaired first. (Skipped, her boots stayed
    // broken through five trips back from Baal's waves, each leaving the fight for it, the last to her death.)
    // Still broken (the smith would not: ethereal, or "Repair all: 0" for her chain boots at Larzuk): any
    // other for the slot worn instead, a broken item scoring nothing.
    /// <summary>True when something she wears is broken.</summary>
    public bool WearsBroken() => Equipped().Any(i => i.IsBroken);

    /// <summary>True when the belt is less than half full, or holds no mana potion the build needs.</summary>
    public bool BeltRunsShort()
    {
        var belt = bot.Reader.ReadInventory().Belt;
        // (Or no mana potion in it: a belt full of healing potions bought none, out of mana again in Act 5.)
        return belt.Items.Count < belt.Rows * 4 / 2 || Shop.ManaMissing(bot);
    }

    /// <summary>Potions bought (paid from the stash's gold too: no trip to the stash for it), then the belt refilled.</summary>
    public async Task TopUpPotionsAsync(CancellationToken cancellationToken = default)
    {
        // (Paid from the stash's gold too: no trip to the stash for it.)
        await Shop.BuyPotionsAsync(bot, ui, cancellationToken: cancellationToken);
        await InventoryPanel.RefillBeltAsync(bot, ui, cancellationToken: cancellationToken);
    }

    /// <summary>True when her corpse lies in town (a run stopped while she was dead: the next one played on naked).</summary>
    public bool CorpseInTown() => bot.Reader.ReadPlayers().Any(p => p.IsCorpse);

    /// <summary>Her corpse lying in town picked up.</summary>
    public async Task PickUpCorpseInTownAsync(CancellationToken cancellationToken = default)
    {
        // Her corpse lying in town (a run stopped while she was dead: the next one played on naked) picked up first.
        Bot.Log("Her corpse lies in town: picking it up.");
        await bot.PickUpCorpseAsync(cancellationToken: cancellationToken);
    }

    /// <summary>What she carries, for seeing why a shop sells her nothing (no room, a full belt...).</summary>
    public void LogCarried()
    {
        var carried = Carried();
        var belt = bot.Reader.ReadInventory().Belt;
        Bot.Log($"Carrying ({FreeCells()} cells free, a 2x4 block {(HasReserve(carried) ? "free" : "not free")}): "
                + string.Join(", ", carried.GroupBy(i => $"{i.Quality} {i.Class}").Select(g => g.Count() > 1 ? $"{g.Count()} {g.Key}" : g.Key))
                + $"; belt {belt.Items.Count}/{belt.Rows * 4}: {string.Join(", ", belt.Items.GroupBy(i => i.Class).Select(g => $"{g.Count()} {g.Key}"))}.");
    }

    /// <summary>
    /// True when items are still unidentified (the tome was empty until the scrolls just bought): identified and sold
    /// now, not carried until the inventory is full.
    /// </summary>
    public bool HasLeftoversToIdentify() =>
        Carried().Any(i => !i.IsIdentified && i.Quality is ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique);

    /// <summary>The leftovers identified and sold.</summary>
    public async Task IdentifyLeftoversAsync(CancellationToken cancellationToken = default)
    {
        await IdentifyAsync(cancellationToken: cancellationToken);
        await SellAsync(cancellationToken: cancellationToken);
        await bot.CloseDialogAsync(cancellationToken: cancellationToken);
    }

    /// <summary>The end of a visit, whatever happened in it (the old Run's finally): the dialog, the panels, the cursor.</summary>
    public async Task EndVisitAsync(CancellationToken cancellationToken = default)
    {
        await bot.CloseDialogAsync(cancellationToken: cancellationToken);
        await ClosePanelsAsync(cancellationToken: cancellationToken);
        await bot.ClearCursorAsync(cancellationToken: cancellationToken);
    }

    /// <summary>
    /// The inventory packed for the most room: the items moved to the right, the biggest first, each to the rightmost
    /// (then lowest) place it fits, so the free cells make one block on the left (scattered cells hold no 2 by 4 item).
    /// Moves an item only when it goes further right; at most 24 moves.
    /// </summary>
    public async Task PackInventoryAsync(CancellationToken cancellationToken = default)
    {
        var opened = false;
        try
        {
            for (var move = 0; move < 24; move++)
            {
                var carried = Carried();
                (Item Item, (int X, int Y) To)? best = null;
                foreach (var item in carried.OrderByDescending(i => (i.Info?.InventoryWidth ?? 1) * (i.Info?.InventoryHeight ?? 1)).ThenBy(i => i.Position.X))
                {
                    int width = item.Info?.InventoryWidth ?? 1, height = item.Info?.InventoryHeight ?? 1;
                    var others = carried.Where(i => i.Id != item.Id).ToList();
                    var places = ItemGrid.Inventory(others).Places(width, height)
                        .OrderByDescending(p => p.X).ThenByDescending(p => p.Y).ToList();
                    if (places.Count > 0 && places[0].X > item.Position.X)
                    {
                        best = (item, places[0]);
                        break;
                    }
                }

                if (best is not { } m)
                    break;
                if (!opened)
                {
                    bot.ClosePanels();
                    await OpenInventoryAsync(cancellationToken: cancellationToken);
                    opened = true;
                }

                int w = m.Item.Info?.InventoryWidth ?? 1, h = m.Item.Info?.InventoryHeight ?? 1;
                ui.ClickRightPanel(CentreOf(m.Item));
                if (!Wait(() => OnCursor()?.Id == m.Item.Id, 1.5))
                    break;
                ui.ClickRightPanel(InventoryPanel.CentreOfCells(m.To, w, h));
                if (!Wait(() => OnCursor() is null, 1.5))
                {
                    await bot.ClearCursorAsync(cancellationToken: cancellationToken);
                    break;
                }
            }

            if (opened)
                Bot.Log($"Inventory packed: {FreeCells()} cells free, a 2x4 block {(HasReserve(Carried()) ? "free" : "not free")}.");
        }
        finally
        {
            if (opened)
                await ClosePanelsAsync(cancellationToken: cancellationToken);
        }
    }

    /// <summary>
    /// A short visit for a selling trip (no room left for loot): identified, sold, packed, the gold stashed; then back
    /// through the portal to the loot.
    /// </summary>
    // (Stage 37: TownVisitProfile.Selling run by the TownRoutine; a forwarder until stage 69.)
    public async Task SellingVisitAsync(CancellationToken cancellationToken = default) => await bot.TownTasks.VisitAsync(D2Dotnet.Automation.Activities.TownVisitProfile.Selling, ui, cancellationToken: cancellationToken);

    /// <summary>
    /// Key stacks put together (three stacks of a few keys took three cells): the smallest stack dropped on another,
    /// which the game merges up to 12, while that saves a cell.
    /// </summary>
    public async Task MergeKeysAsync(CancellationToken cancellationToken = default)
    {
        static int Count(Item i) => i.GetStat(StatId.Quantity) ?? 1;
        var opened = false;
        try
        {
            for (var round = 0; round < 6; round++)
            {
                var keys = Carried().Where(i => i.Class == ItemId.Key).OrderBy(Count).ToList();
                if (round == 0 && keys.Count >= 2)
                    Bot.Log($"Keys: {keys.Count} stacks ({string.Join(", ", keys.Select(Count))}).");
                // Fewer stacks possible only while the keys fit in one stack fewer (12 a stack).
                if (keys.Count < 2 || keys.Sum(Count) > 12 * (keys.Count - 1))
                    break;
                var from = keys[0];
                var onto = keys.Skip(1).First(k => Count(k) < 12);
                if (!opened)
                {
                    bot.ClosePanels();
                    await OpenInventoryAsync(cancellationToken: cancellationToken);
                    opened = true;
                }

                ui.ClickRightPanel(CentreOf(from));
                if (!Wait(() => OnCursor()?.Id == from.Id, 1.5))
                {
                    bot.Failure($"Keys: could not pick up the stack at {from.Position} (on the cursor: {OnCursor()?.Class.ToString() ?? "nothing"}).");
                    await bot.ClearCursorAsync(cancellationToken: cancellationToken);
                    break;
                }

                ui.ClickRightPanel(CentreOf(onto));
                Wait(() => OnCursor() is null, 1.5);
                if (OnCursor() is not null)
                {
                    // (The other stack full after all: the rest back where it was.)
                    ui.ClickRightPanel(CentreOf(from));
                    Wait(() => OnCursor() is null, 1.5);
                    await bot.ClearCursorAsync(cancellationToken: cancellationToken);
                    break;
                }

                Bot.Log($"Keys: {Count(from)} put onto a stack of {Count(onto)}.");
            }
        }
        finally
        {
            if (opened)
                await ClosePanelsAsync(cancellationToken: cancellationToken);
        }
    }

    // True when an item of the size fits with its top-left cell at (x, y) among the items.
    private static bool FitsAt(IReadOnlyList<Item> items, int x, int y, int width, int height) => ItemGrid.Inventory(items).FitsAt(x, y, width, height);

    /// <summary>
    /// The free block for a really big item made again before leaving town (a big item picked up into it, potions bought
    /// round it): the cheapest carried items given up (see <see cref="Bot.MakeRoomForAsync"/>).
    /// </summary>
    public async Task KeepReserveAsync(CancellationToken cancellationToken = default)
    {
        if (HasReserve(Carried()))
            return;
        Bot.Log($"No free {ReserveWidth}x{ReserveHeight} block for a big item: making room.");
        bot.ClosePanels();
        // (Not the potions just bought: two greater mana potions were bought and dropped again at once, and she ran
        // dry in the desert.)
        await bot.MakeRoomForAsync(ReserveWidth, ReserveHeight, keepPotions: true, cancellationToken: cancellationToken);
        if (!HasReserve(Carried()))
            Bot.Log($"Still no free {ReserveWidth}x{ReserveHeight} block (only kept items left).");
    }

    // ---- The inventory ----

    private IReadOnlyList<Item> Carried() => bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();

    private IReadOnlyList<Item> Equipped() => bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped).ToList();

    /// <summary>The free cells of the 10 by 4 inventory.</summary>
    public int FreeCells() => ItemGrid.Inventory(Carried()).FreeCells;

    /// <summary>The free cells of the 10 by 4 inventory with these items carried.</summary>
    // (Stage 33: these four and the reserve's size are the library's Items.InventoryRoom; forwarders until stage 69.)
    public static int FreeCellsOf(IReadOnlyList<Item> carried) => D2Dotnet.Automation.Items.InventoryRoom.FreeCellsOf(carried);

    /// <summary>The block kept free in the inventory for a really big item (a two-handed weapon or a body armour is 2 by 4 or 2 by 3).</summary>
    public const int ReserveWidth = D2Dotnet.Automation.Items.InventoryRoom.ReserveWidth, ReserveHeight = D2Dotnet.Automation.Items.InventoryRoom.ReserveHeight;

    /// <summary>True when the inventory has the free <see cref="ReserveWidth"/> by <see cref="ReserveHeight"/> block.</summary>
    public static bool HasReserve(IReadOnlyList<Item> carried) => D2Dotnet.Automation.Items.InventoryRoom.HasReserve(carried);

    /// <summary>
    /// True when an item of the size fits somewhere among the carried items and leaves the free block for a really big
    /// item (<see cref="ReserveWidth"/> by <see cref="ReserveHeight"/>).
    /// </summary>
    public static bool FitsKeepingReserve(IReadOnlyList<Item> carried, int width, int height) =>
        D2Dotnet.Automation.Items.InventoryRoom.FitsKeepingReserve(carried, width, height);

    /// <summary>True when an item of the size fits somewhere among the carried items.</summary>
    public static bool Fits(IReadOnlyList<Item> carried, int width, int height) => D2Dotnet.Automation.Items.InventoryRoom.Fits(carried, width, height);

    private static (int X, int Y) CentreOf(Item item) => InventoryPanel.CentreOf(item);

    private async Task OpenInventoryAsync(CancellationToken cancellationToken) => await InventoryPanel.OpenAsync(bot, cancellationToken: cancellationToken);

    // Never closed with an item on the cursor (a Crown the mercenary would not wear stayed on it when its cell had
    // been taken): it goes into the inventory first.
    private async Task ClosePanelsAsync(CancellationToken cancellationToken)
    {
        await StowCursorItemAsync(cancellationToken: cancellationToken);
        bot.ClosePanels();
    }

    /// <summary>The panels closed, the cursor's item stowed first (the town services' close, stage 38).</summary>
    public Task CloseStowingCursorAsync(CancellationToken cancellationToken = default) => ClosePanelsAsync(cancellationToken);

    /// <summary>
    /// Puts the item on the cursor (if any) into the inventory: into the first free place it fits, with the inventory
    /// open; where none is free, dropped on the ground rather than left on the cursor. True when the cursor is empty.
    /// </summary>
    public async Task<bool> StowCursorItemAsync(CancellationToken cancellationToken = default)
    {
        if (OnCursor() is not { } held)
            return true;
        await OpenInventoryAsync(cancellationToken: cancellationToken);
        int width = held.Info?.InventoryWidth ?? 1, height = held.Info?.InventoryHeight ?? 1;
        if (FreeSpot(Carried(), width, height) is { } spot)
        {
            ui.ClickRightPanel((GridX + Cell * spot.X + Cell * width / 2, GridY + Cell * spot.Y + Cell * height / 2));
            if (Wait(() => OnCursor() is null, 2))
            {
                Bot.Log($"Put {held.Quality} {held.Class} from the cursor into the inventory.");
                return true;
            }
        }

        // No room: on the ground beside her, not on the cursor.
        bot.Failure($"No room for {held.Quality} {held.Class} on the cursor: dropping it.");
        var me = bot.Player().Position;
        bot.Aim(me, new Point(me.X + 2, me.Y), aimHeight: 0);
        bot.Input.LeftClick();
        return Wait(() => OnCursor() is null, 2);
    }

    // The top-left cell of the first free place of the size in the inventory, or null.
    private static (int X, int Y)? FreeSpot(IReadOnlyList<Item> carried, int width, int height) => ItemGrid.Inventory(carried).FreePlace(width, height);

    private Item? OnCursor() => bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor);

    // ---- Gold ----

    /// <summary>Puts the carried gold in the stash: opens the stash, clicks the inventory's gold button, and confirms with Enter.</summary>
    /// <summary>
    /// Gold kept carried for the town's purchases (potions about 100 each, repairs, the reserve): a visit then needs no
    /// trip to the stash to pay, and a death costs a share of this, not of all of it.
    /// </summary>
    public const int CarryFloat = D2Dotnet.Automation.Town.GoldService.CarryFloat;

    /// <summary>
    /// At the stash (only on a visit that goes there anyway): what she carries over <see cref="CarryFloat"/> into it, or
    /// what she lacks of it taken out.
    /// </summary>
    // (Stage 38: the library's Town.GoldService, Bot.Gold; a forwarder until stage 69.)
    public Task StashGoldAsync(CancellationToken cancellationToken = default) => bot.Gold.StashGoldAsync(ui, cancellationToken: cancellationToken);

    /// <summary>
    /// Takes gold out of the stash when potions, tomes or a repair are needed and little is carried: the withdraw button offers all of
    /// it (as much as can be carried), confirmed with Enter. The rest goes back with <see cref="StashGoldAsync"/>.
    /// </summary>
    // The slots worth filling from a shop when empty.
    private static readonly ImmutableArray<Slot> ShopSlots = [Slot.Belt, Slot.Gloves, Slot.Feet, Slot.Head];

    /// <summary>
    /// An empty belt, gloves, boots or helm slot: the best item for it she can wear bought from the town's smith (gold
    /// out of the stash for it if need be). She lost hers with a corpse, and with no belt only four potions fit in it.
    /// True when something was bought.
    /// </summary>
    public async Task<bool> BuyMissingGearAsync(CancellationToken cancellationToken = default)
    {
        var player = bot.Player();
        var empty = ShopSlots.Where(s => !Equipped().Any(e => rules.SlotOf(e) == s)
            && !Carried().Any(c => rules.SlotOf(c) == s && rules.CanWear(player, c))).ToList();
        if (empty.Count == 0)
            return false;
        if (bot.Reader.ReadInventory().Gold < 5000)
            await WithdrawGoldAsync(cancellationToken: cancellationToken);
        var smith = Smith();
        if (!await Shop.OpenTradeAsync(bot, smith, cancellationToken: cancellationToken))
        {
            bot.Failure($"Could not open {smith}'s shop to buy gear.");
            return false;
        }

        var bought = false;
        try
        {
            await Clock.DelayAsync(TimeSpan.FromMilliseconds(400), "TownChores.BuyMissingGear", cancellationToken);
            var goods = bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Vendor).ToList();
            foreach (var slot in empty)
            {
                var best = goods.Where(g => rules.SlotOf(g) == slot && rules.CanWear(player, g)
                                            && Fits(Carried(), g.Info?.InventoryWidth ?? 1, g.Info?.InventoryHeight ?? 1))
                    .MaxBy(g => rules.Score(g, player.Class) ?? 0);
                if (best is null)
                {
                    Bot.Log($"{smith} sells nothing she can wear for the empty {slot} slot.");
                    continue;
                }

                bought |= await Shop.BuyThisAsync(bot, ui, best, cancellationToken: cancellationToken);
            }
        }
        finally
        {
            await bot.CloseDialogAsync(cancellationToken: cancellationToken);
        }

        if (bought)
            bot.Proof("gear bought");
        return bought;
    }

    // Stage 39 of docs/architecture.md: the look over the shops and the hunt for runeword bases are the library's
    // Items.BaseHunter (Bot.BaseHunter), with the tasks' state (InspectShopsTask.LookedOverIn, HuntBasesTask.NextHunt);
    // these stay as one-line forwarders until stage 69.

    /// <summary>The gold (carried and stashed) from which the shops are looked over for upgrades.</summary>
    public const int InspectFromGold = D2Dotnet.Automation.Items.BaseHunter.InspectFromGold;

    /// <summary>
    /// With 10,000 gold or more (once a game): the town's shops looked over for what she or the mercenary would wear
    /// instead of theirs, clearly better, and for runeword bases. True when bought.
    /// </summary>
    public Task<bool> InspectShopsAsync(bool now = false, CancellationToken cancellationToken = default) => bot.BaseHunter.InspectShopsAsync(ui, now, cancellationToken: cancellationToken);

    /// <summary>What a look over the shops may spend: 15% of all her gold, at most 25,000.</summary>
    public static int ShopBudget(int totalGold) => D2Dotnet.Automation.Items.BaseHunter.ShopBudget(totalGold);

    /// <summary>What the worn set must gain from an item bought (about this much life's worth).</summary>
    public const double ShopGain = D2Dotnet.Automation.Items.BaseHunter.ShopGain;

    /// <summary>
    /// The runeword bases worth having looked for in the shops of every other town she has reached, at most every 30
    /// minutes; then back to this town. True when something was bought.
    /// </summary>
    public Task<bool> HuntBasesAsync(CancellationToken cancellationToken = default) => bot.BaseHunter.HuntBasesAsync(ui, cancellationToken: cancellationToken);

    private MonsterId Smith() => SmithIn(bot.Town);

    // The town's smith: a forwarder to TownNpcs (Larzuk out of town, the old switch's default).
    private static MonsterId SmithIn(AreaId town) => TownNpcs.Of(town)?.Smith ?? MonsterId.Larzuk;

    // Who she sells to in the town: a forwarder to TownNpcs (Larzuk out of town, the old switch's default).
    private static MonsterId BuyerIn(AreaId town) => TownNpcs.Of(town)?.Buyer ?? MonsterId.Larzuk;

    /// <summary>All the stash's gold into the inventory (stashed again at the end of the visit).</summary>
    /// <summary>
    /// Takes gold out of the stash: all of it, or <paramref name="amount"/> (typed over the dialog's amount, which is all
    /// of it), for a purchase that must not cost more than that.
    /// </summary>
    // (Stage 38: the library's Town.GoldService, Bot.Gold; forwarders until stage 69.)
    public Task WithdrawGoldAsync(int? amount = null, CancellationToken cancellationToken = default) => bot.Gold.WithdrawGoldAsync(ui, amount, cancellationToken: cancellationToken);

    public Task WithdrawForPotionsAsync(CancellationToken cancellationToken = default) => bot.Gold.WithdrawForPotionsAsync(ui, cancellationToken: cancellationToken);

    /// <summary>
    /// A belt with more than two columns of mana potions has too little room for healing ones: in town, the extra mana
    /// columns are drunk empty (mana potions are cheap), so healing potions get columns.
    /// </summary>
    public void FreeBeltForHealing()
    {
        for (var round = 0; round < 8; round++)
        {
            var belt = bot.Reader.ReadInventory().Belt;
            var manaColumns = belt.Items.Where(i => i.IsManaPotion).Select(i => i.Position.X % 4).Distinct().ToList();
            if (manaColumns.Count <= 2)
                return;
            // The mana column with the fewest potions goes first; its bottom potion is drunk with its belt key.
            var column = manaColumns.OrderBy(c => belt.Items.Count(i => i.Position.X % 4 == c)).First();
            if (round == 0)
                Bot.Log($"The belt has {manaColumns.Count} columns of mana potions: drinking one empty for healing potions.");
            bot.Press(bot.Keys.UseBelt[column]);
            Clock.Sleep(TimeSpan.FromMilliseconds(700), "TownChores.FreeBeltForHealing");
        }
    }

    // ---- Identifying ----

    /// <summary>Identifies the carried magic items with the Tome of Identify: right click on the tome, left click on the item.</summary>
    // (Stage 38: the library's Town.IdentifyService, Bot.Identifier, with the town's Cain; forwarders until stage 69.)
    // A forwarder to TownNpcs: the town's Cain, but none in the Rogue Encampment until he is freed.
    private static MonsterId? CainIn(AreaId town, bool cainFreed) => D2Dotnet.Automation.Town.IdentifyService.CainIn(town, cainFreed);

    public Task IdentifyAsync(CancellationToken cancellationToken = default) => bot.Identifier.IdentifyAsync(ui, cancellationToken: cancellationToken);

    // ---- Wearing ----

    /// <summary>Wears the carried items that score better than what is worn: picks the item up, clicks its slot, and puts what comes off back in the inventory.</summary>
    public async Task WearUpgradesAsync(CancellationToken cancellationToken = default)
    {
        for (var round = 0; round < 6; round++)
        {
            var player = bot.Player();
            var equipped = Equipped();
            var upgrade = Carried().Where(i => rules.IsUpgrade(i, player, equipped)).MaxBy(i => rules.Gain(i, player, equipped));
            if (upgrade is null)
                return;
            if (!await WearAsync(upgrade, cancellationToken: cancellationToken))
                return;
        }
    }

    /// <summary>
    /// Set items worth wearing together (their bonuses), though no one of them is alone: taken from the stash and worn,
    /// all of the group. True when the group is worn.
    /// </summary>
    public async Task<bool> WearSetGroupAsync(CancellationToken cancellationToken = default)
    {
        var player = bot.Player();
        var inventory = bot.Reader.ReadInventory();
        var equipped = Equipped();
        var owned = inventory.Items.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Stash).ToList();
        var group = rules.SetGroup(player, equipped, owned);
        if (group.Count == 0)
            return false;
        var gain = rules.GainOf(group, player, equipped) ?? 0;
        Bot.Log($"Set items worth wearing together (the set {gain:+0;-0} with them, with their set bonuses): {string.Join(", ", group.Select(i => bot.Data.SetItems.Find(i.FileIndex)?.Name ?? i.Class.ToString()))}.");
        var stashed = group.Where(i => i.Location == ItemLocation.Stash).ToList();
        if (stashed.Count > 0 && !await StashPanel.TakeAsync(bot, stashed, "to wear with the rest of its set", cancellationToken))
            return false;
        foreach (var piece in group)
        {
            if (Carried().FirstOrDefault(i => i.Id == piece.Id) is not { } carried || !await WearAsync(carried, cancellationToken: cancellationToken))
                return false;
        }

        bot.Proof("set items worn together");
        return true;
    }

    /// <summary>Wears the carried item: picks it up, clicks its slot, and puts what comes off back where it was. True when worn.</summary>
    // (Stage 47: into a slot given, a quiver into the other hand, which the gear rules give no slot.)
    private async Task<bool> WearAsync(Item upgrade, Slot? into = null, CancellationToken cancellationToken = default)
    {
        {
            var player = bot.Player();
            var equipped = Equipped();
            var slot = into ?? rules.SlotOf(upgrade);
            var replaced = into is null ? rules.Replaces(upgrade, player, equipped) : null;
            var rect = slot == Slot.Ring ? RingRects[RingIndex(replaced, equipped)] : SlotRects[slot];
            await OpenInventoryAsync(cancellationToken: cancellationToken);
            ui.ClickRightPanel(CentreOf(upgrade));
            if (!Wait(() => OnCursor()?.Id == upgrade.Id, 2))
            {
                bot.Failure($"Could not pick up {upgrade.Class} to wear it.");
                return false;
            }

            ui.ClickRightPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
            if (!Wait(() => Equipped().Any(e => e.Id == upgrade.Id), 2))
            {
                bot.Failure($"Could not wear {upgrade.Class}; putting it back.");
                ui.ClickRightPanel(CentreOf(upgrade));
                await StowCursorItemAsync(cancellationToken: cancellationToken);
                return false;
            }

            // What came off is on the cursor: back into the inventory, where the upgrade was.
            await Clock.DelayAsync(TimeSpan.FromMilliseconds(200), "TownChores.Wear", cancellationToken);
            if (OnCursor() is { } off)
            {
                ui.ClickRightPanel(CentreOf(upgrade));
                Wait(() => OnCursor() is null, 2);
                Bot.Log($"Wearing {upgrade.Quality} {upgrade.Class} instead of {off.Class}.");
            }
            else
            {
                Bot.Log($"Wearing {upgrade.Quality} {upgrade.Class}.");
            }

            return true;
        }
    }

    // ---- The bow's arrows and the weapon swap (stage 47 of docs/architecture.md) ----

    /// <summary>
    /// The ammunition her bow shoots: a stack bought from the town's smith while she carries no spare (WeaponSkills
    /// .AmmunitionToBuy), and a carried quiver put in her other hand when she wears none or hers runs low. True when one was
    /// bought or worn.
    /// </summary>
    public async Task<bool> SeeToAmmunitionAsync(CancellationToken cancellationToken = default)
    {
        var changed = false;
        if (D2Dotnet.Automation.Items.WeaponSkills.AmmunitionToBuy(bot.Data, bot.Reader.ReadInventory().Items) is { } ammunition
            && Shop.Purse(bot) >= 500)
        {
            var smith = Smith();
            var what = ammunition == ItemId.Bolts ? "bolts for her crossbow" : "arrows for her bow";
            if (!await Shop.OpenTradeAsync(bot, smith, cancellationToken: cancellationToken))
            {
                bot.Failure($"Could not open {smith}'s shop for {what}.");
            }
            else
            {
                try
                {
                    await Clock.DelayAsync(TimeSpan.FromMilliseconds(400), "TownChores.SeeToAmmunition", cancellationToken);
                    changed = await Shop.BuyAsync(bot, ui, ammunition, 1, cancellationToken: cancellationToken) > 0;
                    Bot.Log(changed ? $"A quiver of {what} bought from {smith}." : $"{smith} sold her no {what}.");
                }
                finally
                {
                    await bot.CloseDialogAsync(cancellationToken: cancellationToken);
                }
            }
        }

        if (D2Dotnet.Automation.Items.WeaponSkills.AmmunitionToWear(bot.Data, bot.Reader.ReadInventory().Items) is { } quiver && await WearAsync(quiver, Slot.Shield, cancellationToken: cancellationToken))
        {
            bot.WeaponSkills.Forget();
            changed = true;
        }

        return changed;
    }

    /// <summary>
    /// A carried weapon with charges of a curse her build wants from the weapon swap (the Amazon's Wand of Lower Resistance)
    /// put in the swap's weapon hand: the inventory opened, the hands swapped, the wand worn, the hands swapped back. True
    /// when worn.
    /// </summary>
    public async Task<bool> WearOnSwapAsync(CancellationToken cancellationToken = default)
    {
        var player = bot.Player();
        var profile = bot.ProfileProvider.For(player);
        foreach (var curse in D2Dotnet.Automation.Items.SwapCurses.Wanted(profile, player, bot.Items.Difficulty))
        {
            if (D2Dotnet.Automation.Items.SwapCurses.ToWear(bot.Data, bot.Reader.ReadInventory().Items, curse, i => rules.CanWear(player, i)) is not { } wand)
                continue;
            await OpenInventoryAsync(cancellationToken: cancellationToken);
            bot.Press(bot.Keys.SwapWeapons);
            await Clock.DelayAsync(TimeSpan.FromMilliseconds(300), "TownChores.WearOnSwap", cancellationToken);
            var worn = await WearAsync(wand, Slot.Weapon, cancellationToken: cancellationToken);
            bot.Press(bot.Keys.SwapWeapons);
            await Clock.DelayAsync(TimeSpan.FromMilliseconds(300), "TownChores.WearOnSwap", cancellationToken);
            bot.WeaponSkills.Forget();
            if (!worn)
                return false;
            Bot.Log($"The {wand.Info?.Name ?? wand.Class.ToString()} with {D2Dotnet.Automation.Items.WeaponSkills.ChargesOf(wand, curse)?.Charges} charges of "
                    + $"{D2Dotnet.Automation.Combat.SkillWords.Of(curse)} is on her weapon swap.");
            bot.Proof("a wand put on the weapon swap");
            return true;
        }

        return false;
    }

    // Stage 39: the mercenary's gear is the library's Town.MercenaryService (Bot.Mercenaries), with the items he refused
    // (once the statics _refusedByMercenary and _refusedKinds); a forwarder until stage 69.

    /// <summary>
    /// Gives the mercenary the carried items it would do better with than with its own (a polearm, a helm, armour no use
    /// to the player).
    /// </summary>
    public Task GearMercenaryAsync(CancellationToken cancellationToken = default) => bot.Mercenaries.GearMercenaryAsync(ui, cancellationToken: cancellationToken);

    // Which ring slot holds the ring to replace: 0 (right hand) or 1 (left hand). The equipped item's position is taken
    // as its body location (7 for the left hand), else the first slot.
    private static int RingIndex(Item? replaced, IReadOnlyList<Item> equipped) =>
        replaced is null ? (equipped.Count(e => e.Info?.Type == "ring") == 0 ? 0 : 1) : replaced.Position.X == 7 ? 1 : 0;

    // ---- Repairing ----

    /// <summary>The worn items' lowest durability, as a share of their maximum (1 when nothing wears out).</summary>
    public double LowestDurability() => bot.LowestDurability();

    // (Stage 37: no repair until a time after one failed, and the gold she had when the smith last did not repair, are
    // the Repair task's state; stage 38: the library's Town.RepairService's, Bot.Repairs, the repair itself too.)

    /// <summary>Repairs everything at the town's smith (Charsi, Fara, Hratli, Halbu, Larzuk) once something worn is below half its durability.</summary>
    // (A forwarder until stage 69.)
    public Task RepairAsync(CancellationToken cancellationToken = default) => bot.Repairs.RepairAsync(ui, cancellationToken: cancellationToken);

    /// <summary>
    /// Sells, in the open shop, the carried loot the rules sell, but nothing the mercenary would wear better (the visit's
    /// sale comes after his gear is seen to); the gold it brought.
    /// </summary>
    internal async Task<int> SellLootHereAsync(CancellationToken cancellationToken = default)
    {
        var player = bot.Player();
        var equipped = Equipped();
        var mercenary = bot.Reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0);
        var mercenaryWears = bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Mercenary).ToList();
        var loot = Carried().Where(i => bot.Selling.IsToSell(i, player, equipped)
                                        && (mercenary is null || !rules.IsMercenaryUpgrade(i, mercenary, mercenaryWears))).ToList();
        if (loot.Count == 0)
            return 0;
        var before = Shop.Purse(bot);
        Bot.Log($"Short of gold for the repair: {loot.Count} items of loot sold to the smith, the repair tried again.");
        await SellInOpenShopAsync(loot, cancellationToken: cancellationToken);
        return Shop.Purse(bot) - before;
    }

    // ---- The mercenary ----

    // Stage 39 of docs/architecture.md: the mercenary is the library's Town.MercenaryService (Bot.Mercenaries): KindFor,
    // IsKind, CheckMercenaryKind, the hire with its resurrection and Greiz's list, the HireMercenary task's NoHireUntil.
    // What stays here is the visit's: whether this visit's hire went without for want of gold (one TownChores a visit).
    // These are one-line forwarders until stage 69.

    // This visit's HireMercenary left her without a mercenary for want of gold (too little for any, or the resurrection
    // not paid for): the visit's sale may bring it.
    private bool _mercenaryWantsGold;

    /// <summary>A mercenary the gold did not reach, seen to again after the sale once she has the most it can cost.</summary>
    public async Task HireWithSaleGoldAsync(CancellationToken cancellationToken = default)
    {
        if (!_mercenaryWantsGold)
            return;
        _mercenaryWantsGold = false;
        _mercenaryWantsGold = await bot.Mercenaries.HireWithSaleGoldAsync(ui, cancellationToken: cancellationToken);
    }

    /// <summary>Out of town, with the mercenary beside her for two seconds: whether he is of the class's kind.</summary>
    public static void CheckMercenaryKind(Bot bot) => bot.Mercenaries.CheckMercenaryKind();

    /// <summary>A mercenary when none follows her (resurrected, or hired), of one kind all game long.</summary>
    public async Task HireMercenaryAsync(CancellationToken cancellationToken = default) => _mercenaryWantsGold = await bot.Mercenaries.HireMercenaryAsync(ui, cancellationToken: cancellationToken);


    // ---- Selling ----

    /// <summary>
    /// Sells the carried items that are not kept, worn, supplies or upgrades, at the town's vendor: picks each up and
    /// drops it on the shop. Only while total gold is below <see cref="D2Dotnet.Automation.Items.SellPolicy.SellingBelowGold"/>, unless the
    /// inventory is nearly full.
    /// </summary>
    // (Stage 39: the carried gear explained once, the old static _whyLogged, is the SellPolicy's, game-scoped.)
    public async Task SellAsync(CancellationToken cancellationToken = default)
    {
        var player = bot.Player();
        var inventory = bot.Reader.ReadInventory();
        var total = inventory.Gold + inventory.StashGold.Sum();
        var equipped = Equipped();
        var toSell = Carried().Where(i => bot.Selling.IsToSell(i, player, equipped)).ToList();
        // Why gear that is neither worn nor sold is carried (a Plate Mail went round for an hour, six cells).
        foreach (var kept in Carried().Where(i => toSell.All(t => t.Id != i.Id) && bot.Items.SlotOf(i) != Slot.None && !i.IsQuestItem && bot.Selling.ExplainOnce(i.Id)))
            Bot.Log($"Carried, not sold: the {kept.Quality} {kept.Class}: upgrade {rules.IsUpgrade(kept, player, equipped)}, runeword base {bot.Runewords.IsWorthyBase(kept)}, score {rules.Score(kept, player.Class):F0}, identified {kept.IsIdentified}, slot {bot.Items.SlotOf(kept)}, type {kept.TypeCode}, sockets {kept.GetStat(StatId.NumSockets)}, charm {bot.Selling.IsGoodCharm(kept, player)}, kept {D2Dotnet.Automation.Items.KeepPolicy.IsKept(kept)}, supply {D2Dotnet.Automation.Items.KeepPolicy.IsSupply(kept)}, to sell {bot.Selling.IsToSell(kept, player, equipped)}, location {kept.Location}, quest item {kept.IsQuestItem}.");
        // Potions beyond the reserve (after the belt is filled from them): the weakest go.
        // Rejuvenation potions are never sold; of the others, the strongest (the highest class of each kind) are kept.
        // Counted by kind (mana potions sorted below healing ones were all sold, and the sorceress ran out of mana):
        // up to 6 healing and 5 mana kept, the strongest of each (more filled every cell, and nothing could be picked up
        // to sell or to give the mercenary).
        // (Gold farming, no potions drunk: none kept in the inventory but two rejuvenations; the cells are for loot.)
        // (Stage 42 of docs/architecture.md: the spares are her profile's, the same 6 and 14 as Shop's.)
        toSell.AddRange(Carried().Where(i => i.IsHealingPotion).OrderByDescending(i => i.Class).Skip(bot.NoPotions ? 0 : bot.RestockPlan.SpareHealing));
        toSell.AddRange(Carried().Where(i => i.IsManaPotion).OrderByDescending(i => i.Class).Skip(bot.NoPotions ? 0 : bot.RestockPlan.SpareMana));
        if (bot.NoPotions)
            toSell.AddRange(Carried().Where(i => i.IsRejuvenationPotion).Skip(2));
        // Loose scrolls beside their tome: they only take cells.
        var looseScrolls = Carried().Where(i => D2Dotnet.Automation.Items.KeepPolicy.IsLooseScroll(i, Carried(), full: false)).ToList();
        toSell.AddRange(looseScrolls);
        // Clutter: gems beyond two (two are for the cube's rejuvenations), the best kept; thawing potions and antidotes
        // beyond what the bosses ahead call for (four thawing potions carried on long after Duriel was dead).
        // (Not with the stash's gems tab: there they stack, put there at the next full town visit; a quick selling
        // visit sold a Chipped Ruby.)
        var clutter = Carried().Where(i => bot.StashUi.Stash.Slots.Count == 0 && (i.IsChippedGem || i.IsStandardGem)).OrderByDescending(i => i.IsStandardGem).Skip(2)
            .Concat(Carried().Where(i => i.IsThawingPotion).Skip(Shop.Thawings(bot)))
            .Concat(Carried().Where(i => i.IsAntidotePotion).Skip(Shop.Antidotes(bot)))
            // Keys beyond a full stack's worth (three stacks, 34 keys, took three cells). Kept until twelve are, not the
            // first stack only: two single keys picked up, unmerged, one was sold, and with it the next locked chest.
            .Concat(Carried().Where(i => i.Class == ItemId.Key).OrderByDescending(i => i.GetStat(StatId.Quantity) ?? 1)
                .Select((key, index) => (key, before: Carried().Where(k => k.Class == ItemId.Key).OrderByDescending(k => k.GetStat(StatId.Quantity) ?? 1)
                    .Take(index).Sum(k => k.GetStat(StatId.Quantity) ?? 1)))
                .Where(k => k.before >= 12).Select(k => k.key))
            .ToList();
        toSell.AddRange(clutter.Where(c => toSell.All(t => t.Id != c.Id)));
        // A runeword neither she nor the mercenary can wear (a Plate Mail of two runes, 65 strength wanted, hers 35: kept
        // as a runeword for hours, six cells, and her armour could not come off for Charsi's imbue): sold.
        var mercenary = bot.Reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0);
        var mercenaryWears = bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Mercenary).ToList();
        var useless = Carried().Where(i => i.IsRuneword && bot.Items.SlotOf(i) != Slot.None && !rules.CanWear(player, i)
                                           && (mercenary is null || !rules.IsMercenaryUpgrade(i, mercenary, mercenaryWears))
                                           && toSell.All(t => t.Id != i.Id)).ToList();
        foreach (var item in useless)
            Bot.Log($"The runeword {item.Class} is of no use to her (she cannot wear it) or the mercenary: sold.");
        toSell.AddRange(useless);
        // Stashed treasures a better one replaced (taken out of the full stash): sold, whatever the rules say of them.
        var swapped = Carried().Where(i => bot.Stash.ToSell.Contains(i.Id) && toSell.All(t => t.Id != i.Id)).ToList();
        toSell.AddRange(swapped);
        // (Not with the 2x4 block taken either: a normal Plate Mail was carried for hours, nine cells free around it, and
        // her armour could not come off for Charsi's imbue, nor a big item be picked up. Nor with a big item to sell: the
        // block was free at the selling, and the potions bought after it filled it.)
        if (toSell.Count == 0 || (total >= D2Dotnet.Automation.Items.SellPolicy.SellingBelowGold && FreeCells() > 8 && HasReserve(Carried()) && !toSell.Any(i => (i.Info?.InventoryWidth ?? 1) * (i.Info?.InventoryHeight ?? 1) >= 4) && looseScrolls.Count == 0 && clutter.Count == 0 && swapped.Count == 0 && useless.Count == 0))
            return;

        var vendor = BuyerIn(bot.Town);
        if (!await Shop.OpenTradeAsync(bot, vendor, cancellationToken: cancellationToken))
        {
            bot.Failure($"Could not open {vendor}'s shop to sell.");
            return;
        }

        await Clock.DelayAsync(TimeSpan.FromMilliseconds(400), "TownChores.Sell", cancellationToken);
        await SellInOpenShopAsync(toSell, cancellationToken: cancellationToken);
    }

    // Each item picked up and dropped on the open shop, checked through the gold.
    private async Task SellInOpenShopAsync(IReadOnlyList<Item> toSell, CancellationToken cancellationToken)
    {
        foreach (var item in toSell)
        {
            var gold = bot.Reader.ReadInventory().Gold;
            // Where the item is now (selling moves nothing, but the list read before may be stale).
            var now = Carried().FirstOrDefault(i => i.Id == item.Id) ?? item;
            ui.ClickRightPanel(CentreOf(now));
            if (!Wait(() => OnCursor()?.Id == item.Id, 2))
            {
                bot.Failure($"Could not pick up {item.Quality} {item.Class} at {now.Position} to sell it (on the cursor: {OnCursor()?.Class.ToString() ?? "nothing"}).");
                await bot.ClearCursorAsync(cancellationToken: cancellationToken);
                continue;
            }

            ui.ClickLeftPanel(ShopDropPoint);
            if (Wait(() => OnCursor() is null && bot.Reader.ReadInventory().Gold > gold, 2))
            {
                Bot.Log($"Sold {item.Quality} {item.Class} for {bot.Reader.ReadInventory().Gold - gold} gold.");
            }
            else
            {
                bot.Failure($"Could not sell {item.Class}; putting it back.");
                ui.ClickRightPanel(CentreOf(item));
                Wait(() => OnCursor() is null, 2);
            }
        }
    }

    private static bool Wait(Func<bool> condition, double seconds)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
                return true;
            Clock.Sleep(TimeSpan.FromMilliseconds(100), "TownChores.Wait");
        }

        return condition();
    }
}

// Stage 21 of docs/architecture.md: the panel's geometry, Open, Close and FreePlace moved to the library's
// D2Dotnet.Automation.Steps.Panels.InventoryPanel (Bot.InventoryUi) and stay here as one-line forwarders until stage 69.
// Refilling the belt stays here (it moves with the shops' belt layout); drinking from it is the library's PotionDrinker
// since stage 25 (Bot.Drinker), Drink a forwarder to it.
/// <summary>The inventory panel: where its cells are, opening it, and moving potions with it.</summary>
internal static class InventoryPanel
{
    /// <summary>Where an inventory item's centre is, in the right panel's reference pixels.</summary>
    public static (int X, int Y) CentreOf(Item item) => HdLayout.Default.InventoryGrid.CentreOf(item);

    public static Task OpenAsync(Bot bot, CancellationToken cancellationToken = default) => bot.InventoryUi.OpenAsync(cancellationToken: cancellationToken);

    public static Task CloseAsync(Bot bot, CancellationToken cancellationToken = default) => bot.InventoryUi.CloseAsync(cancellationToken: cancellationToken);

    /// <summary>Where an item of the size spanning <paramref name="cell"/> (its top-left cell) is centred.</summary>
    public static (int X, int Y) CentreOfCells((int X, int Y) cell, int width, int height) =>
        HdLayout.Default.InventoryGrid.CentreOfCells(cell, width, height);

    /// <summary>The top-left cell of the first free place an item of the size fits in among the carried items, or null.</summary>
    public static (int X, int Y)? FreePlace(IReadOnlyList<Item> items, int width, int height) =>
        D2Dotnet.Automation.Steps.Panels.InventoryPanel.FreePlace(items, width, height);

    /// <summary>
    /// Drinks a potion of the kind from the inventory (a right click on it); false when there is none. (Stage 25: the
    /// library's PotionDrinker drinks, its one potion path; every caller passed the bot's own panels' clicks.)
    /// </summary>
    public static Task<bool> DrinkAsync(Bot bot, GameUi ui, PotionType type, CancellationToken cancellationToken = default) => bot.Drinker.DrinkFromInventoryAsync(type, cancellationToken: cancellationToken);

    /// <summary>
    /// Moves potions from the inventory into the belt's free slots (a shift click on each): healing potions first, a
    /// third of the room for mana potions. Returns how many moved.
    /// </summary>
    public static async Task<int> RefillBeltAsync(Bot bot, GameUi ui, CancellationToken cancellationToken = default)
    {
        var inventory = bot.Reader.ReadInventory();
        var room = inventory.Belt.Rows * 4 - inventory.Belt.Items.Count;
        var potions = inventory.Items.Where(i => i.Location == ItemLocation.Inventory && (i.IsPotion || i.IsAntidotePotion || i.IsThawingPotion)).ToList();
        if (room <= 0 || potions.Count == 0)
            return 0;

        // Each kind up to its columns in the layout (Shop.BeltLayout), in the layout's order: a kind with more than its
        // columns would take an empty column that another kind is planned for (a belt all healing and mana left the
        // antidotes for Radament in the inventory).
        var layout = Shop.BeltLayout(bot);

        // A column held by a potion the layout has no column for (a thawing potion left from Act 5's way, an antidote
        // after Radament) while a planned kind waits with no column free: drunk, so its column opens (a thawing potion
        // in the fourth column kept her healing potions in the inventory, the belt's one healing column full, and she
        // died in the River of Flame with two full rejuvenations in her pack).
        var columnsFree = Enumerable.Range(0, 4).Count(c => inventory.Belt.Items.All(i => i.Position.X % 4 != c));
        var waiting = layout.Distinct().Any(type => potions.Any(p => D2Dotnet.Automation.Items.InventoryRoom.FitsColumn(p, type))
            && !Enumerable.Range(0, 4).Any(c => inventory.Belt.Items.Where(i => i.Position.X % 4 == c).ToList() is var column
                                              && column.Count > 0 && column.Count < inventory.Belt.Rows && D2Dotnet.Automation.Items.InventoryRoom.FitsColumn(column[0], type)));
        if (columnsFree == 0 && waiting)
        {
            // (Also a column of a kind beyond its columns in the layout, the one with the fewest: the two mana columns
            // held healing potions picked up, and her mana potions stayed in the inventory, none bought, the inventory
            // counted; she fought Diablo's seals at 0 to 10% mana.)
            var surplus = layout.Distinct().Select(type => Shop.Surplus(bot, inventory.Belt, type)).OfType<Item>().Select(i => i.Position.X % 4).ToHashSet();
            if (surplus.Count > 0)
                Bot.Log($"Belt columns {string.Join(", ", surplus.Select(c => c + 1))} hold a kind beyond the layout's ({string.Join(", ", layout)}): drunk, for the potions waiting.");
            foreach (var column in inventory.Belt.Items.GroupBy(i => i.Position.X % 4)
                         .Where(g => surplus.Contains(g.Key) || !layout.Any(type => g.All(i => D2Dotnet.Automation.Items.InventoryRoom.FitsColumn(i, type)))))
            {
                Bot.Log($"Drinking the {column.First().Class} in belt column {column.Key + 1} (more of its kind than the layout plans, or none planned): room for the potions waiting.");
                foreach (var _ in column)
                {
                    bot.Press(bot.Keys.UseBelt[column.Key]);
                    await Clock.DelayAsync(TimeSpan.FromMilliseconds(400), "InventoryPanel.RefillBelt", cancellationToken);
                }
            }

            inventory = bot.Reader.ReadInventory();
            room = inventory.Belt.Rows * 4 - inventory.Belt.Items.Count;
        }

        var order = new List<Item>();
        foreach (var type in layout.Distinct())
        {
            var wanted = inventory.Belt.Rows * layout.Count(t => t == type) - inventory.Belt.Items.Count(i => D2Dotnet.Automation.Items.InventoryRoom.FitsColumn(i, type));
            order.AddRange(potions.Where(p => D2Dotnet.Automation.Items.InventoryRoom.FitsColumn(p, type) && !order.Contains(p))
                .OrderBy(p => p.IsRejuvenationPotion).Take(Math.Max(0, wanted)));
        }

        order = order.Take(room).ToList();
        if (order.Count == 0)
            return 0;
        await OpenAsync(bot, cancellationToken: cancellationToken);
        var moved = 0;
        foreach (var potion in order)
        {
            var belt = bot.Reader.ReadInventory().Belt;
            var before = belt.Items.Count;
            ui.ClickRightPanel(CentreOf(potion), shift: true);
            var deadline = DateTime.UtcNow.AddSeconds(1);
            while (bot.Reader.ReadInventory().Belt.Items.Count == before && DateTime.UtcNow < deadline)
                await Clock.DelayAsync(TimeSpan.FromMilliseconds(20), "InventoryPanel.RefillBelt", cancellationToken);
            if (bot.Reader.ReadInventory().Belt.Items.Count == before)
            {
                var now = bot.Reader.ReadInventory();
                var cursor = now.Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor);
                bot.Failure($"Could not move {potion.Class} at {potion.Position} into the belt (belt: "
                            + string.Join(", ", now.Belt.Items.OrderBy(i => i.Position.X).Select(i => $"{i.Class} at {i.Position}"))
                            + $"; layout {string.Join(", ", layout)}; on the cursor: {cursor?.Class.ToString() ?? "nothing"}"
                            + $"; still in the inventory: {now.Items.Any(i => i.Id == potion.Id && i.Location == ItemLocation.Inventory)}).");
                break;
            }
            moved++;
        }

        await CloseAsync(bot, cancellationToken: cancellationToken);
        if (moved > 0)
            Bot.Log($"Moved {moved} potions from the inventory to the belt.");
        return moved;
    }
}
