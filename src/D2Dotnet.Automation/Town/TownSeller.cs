using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Town;

// Moved verbatim at stage 69 (step 19) of the architecture's migration from the SampleBot's TownChores: the visit's sale (SellAsync)
// and the items still unidentified identified and sold. What they asked of the bot is given to it: the reader, the gear
// rules and the sell policy, the wish list (what is kept), the stash (the treasures a better one replaced), the shops, the sale in the open shop (the LootSale's), the identify and the town's roles. The
// visit's panels' clicks are passed in. The log lines go through ILogger in the same words.

/// <summary>The town visit's sale: what the character carries that is not kept, worn, a supply or an upgrade, sold at the town's vendor.</summary>
public sealed partial class TownSeller
{
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly GearEvaluator _rules;
    private readonly SellPolicy _selling;
    private readonly IWishList _wishes;
    private readonly StashService _stash;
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
    /// <param name="wishes">What the character wants now: kept.</param>
    /// <param name="stash">The treasures a better one replaced, to sell.</param>
    /// <param name="shops">The vendor's shop opened.</param>
    /// <param name="sale">Each item sold in the open shop.</param>
    /// <param name="identifier">The leftovers identified.</param>
    /// <param name="roles">Them, the act's town, the field's mode, the dialog closed, the failures pictured.</param>
    /// <param name="logger">The log lines.</param>
    public TownSeller(GameReader reader, IGameClock clock, GearEvaluator rules, SellPolicy selling, IWishList wishes,
        StashService stash, ShopService shops, LootSale sale, IdentifyService identifier,
        TownServiceRoles roles, ILogger<TownSeller>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(selling);
        ArgumentNullException.ThrowIfNull(wishes);
        ArgumentNullException.ThrowIfNull(stash);
        ArgumentNullException.ThrowIfNull(shops);
        ArgumentNullException.ThrowIfNull(sale);
        ArgumentNullException.ThrowIfNull(identifier);
        ArgumentNullException.ThrowIfNull(roles);
        (_reader, _clock, _rules, _selling, _wishes) = (reader, clock, rules, selling, wishes);
        (_stash, _shops, _sale, _identifier, _roles) = (stash, shops, sale, identifier, roles);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>Who the character sells to in the town (Larzuk out of town).</summary>
    /// <param name="town">The town.</param>
    // (TownNpcs' buyer; Larzuk out of town, the old switch's default.)
    public static MonsterId BuyerIn(AreaId town) => TownNpcs.Of(town)?.Buyer ?? MonsterId.Larzuk;

    /// <summary>
    /// Whether a carried runeword is of no use: not to the mercenary, and the character cannot wear it, or wears better (then only
    /// with the mercenary there to ask about). (A Helm's and a Hard Leather's, worn once and replaced, were carried for ever.)
    /// </summary>
    /// <param name="canWear">Whether the character can wear it.</param>
    /// <param name="upgrade">Whether it is better than what the character wears.</param>
    /// <param name="mercenaryUpgrade">Whether it is better than what the mercenary wears; null when they are not there.</param>
    public static bool RunewordOfNoUse(bool canWear, bool upgrade, bool? mercenaryUpgrade) =>
        mercenaryUpgrade != true && (!canWear || (!upgrade && mercenaryUpgrade == false));

    // Whether a carried item goes at the next vendor: on no wish of theirs, and known for what it is.
    internal static bool IsSold(Item item, IWishList wishes) => item.Class != ItemId.Gold && wishes.For(item) is null
        && (item.IsIdentified || item.Quality is not (ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique or ItemQuality.Crafted));

    /// <summary>
    /// Sells the carried items that are not kept, worn, supplies or upgrades, at the town's vendor: picks each up and
    /// drops it on the shop.
    /// </summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    // (Stage 39: the carried gear explained once, the old static _whyLogged, is the SellPolicy's, game-scoped.)
    internal async Task SellAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        // (What is kept, and how much of it, is the wish list's: the spare potions and thawing potions of the plan, a stack of
        // keys, the gems for the cube, the best base for each runeword, gear for them and the mercenary. All else is sold: the
        // loot, the loose scrolls beside their tome, a runeword neither can use, a treasure a better one replaced in the stash.)
        var toSell = Carried().Where(i => IsSold(i, _wishes) || i.Class != ItemId.Gold && _wishes.For(i) is null && _stash.ToSell.Contains(i.Id)).ToList();
        var purse = _reader.ReadInventory();
        if (IdentifyService.SoldUnread(Carried().Where(i => _wishes.For(i) is null && toSell.All(t => t.Id != i.Id)), _identifier.CanIdentify(),
                purse.Gold + purse.StashGold.Sum(), TomePrice) is { } unread)
        {
            Log(_logger, $"The {unread.Quality} {unread.Class} is sold unread: nothing to identify with, nor the gold for a tome.");
            toSell.Add(unread);
        }
        // Why gear that is neither worn nor sold is carried (a Plate Mail went round for an hour, six cells).
        foreach (var kept in Carried().Where(i => toSell.All(t => t.Id != i.Id) && _rules.SlotOf(i) != GearSlot.None && !i.IsQuestItem && _selling.ExplainOnce(i.Id)))
            Log(_logger, $"Carried, not sold: the {kept.Quality} {kept.Class}: {(_wishes.For(kept) is { } wish ? wish.Reason : "not identified yet")}.");
        foreach (var item in toSell.Where(i => i.IsRuneword))
            Log(_logger, $"The runeword {item.Class} is wanted by none of the wish list's rules (not better than what the character or the mercenary wears): sold.");
        // (Whatever gold the character has: their bag holds nothing but what the character needs when the character leaves the town. A normal Plate Mail was
        // carried for hours, and their armour could not come off for Charsi's imbue, nor a big item be picked up.)
        if (toSell.Count == 0)
            return;

        var vendor = BuyerIn(_roles.Town);
        if (!await _shops.OpenTradeAsync(vendor, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            _roles.Proof.Failure($"Could not open {vendor}'s shop to sell.");
            return;
        }

        await _shops.On(ui).ShownAsync("TownChores.Sell", cancellationToken).ConfigureAwait(false);
        await _roles.Bus.InvokeAsync(new SellItems(toSell), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// What is given up for the free 2 by 4 block sold rather than dropped (before
    /// <see cref="InventoryPacker.KeepReserveAsync"/> drops what is left): the gear the shops' new one replaced since the
    /// sale first. (Run 2626: the Light Plated Boots and Chain Boots just replaced, and a magic Grand Charm, dropped in town
    /// while the character farmed for gold, and the charm picked up again on the way out, to be dropped at the next visit.)
    /// </summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal async Task SellForReserveAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        if (GivenUpForReserve() is null || !await _shops.OpenTradeAsync(BuyerIn(_roles.Town), cancellationToken: cancellationToken).ConfigureAwait(false))
            return;
        await _shops.On(ui).ShownAsync("TownChores.Sell", cancellationToken).ConfigureAwait(false);
        for (var sold = 0; sold < 8 && GivenUpForReserve() is { } item; sold++)
        {
            await _roles.Bus.InvokeAsync(new SellItems([item]), cancellationToken).ConfigureAwait(false);
            if (Carried().Any(i => i.Id == item.Id))
                break;
        }

        await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    // What the town's seller of tomes asks for a Tome of Identify (three times the table's cost: 600 at Akara's, run3894 07:45:03).
    private int TomePrice()
    {
        var info = _reader.Database.Items.Find(ItemId.TomeOfIdentify);
        return TownNpcs.Of(_roles.Town) is { } town && info is not null
            ? _reader.Database.ShopPrices.Price(new Item { Class = ItemId.TomeOfIdentify, Info = info, Quality = ItemQuality.Normal }, town.Healer, _reader.ReadQuests()) ?? info.Cost
            : info?.Cost ?? 0;
    }

    // What is given up next for the free block, the potions kept (null: it is free, or nothing more may go).
    private Item? GivenUpForReserve() =>
        InventoryRoom.HasReserve(Carried()) ? null : _roles.Room.GivenUpFor(InventoryRoom.ReserveWidth, InventoryRoom.ReserveHeight, keepPotions: true);

    /// <summary>The gold a town visit needs (<see cref="Town.Upkeep"/>); null: never short of it.</summary>
    public Func<int>? Upkeep { get; init; }

    /// <summary>Whether their gold, carried and stashed, is less than a town visit needs for repairs and a belt of potions.</summary>
    public bool ShortOfGold() => Upkeep is { } upkeep && _shops.Purse() < upkeep();

    // Whether there is gear or a charm to sell as it is, not only keys or loose scrolls. (Larzuk walked to for 22 gold, the price of one key, between two rounds with a
    // Hell Witch, 5 s with the belt empty; run4280 22:12:46-22:12:52, 27 December 2026.)
    internal bool HasLootToSell() => _selling.WorthSelling(
        Carried().Where(i => i.IsIdentified || i.Quality is not (ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique or ItemQuality.Crafted)),
        _roles.Player.Player(), [.. _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped)]) > 0;

    /// <summary>
    /// True when items are still unidentified (the tome was empty until the scrolls just bought): identified and sold
    /// now, not carried until the inventory is full.
    /// </summary>
    public bool HasLeftoversToIdentify() =>
        Carried().Any(i => !i.IsIdentified && i.Quality is ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique or ItemQuality.Crafted);

    /// <summary>Whether something carried is not identified yet, and there is a scroll or Deckard Cain to identify it.</summary>
    internal bool HasFindsToRead() => HasLeftoversToIdentify() && _identifier.CanIdentify();

    /// <summary>The leftovers identified and sold.</summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal async Task IdentifyLeftoversAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        await _roles.Bus.InvokeAsync(new IdentifyItems(), cancellationToken).ConfigureAwait(false);
        await SellAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
        await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private IReadOnlyList<Item> Carried() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();

    private IReadOnlyList<Item> Equipped() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped).ToList();

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
