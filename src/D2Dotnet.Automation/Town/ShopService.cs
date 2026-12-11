using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Town;

// Stage 38 of docs/architecture.md: the SampleBot's Shop.cs, what was left of it as a shop (the purse, the trade opened,
// the buys with the repair reserve kept, the town's sellers of potions, scrolls and keys), moved verbatim with its comments.
// The shop's clicks are the VendorPanel's (stage 22): the bot's own, or one over the GameUi a town visit clicks through
// (Bot.VendorOn, as before). Whether the mercenary is dead, for a hireling's menu, is still the bot's (ILegacyTownServices).

/// <summary>Buying from the act's vendors: the purse, the shops opened, and the buys.</summary>
public sealed class ShopService
{
    /// <summary>Gold kept back from potions for repairs.</summary>
    public const int RepairReserve = 3000;

    private readonly NpcDialog _dialog;
    private readonly VendorPanel _vendor;
    private readonly Func<GameUi, VendorPanel> _vendorOn;
    private readonly ILegacyTownServices _legacy;

    /// <summary>The shops through <paramref name="vendor"/>, and through <paramref name="vendorOn"/> for a visit's own clicks.</summary>
    /// <param name="dialog">The NPC's menu.</param>
    /// <param name="vendor">The shop over the bot's own panels' clicks.</param>
    /// <param name="vendorOn">The shop over a given GameUi (a town visit's).</param>
    /// <param name="legacy">What is still the SampleBot's (whether the mercenary is dead).</param>
    public ShopService(NpcDialog dialog, VendorPanel vendor, Func<GameUi, VendorPanel> vendorOn, ILegacyTownServices legacy)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        ArgumentNullException.ThrowIfNull(vendor);
        ArgumentNullException.ThrowIfNull(vendorOn);
        ArgumentNullException.ThrowIfNull(legacy);
        (_dialog, _vendor, _vendorOn, _legacy) = (dialog, vendor, vendorOn, legacy);
    }

    /// <summary>The shop clicked through <paramref name="ui"/>.</summary>
    public VendorPanel On(GameUi ui) => _vendorOn(ui);

    /// <summary>
    /// The gold she can spend: carried and stashed (the game pays a vendor, the smith's repairs included, from the stash
    /// once what she carries runs out: no trip to the stash for it).
    /// </summary>
    public int Purse() => _vendor.Purse();

    /// <summary>Opens the NPC's shop: their dialog, then Trade (found the first time for an NPC not measured yet).</summary>
    public bool OpenTrade(MonsterId npc) => SyncBridge.Run(() => _vendor.OpenTradeAsync(npc, _legacy.MercenaryDead));

    /// <summary>Picks an option of the NPC's dialog menu, by the keys, else by clicks up the NPC (see <see cref="NpcDialog.ChooseOptionAsync"/>).</summary>
    public bool ChooseOption(MonsterId npc, Func<bool> done, double settle, int option = 1) => SyncBridge.Run(() => _dialog.ChooseOptionAsync(npc, done, settle, option));

    /// <summary>Picks the menu's option at <paramref name="option"/> (0 is the first) with the keys (see <see cref="NpcDialog.ChooseOptionByKeysAsync"/>).</summary>
    public bool ChooseOptionByKeys(MonsterId npc, Func<bool> done, double settle, int option) => SyncBridge.Run(() => _dialog.ChooseOptionByKeysAsync(npc, done, settle, option));

    /// <summary>Buys that one item the vendor shows (a right click on it); true when the gold went down.</summary>
    public bool BuyThis(GameUi ui, Item goods) => SyncBridge.Run(() => _vendorOn(ui).BuyThisAsync(goods));

    /// <summary>
    /// Buys up to <paramref name="count"/> of an item from the open shop (a right click on it), while there is gold for it
    /// beyond <see cref="RepairReserve"/> (the scrolls whatever the gold); returns how many were bought.
    /// </summary>
    public int Buy(GameUi ui, ItemId item, int count) => SyncBridge.Run(() => _vendorOn(ui).BuyAsync(item, count, keepGold: IsScroll(item) ? 0 : RepairReserve));

    /// <summary>True when a vendor's goods are in memory: the shop is open.</summary>
    public bool IsOpen() => _vendor.IsOpen();

    /// <summary>Every tab of the open shop shown; the goods of them all.</summary>
    public List<Item> AllGoods(GameUi ui) => SyncBridge.Run(() => _vendorOn(ui).AllGoodsAsync());

    /// <summary>The shop of a potion seller opened for trade, not gamble (see <see cref="VendorPanel.OpenPotionShopAsync"/>).</summary>
    public bool OpenPotionShop(GameUi ui, MonsterId vendor) => SyncBridge.Run(() => _vendorOn(ui).OpenPotionShopAsync(vendor, _legacy.MercenaryDead));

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

    private static bool IsScroll(ItemId item) => item is ItemId.ScrollOfTownPortal or ItemId.ScrollOfIdentify;
}
