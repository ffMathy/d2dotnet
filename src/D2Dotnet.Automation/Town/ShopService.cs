using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Automation.World;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Town;

// Stage 38 of the architecture's migration: the SampleBot's Shop.cs, what was left of it as a shop (the purse, the trade opened,
// the buys with the repair reserve kept, the town's sellers of potions, scrolls and keys), moved verbatim with its comments.
// The shop's clicks are the VendorPanel's (stage 22): the bot's own, or one over the GameUi a town visit clicks through
// (Bot.VendorOn, as before). Whether the mercenary is dead, for a hireling's menu, was the bot's (ILegacyTownServices'
// MercenaryDead) until stage 69 (step 14): the rule is here now, over the reader and the town visit's MercenaryState.
// Stage 63: the members that wait are asynchronous (...Async, a token passed down to the panels' awaited members, no longer
// bridged); nothing else changed.

/// <summary>Buying from the act's vendors: the purse, the shops opened, and the buys.</summary>
public sealed class ShopService : INpcMenu
{
    /// <summary>Gold kept back from potions and bases for repairs: what their repairs have cost (<see cref="RepairCosts"/>).</summary>
    public int RepairReserve => Costs?.Reserve() ?? 0;

    /// <summary>What their repairs cost, as the smith has charged them (none: nothing is kept back).</summary>
    public RepairCosts? Costs { get; init; }

    private readonly NpcDialog _dialog;
    private readonly VendorPanel _vendor;
    private readonly Func<GameUi, VendorPanel> _vendorOn;
    private readonly GameReader _reader;
    private readonly MercenaryState _mercenary;

    /// <summary>The shops through <paramref name="vendor"/>, and through <paramref name="vendorOn"/> for a visit's own clicks.</summary>
    /// <param name="dialog">The NPC's menu.</param>
    /// <param name="vendor">The shop over the bot's own panels' clicks.</param>
    /// <param name="vendorOn">The shop over a given GameUi (a town visit's).</param>
    /// <param name="reader">The monsters and the mercenary's gear read (whether they are dead, for a hireling's menu).</param>
    /// <param name="mercenary">What the town visits last knew of the mercenary (their death seen, a resurrection failed or done).</param>
    public ShopService(NpcDialog dialog, VendorPanel vendor, Func<GameUi, VendorPanel> vendorOn, GameReader reader, MercenaryState mercenary)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        ArgumentNullException.ThrowIfNull(vendor);
        ArgumentNullException.ThrowIfNull(vendorOn);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(mercenary);
        (_dialog, _vendor, _vendorOn, _reader, _mercenary) = (dialog, vendor, vendorOn, reader, mercenary);
    }

    /// <summary>The shop clicked through <paramref name="ui"/>.</summary>
    public VendorPanel On(GameUi ui) => _vendorOn(ui);

    /// <summary>
    /// The gold the character can spend: carried and stashed (the game pays a vendor, the smith's repairs included, from the stash
    /// once what the character carries runs out: no trip to the stash for it).
    /// </summary>
    public int Purse() => _vendor.Purse();

    /// <summary>Opens the NPC's shop: their dialog, then Trade (found the first time for an NPC not measured yet).</summary>
    public Task<bool> OpenTradeAsync(MonsterId npc, CancellationToken cancellationToken = default) => _vendor.OpenTradeAsync(npc, MercenaryDead, cancellationToken: cancellationToken);

    /// <summary>Picks an option of the NPC's dialog menu, by the keys, else by clicks up the NPC (see <see cref="NpcDialog.ChooseOptionAsync"/>).</summary>
    public Task<bool> ChooseOptionAsync(MonsterId npc, Func<bool> done, double settle, int option = 1, CancellationToken cancellationToken = default) => _dialog.ChooseOptionAsync(npc, done, settle, option, cancellationToken: cancellationToken);

    /// <summary>Picks an option of the NPC's dialog menu with a check that waits (see <see cref="NpcDialog.ChooseOptionUntilAsync"/>).</summary>
    public Task<bool> ChooseOptionUntilAsync(MonsterId npc, Func<CancellationToken, Task<bool>> done, double settle, int option, CancellationToken cancellationToken) =>
        _dialog.ChooseOptionUntilAsync(npc, done, settle, option, cancellationToken);

    /// <summary>Picks the menu's option at <paramref name="option"/> (0 is the first) with the keys (see <see cref="NpcDialog.ChooseOptionByKeysAsync"/>).</summary>
    public Task<bool> ChooseOptionByKeysAsync(MonsterId npc, Func<bool> done, double settle, int option, CancellationToken cancellationToken = default) => _dialog.ChooseOptionByKeysAsync(npc, done, settle, option, cancellationToken: cancellationToken);

    /// <summary>Buys that one item the vendor shows (a right click on it); true when the gold went down.</summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="goods">One of the open shop's.</param>
    /// <param name="atMost">What it may cost, by the price the game shows; dearer, it is not bought (null: whatever it costs).</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public Task<bool> BuyThisAsync(GameUi ui, Item goods, int? atMost = null, CancellationToken cancellationToken = default) => _vendorOn(ui).BuyThisAsync(goods, atMost, cancellationToken: cancellationToken);

    /// <summary>
    /// Buys up to <paramref name="count"/> of an item from the open shop (a right click on it), while there is gold for it
    /// beyond <see cref="RepairReserve"/> (the scrolls whatever the gold); returns how many were bought.
    /// </summary>
    public Task<int> BuyAsync(GameUi ui, ItemId item, int count, CancellationToken cancellationToken = default) => _vendorOn(ui).BuyAsync(item, count, keepGold: Kept(item), cancellationToken: cancellationToken);

    /// <summary>
    /// Buys a belt's worth of potions, or a tome's of scrolls, with one click where there is gold for it beyond
    /// <see cref="RepairReserve"/>, else <paramref name="count"/> one by one (see <see cref="VendorPanel.BuyFillAsync"/>).
    /// </summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="item">What to buy.</param>
    /// <param name="fills">How many the one click buys (0: one by one).</param>
    /// <param name="count">How many are wanted.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<int> BuyFillAsync(GameUi ui, ItemId item, int fills, int count, CancellationToken cancellationToken = default)
    {
        // (The scrolls wanted are bought whatever the gold, a whole tome of them only with the reserve left, or where all of it is wanted.)
        var shop = _vendorOn(ui);
        if (IsScroll(item) && count < fills && !FillsTome(shop.Purse() - RepairReserve, fills, shop.AsksFor(item) ?? 100))
            fills = 0;
        return await shop.BuyFillAsync(item, fills, count, keepGold: Kept(item), cancellationToken).ConfigureAwait(false);
    }

    // A whole tome of scrolls (100 gold each in most towns, misc.txt) for a third of the gold at most, as the potions' kind is chosen (RestockService.StrongestFor).
    // (For half of it, sixteen portals at 1,600 left no gold for healing potions between two rounds with the Chaos Sanctuary's seal
    // bosses; run3998 12:30:59, 24 December 2026.)
    // (At what the shop asks: sixteen at 200 each in Harrogath, 3,200 of 11,700 gold, were priced at half that; run4009 15:10:07, the same day.)
    internal static bool FillsTome(int gold, int scrolls, int price) => gold >= scrolls * price * 3;

    /// <summary>True when a vendor's goods are in memory: the shop is open.</summary>
    public bool IsOpen() => _vendor.IsOpen();

    /// <summary>Every tab of the open shop shown; the goods of them all.</summary>
    public Task<List<Item>> AllGoodsAsync(GameUi ui, CancellationToken cancellationToken = default) => _vendorOn(ui).AllGoodsAsync(cancellationToken: cancellationToken);

    /// <summary>The shop of a potion seller opened for trade, not gamble (see <see cref="VendorPanel.OpenPotionShopAsync"/>).</summary>
    public Task<bool> OpenPotionShopAsync(GameUi ui, MonsterId vendor, CancellationToken cancellationToken = default) => _vendorOn(ui).OpenPotionShopAsync(vendor, MercenaryDead, cancellationToken: cancellationToken);

    /// <summary>The town's potion seller: Akara, Lysander, Ormus, Jamella, Malah.</summary>
    public static MonsterId PotionVendor(AreaId town) => TownNpcs.Of(town)?.Potions ?? MonsterId.Akara;

    /// <summary>Who sells the tomes and scrolls in the town (in Lut Gholein Drognan, not the potion seller).</summary>
    public static MonsterId ScrollVendor(AreaId town) => TownNpcs.Of(town)?.Scrolls ?? PotionVendor(town);

    /// <summary>
    /// The town's seller of keys (misc.txt's key row: Akara, Lysander, Hratli, Jamella, Malah). In Act 3 it is Hratli,
    /// not Ormus the potion seller.
    /// </summary>
    public static MonsterId KeyVendor(AreaId town) => TownNpcs.Of(town)?.Keys ?? PotionVendor(town);

    /// <summary>The town's smith (Charsi, Fara, Hratli, Halbu, Larzuk; Larzuk out of town, the old switch's default).</summary>
    public static MonsterId SmithIn(AreaId town) => TownNpcs.Of(town)?.Smith ?? MonsterId.Larzuk;

    // Whether their mercenary is dead, for a hireling's menu: alive when one is read now, else what the bot last knew of
    // them (their death seen, a resurrection failed or done, one seen alive: the town visit's HireMercenary looks for them for
    // up to 5 s before any shop). Not known at all (a new process that has seen none yet): dead when they wear gear (a
    // mercenary there is), else none hired. (Shop.MercenaryDead, moved to the bot's ILegacyTownServices.MercenaryDead at
    // stage 38, and here, verbatim, at stage 69 step 14.)
    private bool MercenaryDead() =>
        !_reader.ReadMonsters().Any(m => m.IsMercenary && m.GetStat(StatId.Life) > 0)
        && (_mercenary.MercenaryDead ?? _reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Mercenary));

    private static bool IsScroll(ItemId item) => item is ItemId.ScrollOfTownPortal or ItemId.ScrollOfIdentify;

    // What the character cannot play without, bought before the gold kept for repairs: the scrolls, and their bow's arrows or bolts
    // (Sereth's first bow, 113 gold kept for repairs and no arrows bought: the character swung the bow at Fallen, run3732 20:23).
    // (Potions: as much of the repairs' gold as what is worn is worn down, for the smith charges by that. Eight trips from Baal's throne room to Malah with 9,039
    // gold and 9,060 kept for a repair just made bought one Super Healing Potion of 500, and the character went back with none; run4280 22:09:00-22:13:35, 27 December 2026.)
    private int Kept(ItemId item) => IsEssential(item) ? 0
        : (_potions ??= new Survival.PotionEffects(_reader.Database)).KindOf(item) is PotionType.Healing or PotionType.Mana ? KeptFor(RepairReserve, _reader.ReadInventory().LowestDurability()) : RepairReserve;

    private Survival.PotionEffects? _potions;

    // What is kept of the gold a whole repair costs, by how much is left of the most worn item (0 to 1).
    internal static int KeptFor(int reserve, double lowestDurability) => (int)Math.Ceiling(reserve * (1 - Math.Clamp(lowestDurability, 0, 1)));

    private static bool IsEssential(ItemId item) => IsScroll(item) || item is ItemId.Arrows or ItemId.Bolts;
}
