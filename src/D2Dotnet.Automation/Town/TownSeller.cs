using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Town;

// Moved verbatim at stage 69 (step 19) of docs/architecture.md from the SampleBot's TownChores: the visit's sale (SellAsync)
// and the items still unidentified identified and sold. What they asked of the bot is given to it: the reader, the gear
// rules and the sell policy, the runewords, what is kept of the potions, the stash (the treasures a better one replaced)
// and its stacking slots, the shops, the sale in the open shop (the LootSale's), the identify and the town's roles. The
// visit's panels' clicks are passed in. The log lines go through ILogger in the same words.

/// <summary>The town visit's sale: what she carries that is not kept, worn, a supply or an upgrade, sold at the town's vendor.</summary>
public sealed partial class TownSeller
{
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly GearEvaluator _rules;
    private readonly SellPolicy _selling;
    private readonly RunewordPlanner _runewords;
    private readonly IRestockPlan _plan;
    private readonly StashService _stash;
    private readonly StashPanel _stashPanel;
    private readonly ShopService _shops;
    private readonly LootSale _sale;
    private readonly IdentifyService _identifier;
    private readonly TownServiceRoles _roles;
    private readonly ILogger _logger;

    /// <summary>Items sold by <paramref name="selling"/>.</summary>
    /// <param name="reader">The inventory, the gold and the mercenary read.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="rules">The gear rules: upgrades, slots, scores, what the mercenary would wear.</param>
    /// <param name="selling">What is sold, and why not.</param>
    /// <param name="runewords">Whether a base is worth keeping.</param>
    /// <param name="plan">The spare potions kept.</param>
    /// <param name="stash">The treasures a better one replaced, to sell.</param>
    /// <param name="stashPanel">The stash's stacking slots (gems are stacked there, not sold).</param>
    /// <param name="shops">The vendor's shop opened.</param>
    /// <param name="sale">Each item sold in the open shop.</param>
    /// <param name="identifier">The leftovers identified.</param>
    /// <param name="roles">Her, the act's town, the field's mode, the dialog closed, the failures pictured.</param>
    /// <param name="logger">The log lines.</param>
    public TownSeller(GameReader reader, IGameClock clock, GearEvaluator rules, SellPolicy selling, RunewordPlanner runewords,
        IRestockPlan plan, StashService stash, StashPanel stashPanel, ShopService shops, LootSale sale, IdentifyService identifier,
        TownServiceRoles roles, ILogger<TownSeller>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(selling);
        ArgumentNullException.ThrowIfNull(runewords);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(stash);
        ArgumentNullException.ThrowIfNull(stashPanel);
        ArgumentNullException.ThrowIfNull(shops);
        ArgumentNullException.ThrowIfNull(sale);
        ArgumentNullException.ThrowIfNull(identifier);
        ArgumentNullException.ThrowIfNull(roles);
        (_reader, _clock, _rules, _selling, _runewords, _plan) = (reader, clock, rules, selling, runewords, plan);
        (_stash, _stashPanel, _shops, _sale, _identifier, _roles) = (stash, stashPanel, shops, sale, identifier, roles);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>Who she sells to in the town (Larzuk out of town).</summary>
    /// <param name="town">The town.</param>
    // (TownNpcs' buyer; Larzuk out of town, the old switch's default.)
    public static MonsterId BuyerIn(AreaId town) => TownNpcs.Of(town)?.Buyer ?? MonsterId.Larzuk;

    /// <summary>
    /// Whether a carried runeword is of no use: not to the mercenary, and she cannot wear it, or wears better (then only
    /// with the mercenary there to ask about). (A Helm's and a Hard Leather's, worn once and replaced, were carried for ever.)
    /// </summary>
    /// <param name="canWear">Whether she can wear it.</param>
    /// <param name="upgrade">Whether it is better than what she wears.</param>
    /// <param name="mercenaryUpgrade">Whether it is better than what the mercenary wears; null when he is not there.</param>
    public static bool RunewordOfNoUse(bool canWear, bool upgrade, bool? mercenaryUpgrade) =>
        mercenaryUpgrade != true && (!canWear || (!upgrade && mercenaryUpgrade == false));

    /// <summary>
    /// Sells the carried items that are not kept, worn, supplies or upgrades, at the town's vendor: picks each up and
    /// drops it on the shop. Only while total gold is below <see cref="SellPolicy.SellingBelowGold"/>, unless the
    /// inventory is nearly full.
    /// </summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    // (Stage 39: the carried gear explained once, the old static _whyLogged, is the SellPolicy's, game-scoped.)
    public async Task SellAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var player = _roles.Player.Player();
        var inventory = _reader.ReadInventory();
        var total = inventory.Gold + inventory.StashGold.Sum();
        var equipped = Equipped();
        var toSell = Carried().Where(i => _selling.IsToSell(i, player, equipped)).ToList();
        // Why gear that is neither worn nor sold is carried (a Plate Mail went round for an hour, six cells).
        foreach (var kept in Carried().Where(i => toSell.All(t => t.Id != i.Id) && _rules.SlotOf(i) != GearSlot.None && !i.IsQuestItem && _selling.ExplainOnce(i.Id)))
            Log(_logger, $"Carried, not sold: the {kept.Quality} {kept.Class}: upgrade {_rules.IsUpgrade(kept, player, equipped)}, runeword base {_runewords.IsWorthyBase(kept)}, score {_rules.Score(kept, player.Class):F0}, identified {kept.IsIdentified}, slot {_rules.SlotOf(kept)}, type {kept.TypeCode}, sockets {kept.GetStat(StatId.NumSockets)}, charm {_selling.IsGoodCharm(kept, player)}, kept {KeepPolicy.IsKept(kept)}, supply {KeepPolicy.IsSupply(kept)}, to sell {_selling.IsToSell(kept, player, equipped)}, location {kept.Location}, quest item {kept.IsQuestItem}.");
        // Potions beyond the reserve (after the belt is filled from them): the weakest go.
        // Rejuvenation potions are never sold; of the others, the strongest (the highest class of each kind) are kept.
        // Counted by kind (mana potions sorted below healing ones were all sold, and the sorceress ran out of mana):
        // up to 6 healing and 5 mana kept, the strongest of each (more filled every cell, and nothing could be picked up
        // to sell or to give the mercenary).
        // (Gold farming, no potions drunk: none kept in the inventory but two rejuvenations; the cells are for loot.)
        // (Stage 42 of docs/architecture.md: the spares are her profile's, the same 6 and 14 as Shop's.)
        toSell.AddRange(Carried().Where(i => i.IsHealingPotion).OrderByDescending(i => i.Class).Skip(_roles.Field.NoPotions ? 0 : _plan.SpareHealing));
        toSell.AddRange(Carried().Where(i => i.IsManaPotion).OrderByDescending(i => i.Class).Skip(_roles.Field.NoPotions ? 0 : _plan.SpareMana));
        if (_roles.Field.NoPotions)
            toSell.AddRange(Carried().Where(i => i.IsRejuvenationPotion).Skip(2));
        // Loose scrolls beside their tome: they only take cells.
        var looseScrolls = Carried().Where(i => KeepPolicy.IsLooseScroll(i, Carried(), full: false)).ToList();
        toSell.AddRange(looseScrolls);
        // Clutter: gems beyond two (two are for the cube's rejuvenations), the best kept; thawing potions and antidotes
        // beyond what the bosses ahead call for (four thawing potions carried on long after Duriel was dead).
        // (Not with the stash's gems tab: there they stack, put there at the next full town visit; a quick selling
        // visit sold a Chipped Ruby.)
        var clutter = Carried().Where(i => _stashPanel.Stash.Slots.Count == 0 && (i.IsChippedGem || i.IsStandardGem)).OrderByDescending(i => i.IsStandardGem).Skip(2)
            .Concat(Carried().Where(i => i.IsThawingPotion).Skip(_plan.Thawings()))
            .Concat(Carried().Where(i => i.IsAntidotePotion).Skip(_plan.Antidotes()))
            // Keys beyond a full stack's worth (three stacks, 34 keys, took three cells). Kept until twelve are, not the
            // first stack only: two single keys picked up, unmerged, one was sold, and with it the next locked chest.
            .Concat(Carried().Where(i => i.Class == ItemId.Key).OrderByDescending(i => i.GetStat(StatId.Quantity) ?? 1)
                .Select((key, index) => (key, before: Carried().Where(k => k.Class == ItemId.Key).OrderByDescending(k => k.GetStat(StatId.Quantity) ?? 1)
                    .Take(index).Sum(k => k.GetStat(StatId.Quantity) ?? 1)))
                .Where(k => k.before >= 12).Select(k => k.key))
            .ToList();
        toSell.AddRange(clutter.Where(c => toSell.All(t => t.Id != c.Id)));
        // A runeword neither she nor the mercenary can wear (a Plate Mail of two runes, 65 strength wanted, hers 35: kept
        // as a runeword for hours, six cells, and her armour could not come off for Charsi's imbue): sold. Not a broken one
        // she would wear again once the smith has repaired it: broken it is worth nothing, and the visit that sells may
        // have no repair in it (or not the gold for it).
        var mercenary = _reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0);
        var mercenaryWears = _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Mercenary).ToList();
        var useless = Carried().Where(i => i.IsRuneword && _rules.SlotOf(i) != GearSlot.None
                                           && RunewordOfNoUse(_rules.CanWear(player, i), _rules.IsUpgrade(i, player, equipped),
                                               mercenary is null ? null : _rules.IsMercenaryUpgrade(i, mercenary, mercenaryWears))
                                           && !_rules.IsWorthRepairing(i, player, equipped)
                                           // (Nor what she has just replaced, kept for now.)
                                           && _selling.Keeps?.Invoke(i) != true
                                           && toSell.All(t => t.Id != i.Id)).ToList();
        foreach (var item in useless)
            Log(_logger, $"The runeword {item.Class} is of no use to her (she wears better, or cannot wear it) or the mercenary: sold.");
        toSell.AddRange(useless);
        // Stashed treasures a better one replaced (taken out of the full stash): sold, whatever the rules say of them.
        var swapped = Carried().Where(i => _stash.ToSell.Contains(i.Id) && toSell.All(t => t.Id != i.Id)).ToList();
        toSell.AddRange(swapped);
        // (A weapon and a shield better together than the staff she holds, each nothing beside it alone: to be worn at the next
        // full visit.)
        var pair = _rules.PairOfHands(player, equipped, _reader.ReadInventory().Items.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Stash));
        toSell.RemoveAll(i => pair.Any(p => p.Id == i.Id));
        // (Not with the 2x4 block taken either: a normal Plate Mail was carried for hours, nine cells free around it, and
        // her armour could not come off for Charsi's imbue, nor a big item be picked up. Nor with a big item to sell: the
        // block was free at the selling, and the potions bought after it filled it.)
        if (toSell.Count == 0 || (total >= SellPolicy.SellingBelowGold && InventoryRoom.FreeCellsOf(Carried()) > 8 && InventoryRoom.HasReserve(Carried()) && !toSell.Any(i => (i.Info?.InventoryWidth ?? 1) * (i.Info?.InventoryHeight ?? 1) >= 4) && looseScrolls.Count == 0 && clutter.Count == 0 && swapped.Count == 0 && useless.Count == 0))
            return;

        var vendor = BuyerIn(_roles.Town);
        if (!await _shops.OpenTradeAsync(vendor, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            _roles.Proof.Failure($"Could not open {vendor}'s shop to sell.");
            return;
        }

        await _shops.On(ui).ShownAsync("TownChores.Sell", cancellationToken).ConfigureAwait(false);
        await _sale.SellInOpenShopAsync(ui, toSell, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// What is given up for the free 2 by 4 block sold rather than dropped (before
    /// <see cref="InventoryPacker.KeepReserveAsync"/> drops what is left): the gear the shops' new one replaced since the
    /// sale first. (Run 2626: the Light Plated Boots and Chain Boots just replaced, and a magic Grand Charm, dropped in town
    /// while she farmed for gold, and the charm picked up again on the way out, to be dropped at the next visit.)
    /// </summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task SellForReserveAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        if (GivenUpForReserve() is null || !await _shops.OpenTradeAsync(BuyerIn(_roles.Town), cancellationToken: cancellationToken).ConfigureAwait(false))
            return;
        await _shops.On(ui).ShownAsync("TownChores.Sell", cancellationToken).ConfigureAwait(false);
        for (var sold = 0; sold < 8 && GivenUpForReserve() is { } item; sold++)
        {
            await _sale.SellInOpenShopAsync(ui, [item], cancellationToken: cancellationToken).ConfigureAwait(false);
            if (Carried().Any(i => i.Id == item.Id))
                break;
        }

        await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    // What is given up next for the free block, the potions kept (null: it is free, or nothing more may go).
    private Item? GivenUpForReserve() =>
        InventoryRoom.HasReserve(Carried()) ? null : _roles.Room.GivenUpFor(InventoryRoom.ReserveWidth, InventoryRoom.ReserveHeight, keepPotions: true);

    /// <summary>
    /// True when items are still unidentified (the tome was empty until the scrolls just bought): identified and sold
    /// now, not carried until the inventory is full.
    /// </summary>
    public bool HasLeftoversToIdentify() =>
        Carried().Any(i => !i.IsIdentified && i.Quality is ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique);

    /// <summary>The leftovers identified and sold.</summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task IdentifyLeftoversAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        await _identifier.IdentifyAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
        await SellAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
        await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private IReadOnlyList<Item> Carried() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();

    private IReadOnlyList<Item> Equipped() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped).ToList();

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
