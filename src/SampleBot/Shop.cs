using D2Dotnet.Automation.World;
using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;

/// <summary>Buying from the act's vendors.</summary>
internal static class Shop
{
    // Stage 22 of docs/architecture.md: the NPC menu (ChooseOption, ChooseOptionByKeys) is the library's NpcDialog
    // (Bot.DialogUi), the shop's tabs, goods and buying (OpenTrade, BuyThis, Buy, AllGoods, OpenPotionShop, IsOpen, Purse)
    // its VendorPanel (Bot.VendorUi, or Bot.VendorOn(ui) for the town chores' own panels' clicks). The members below stay
    // as one-line forwarders until stage 69. Stage 38: what to buy and when moved too, the shop to the library's
    // Town.ShopService (Bot.Shops), the purchases to its RestockService (Bot.Restock) and the decisions to its
    // ProfileRestockPlan (Bot.RestockPlan); the members below forward to them until stage 69.

    /// <summary>
    /// The gold she can spend: carried and stashed (the game pays a vendor, the smith's repairs included, from the stash
    /// once what she carries runs out: no trip to the stash for it).
    /// </summary>
    public static int Purse(Bot bot) => bot.Shops.Purse();

    /// <summary>Opens the NPC's shop: their dialog, then Trade (found the first time for an NPC not measured yet).</summary>
    public static Task<bool> OpenTradeAsync(Bot bot, MonsterId npc, CancellationToken cancellationToken = default) => bot.Shops.OpenTradeAsync(npc, cancellationToken: cancellationToken);

    // (Whether her mercenary is dead, for a hireling's menu: since stage 38 the bot's ILegacyTownServices.MercenaryDead.)

    /// <summary>The row of Trade in the NPC's menu (see <see cref="VendorPanel.TradeOption"/>).</summary>
    public static int TradeOption(MonsterId npc, bool mercenaryDead) => VendorPanel.TradeOption(npc, mercenaryDead);

    /// <summary>Picks an option of the NPC's dialog menu, by the keys, else by clicks up the NPC (see <see cref="NpcDialog.ChooseOptionAsync"/>).</summary>
    public static Task<bool> ChooseOptionAsync(Bot bot, MonsterId npc, Func<bool> done, double settle, int option = 1, CancellationToken cancellationToken = default) =>
        bot.Shops.ChooseOptionAsync(npc, done, settle, option, cancellationToken: cancellationToken);

    /// <summary>Picks the menu's option at <paramref name="option"/> (0 is the first) with the keys (see <see cref="NpcDialog.ChooseOptionByKeysAsync"/>).</summary>
    internal static Task<bool> ChooseOptionByKeysAsync(Bot bot, MonsterId npc, Func<bool> done, double settle, int option, CancellationToken cancellationToken = default) =>
        bot.Shops.ChooseOptionByKeysAsync(npc, done, settle, option, cancellationToken: cancellationToken);

    /// <summary>Opens Akara's shop and lists her goods with their grid cells and pages, leaving the shop open.</summary>
    public static async Task ListGoodsAsync(Bot bot, CancellationToken cancellationToken = default)
    {
        if (!await OpenTradeAsync(bot, MonsterId.Akara, cancellationToken: cancellationToken))
            throw new BotStopped("Akara's shop did not open.");
        foreach (var item in bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Vendor))
            Bot.Log($"  {item.Class} at {item.Position} page {item.Page}, {item.Info?.InventoryWidth}x{item.Info?.InventoryHeight}");
    }

    /// <summary>Buys that one item the vendor shows (a right click on it); true when the gold went down.</summary>
    public static Task<bool> BuyThisAsync(Bot bot, GameUi ui, Item goods, CancellationToken cancellationToken = default) => bot.Shops.BuyThisAsync(ui, goods, cancellationToken: cancellationToken);

    /// <summary>
    /// Buys up to <paramref name="count"/> of an item from the open shop (a right click on it), while there is gold for it
    /// beyond <see cref="RepairReserve"/> (the scrolls whatever the gold); returns how many were bought.
    /// </summary>
    public static Task<int> BuyAsync(Bot bot, GameUi ui, ItemId item, int count, CancellationToken cancellationToken = default) =>
        bot.Shops.BuyAsync(ui, item, count, cancellationToken: cancellationToken);

    /// <summary>The town's potion seller: Akara, Lysander, Ormus, Jamella, Malah.</summary>
    public static MonsterId PotionVendor(AreaId town) => D2Dotnet.Automation.Town.ShopService.PotionVendor(town);

    /// <summary>Who sells the tomes and scrolls in the town (in Lut Gholein Drognan, not the potion seller).</summary>
    public static MonsterId ScrollVendor(AreaId town) => D2Dotnet.Automation.Town.ShopService.ScrollVendor(town);

    /// <summary>
    /// In town, fills the belt at the potion seller: healing potions in the first columns, mana potions in the last,
    /// while the gold lasts; tomes and scrolls where they are sold. Bought potions that the belt has no room for go to
    /// the inventory.
    /// </summary>
    public static Task BuyPotionsAsync(Bot bot, GameUi ui, CancellationToken cancellationToken = default) => bot.Restock.BuyPotionsAsync(ui, cancellationToken: cancellationToken);

    /// <summary>
    /// The potions to buy: the belt's free slots, and the spare healing potions to carry in the inventory, for when a
    /// fight empties the belt (a champion pack can); no spares when the inventory is nearly full.
    /// </summary>
    public static (int Belt, int Spare) PotionsWanted(Bot bot) => bot.RestockPlan.PotionsWanted();

    /// <summary>How many healing potions to carry in the inventory besides the belt.</summary>
    public const int SpareHealing = D2Dotnet.Automation.Town.ProfileRestockPlan.SpareHealing;

    /// <summary>
    /// How many mana potions a caster carries in the inventory besides the belt. (5 were drunk before the last of the
    /// three Ancients, who are whole again once she leaves for more.)
    /// </summary>
    public const int SpareMana = D2Dotnet.Automation.Town.ProfileRestockPlan.SpareMana;

    /// <summary>The mana potions a caster carries besides the belt even when the inventory is short of loot room.</summary>
    public const int MinimumSpareMana = D2Dotnet.Automation.Town.ProfileRestockPlan.MinimumSpareMana;

    /// <summary>A caster with gold for them short of mana potions (belt and inventory): a reason to shop.</summary>
    public static bool ManaMissing(Bot bot) => bot.RestockPlan.ManaMissing();

    /// <summary>Keys carried at least: below it a stack is bought (locked chests hold the better loot).</summary>
    public const int MinKeys = D2Dotnet.Automation.Town.ProfileRestockPlan.MinKeys;

    /// <summary>
    /// The town's seller of keys (misc.txt's key row: Akara, Lysander, Hratli, Jamella, Malah). In Act 3 it is Hratli,
    /// not Ormus the potion seller.
    /// </summary>
    public static MonsterId KeyVendor(AreaId town) => D2Dotnet.Automation.Town.ShopService.KeyVendor(town);

    /// <summary>
    /// Keys from the town's key seller when fewer than <see cref="MinKeys"/> are carried and he is not the potion seller
    /// (Hratli in Act 3; elsewhere they are bought with the potions).
    /// </summary>
    public static Task BuyKeysAtKeyVendorAsync(Bot bot, GameUi ui, CancellationToken cancellationToken = default) => bot.Restock.BuyKeysAtKeyVendorAsync(ui, cancellationToken: cancellationToken);

    /// <summary>Gold kept back from potions for repairs.</summary>
    public const int RepairReserve = D2Dotnet.Automation.Town.ShopService.RepairReserve;

    /// <summary>Inventory cells kept free of bought potions for loot.</summary>
    public const int LootRoom = D2Dotnet.Automation.Items.InventoryRoom.LootRoom; // (stage 33: the library's)

    /// <summary>The rejuvenation potions to carry (no vendor sells them: made in the Horadric Cube).</summary>
    public const int Rejuvenations = D2Dotnet.Automation.Town.ProfileRestockPlan.Rejuvenations;

    /// <summary>
    /// Rejuvenation potions made in the Horadric Cube (cubemain.txt: 3 healing potions, any, and 3 mana potions, any,
    /// with a chipped gem: a rejuvenation; with a standard gem: a full one), the cheapest potions carried going in, while
    /// fewer than <see cref="Rejuvenations"/> are carried and the inputs are there.
    /// </summary>
    public static Task CubeRejuvenationsAsync(Bot bot, CancellationToken cancellationToken = default) => bot.Restock.CubeRejuvenationsAsync(cancellationToken: cancellationToken);

    // Antidotes carried: 2, or 4 while a boss whose blows poison is still to be killed in this act.
    internal static int Antidotes(Bot bot) => bot.RestockPlan.Antidotes();

    // Thawing potions carried: 3 while Duriel is still to be killed (Act 2), else none.
    // Only once Duriel is next (the Summoner done, the way to the tombs open): carried for all of Act 2 they took a belt
    // column and four cells, room was left for two mana potions, and the Summoner's tries ended at 0% mana three times.
    internal static int Thawings(Bot bot) => bot.RestockPlan.Thawings();

    /// <summary>
    /// What each of the belt's four columns is for, by what lies ahead: healing in the first two, mana in the last one
    /// or two (a caster lives on it: two, the others one); a boss ahead whose blows poison (Andariel, Radament) gets the
    /// last column for antidotes, Duriel for thawing potions, so they are drunk with a key, not from the inventory.
    /// </summary>
    public static PotionType[] BeltLayout(Bot bot) => bot.RestockPlan.BeltLayout();

    /// <summary>
    /// The bottom potion of a column holding <paramref name="type"/> beyond what the layout plans for it (healing potions
    /// picked up fill any empty column, the mana columns too, and the mana potions then stay in the inventory: none were
    /// bought, the inventory counted), the column with the fewest first; null when the kind has no more columns than
    /// planned. Drunk before the others, so the column empties for its own kind.
    /// </summary>
    public static Item? Surplus(Bot bot, Belt belt, PotionType type) => bot.RestockPlan.Surplus(belt, type);

    /// <summary>True when the potion goes in a column of <paramref name="type"/> (rejuvenations count as healing).</summary>
    // (Stage 33: the library's Items.InventoryRoom; a forwarder until stage 69.)
    public static bool FitsColumn(Item potion, PotionType type) => D2Dotnet.Automation.Items.InventoryRoom.FitsColumn(potion, type);

    /// <summary>True when a vendor's goods are in memory: the shop is open.</summary>
    public static bool IsOpen(Bot bot) => bot.Shops.IsOpen();

    /// <summary>Every tab of the open shop shown; the goods of them all.</summary>
    public static Task<List<Item>> AllGoodsAsync(Bot bot, GameUi ui, CancellationToken cancellationToken = default) => bot.Shops.AllGoodsAsync(ui, cancellationToken: cancellationToken);

    /// <summary>The shop of a potion seller opened for trade, not gamble (see <see cref="VendorPanel.OpenPotionShopAsync"/>).</summary>
    public static Task<bool> OpenPotionShopAsync(Bot bot, GameUi ui, MonsterId vendor, CancellationToken cancellationToken = default) => bot.Shops.OpenPotionShopAsync(ui, vendor, cancellationToken: cancellationToken);

    /// <summary>
    /// Finds where the NPC dialog's Trade is: opens Akara's dialog and clicks above her, higher each time, until the shop
    /// opens. The keyboard does not pick dialog options (Up, Down and Enter were tried). Prints what worked.
    /// </summary>
    public static async Task ProbeTradeAsync(Bot bot, CancellationToken cancellationToken = default)
    {
        try
        {
            if (bot.Player().Area != AreaId.RogueEncampment)
                await bot.RetreatAsync("Probing the shop.", cancellationToken: cancellationToken);
        }
        catch (Died died)
        {
            await bot.RespawnAsync(died, cancellationToken: cancellationToken);
            if (bot.Player().Area != AreaId.RogueEncampment)
                await bot.RetreatAsync("Probing the shop.", cancellationToken: cancellationToken);
        }
        // The dialog floats above the NPC: click straight above them, a little higher each time, until the shop's
        // items appear in memory (wrong options are harmless: Talk starts a speech, Cancel closes the dialog).
        for (var height = 70; height <= 330; height += 12)
        {
            if (!await bot.OpenDialogAsync(MonsterId.Akara, cancellationToken: cancellationToken))
                throw new BotStopped("Akara's dialog did not open.");
            await Clock.DelayAsync(TimeSpan.FromMilliseconds(600), "Shop.ProbeTrade", cancellationToken);
            var akara = bot.Reader.ReadMonsters().First(m => m.Class == MonsterId.Akara);
            bot.Aim(bot.Player().Position, akara.Position, height);
            bot.Input.LeftClick();
            await Clock.DelayAsync(TimeSpan.FromMilliseconds(900), "Shop.ProbeTrade", cancellationToken);
            var open = IsOpen(bot);
            Bot.Log($"{height} pixels above Akara's feet: shop {(open ? "open" : "closed")}, dialog {(bot.Reader.ReadMenus().NpcInteract ? "open" : "closed")}, shop flag {bot.Reader.ReadMenus().NpcShop}.");
            await bot.CloseDialogAsync(cancellationToken: cancellationToken);
            await Clock.DelayAsync(TimeSpan.FromMilliseconds(600), "Shop.ProbeTrade", cancellationToken);
            if (open)
            {
                Bot.Log($"Trade is {height} pixels above Akara's feet (at a height of 720).");
                return;
            }
        }

        Bot.Log("No height above Akara opened the shop.");
    }
}
