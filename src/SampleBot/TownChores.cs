using System.Collections.Immutable;
using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Town;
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
// Stage 69 (step 18) of docs/architecture.md: the town tasks are the library's (Activities.TownTasks), which reach what is left
// here through the temporary ITownChores until step 19 moves it too. The members that only forwarded to a service (the gold,
// the identify, the repair, the shops looked over, the base hunt, the mercenary, the grid's questions) are gone, with Shop
// and StashPanel; their callers call the service.
internal sealed class TownChores(Bot bot, GameUi ui, D2Dotnet.Automation.Items.GearEvaluator rules) : D2Dotnet.Automation.Activities.ITownChores
{
    // (Stage 69, step 14: the grid's GridX, GridY and Cell, and the shop's ShopDropPoint, went with StowCursorItemAsync and
    // SellInOpenShopAsync to the library's CursorStower and LootSale, their only users; Columns and Rows were used by none.)

    // Potions kept in the inventory besides the belt; more are sold.
    private const int PotionReserve = 11;

    // (Stage 69, step 15: SlotRects, the worn slots on the inventory panel, moved verbatim with QuestEquipment's clicks to the
    // library's Items.QuestWeapons, which reads them too.)

    // Stage 37 of docs/architecture.md: the visit is the library's Activities.TownRoutine, its steps the town tasks of
    // Activities.TownTasks, in exactly the old Run's order (TownVisitProfile.Full and Quick). The old body's pieces that
    // were no method of their own are below (PickUpCorpseInTown, LogCarried, AnnounceQuickVisit, HasLeftoversToIdentify,
    // BeltRunsShort, EndVisit), moved verbatim.

    /// <summary>The quick visit announced in the log (back from a hit-and-run fight, healed already).</summary>
    public void AnnounceQuickVisit() =>
        Bot.Log("A quick town visit: the belt refilled, then back to the fight.");

    /// <summary>True when her corpse lies in town (a run stopped while she was dead: the next one played on naked).</summary>
    public bool CorpseInTown() => bot.Reader.ReadPlayers().Any(p => p.IsCorpse);

    /// <summary>Her corpse lying in town picked up.</summary>
    public async Task PickUpCorpseInTownAsync(CancellationToken cancellationToken = default)
    {
        // Her corpse lying in town (a run stopped while she was dead: the next one played on naked) picked up first.
        Bot.Log("Her corpse lies in town: picking it up.");
        await bot.PickUpCorpseAsync(cancellationToken: cancellationToken);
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
        await bot.Identifier.IdentifyAsync(ui, cancellationToken: cancellationToken);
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

    // ---- The inventory ----

    private IReadOnlyList<Item> Carried() => bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();

    private IReadOnlyList<Item> Equipped() => bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped).ToList();

    /// <summary>The free cells of the 10 by 4 inventory.</summary>
    public int FreeCells() => ItemGrid.Inventory(Carried()).FreeCells;

    // Stage 69 (step 14) of docs/architecture.md: ClosePanelsAsync (the cursor's item stowed first, then the panels
    // closed) and StowCursorItemAsync moved verbatim to the library's Items.CursorStower (Bot.CursorStower), which the town
    // services and the mercenary take; these forward to it, clicking through this visit's panels.
    private Task ClosePanelsAsync(CancellationToken cancellationToken) => bot.CursorStower.StowCursorAndClosePanelsAsync(ui, cancellationToken: cancellationToken);

    // ---- Buying gear ----

    // Who she sells to in the town: a forwarder to TownNpcs (Larzuk out of town, the old switch's default).
    private static MonsterId BuyerIn(AreaId town) => TownNpcs.Of(town)?.Buyer ?? MonsterId.Larzuk;

    // ---- Wearing ----

    // ---- The bow's arrows and the weapon swap (stage 47 of docs/architecture.md) ----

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
            .Concat(Carried().Where(i => i.IsThawingPotion).Skip(bot.RestockPlan.Thawings()))
            .Concat(Carried().Where(i => i.IsAntidotePotion).Skip(bot.RestockPlan.Antidotes()))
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
        if (toSell.Count == 0 || (total >= D2Dotnet.Automation.Items.SellPolicy.SellingBelowGold && FreeCells() > 8 && InventoryRoom.HasReserve(Carried()) && !toSell.Any(i => (i.Info?.InventoryWidth ?? 1) * (i.Info?.InventoryHeight ?? 1) >= 4) && looseScrolls.Count == 0 && clutter.Count == 0 && swapped.Count == 0 && useless.Count == 0))
            return;

        var vendor = BuyerIn(bot.Town);
        if (!await bot.Shops.OpenTradeAsync(vendor, cancellationToken: cancellationToken))
        {
            bot.Failure($"Could not open {vendor}'s shop to sell.");
            return;
        }

        await Clock.DelayAsync(TimeSpan.FromMilliseconds(400), "TownChores.Sell", cancellationToken);
        await SellInOpenShopAsync(toSell, cancellationToken: cancellationToken);
    }

    // Each item picked up and dropped on the open shop, checked through the gold. (Stage 69, step 14: moved verbatim to the
    // library's Town.LootSale, Bot.LootSale; this forwards to it, clicking through this visit's panels.)
    private Task SellInOpenShopAsync(IReadOnlyList<Item> toSell, CancellationToken cancellationToken) =>
        bot.LootSale.SellInOpenShopAsync(ui, toSell, cancellationToken: cancellationToken);
}

// Stage 69 (step 4) of docs/architecture.md: the static InventoryPanel that stood here is gone. Its geometry, Open and
// Close were the library's Steps.Panels.InventoryPanel (Bot.InventoryUi) since stage 21, FreePlace its static, Drink the
// PotionDrinker's (Bot.Drinker) since stage 25; RefillBeltAsync moved verbatim to the library's Survival.BeltRefiller
// (Bot.BeltRefiller).
