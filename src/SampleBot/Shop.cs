using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;

/// <summary>Buying from the act's vendors.</summary>
internal static class Shop
{
    /// <summary>
    /// The gold she can spend: carried and stashed (the game pays a vendor, the smith's repairs included, from the stash
    /// once what she carries runs out: no trip to the stash for it).
    /// </summary>
    public static int Purse(Bot bot) => bot.Reader.ReadInventory() is var i ? i.Gold + i.StashGold.Sum() : 0;

    // The heights learned in earlier runs (%LOCALAPPDATA%\D2Dotnet	rade-heights.txt, "npc=height" lines). Declared
    // before TradeHeights: static fields start in the order they are written, and TradeHeights, first, read a path
    // still null (File.Exists(null) is false), so no learned height was ever read back.
    private static readonly string HeightsFile =
        Path.Combine(BotFiles.Folder, "trade-heights.txt");

    // How far above each NPC's feet their dialog's Trade is (pixels at a height of 720), found by clicking upwards
    // from 130 until the shop opens; measured for Akara: 166 (Cancel or Akara below 130, Talk at 142 to 154).
    private static readonly Dictionary<MonsterId, int> TradeHeights = LoadHeights();

    private static Dictionary<MonsterId, int> LoadHeights()
    {
        var heights = new Dictionary<MonsterId, int> { [MonsterId.Akara] = 166 };
        try
        {
            foreach (var line in File.Exists(HeightsFile) ? File.ReadAllLines(HeightsFile) : [])
            {
                var parts = line.Split('=');
                if (parts.Length == 2 && Enum.TryParse<MonsterId>(parts[0], out var npc) && int.TryParse(parts[1], out var height))
                    heights[npc] = height;
            }
        }
        catch (IOException)
        {
        }

        return heights;
    }

    private static void SaveHeights()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(HeightsFile)!);
            File.WriteAllLines(HeightsFile, TradeHeights.Select(h => $"{h.Key}={h.Value}"));
        }
        catch (IOException)
        {
        }
    }

    /// <summary>Opens the NPC's shop: their dialog, then Trade (found the first time for an NPC not measured yet).</summary>
    public static bool OpenTrade(Bot bot, MonsterId npc) =>
        ChooseOption(bot, npc, () => IsOpen(bot), settle: 1.5, option: TradeOption(npc, IsHireling(npc) && MercenaryDead(bot)));

    private static bool IsHireling(MonsterId npc) => TownNpcs.NpcTown(npc) is { } town && TownNpcs.Of(town)?.Hireling == npc;

    // Whether her mercenary is dead, for a hireling's menu: alive when one is read now, else what the bot last knew of
    // him (his death seen, a resurrection failed or done, one seen alive: the town visit's HireMercenary looks for him for
    // up to 5 s before any shop). Not known at all (a new process that has seen none yet): dead when he wears gear (a
    // mercenary there is), else none hired.
    private static bool MercenaryDead(Bot bot) =>
        !bot.Reader.ReadMonsters().Any(m => m.IsMercenary && m.GetStat(StatId.Life) > 0)
        && (TownChores.MercenaryDead ?? bot.Reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Mercenary));

    /// <summary>
    /// The row of Trade in the NPC's menu: the second (under Talk), but lower for a town's hireling who trades
    /// (Asheara), who hires out her mercenaries first (Talk, Hire, Trade: the second row opened her list of mercenaries,
    /// and her shop was tried for 45 s at every visit to Kurast, never opened), and offers to resurrect a dead one above
    /// that (Talk, Resurrect, Hire, Trade: run2611's base hunt in Kurast, its mercenary dead, picked Hire, then
    /// Resurrect, for 28 s). With none hired, or one alive, the menu has no Resurrect row.
    /// </summary>
    public static int TradeOption(MonsterId npc, bool mercenaryDead) =>
        IsHireling(npc) ? (mercenaryDead ? 3 : 2) : 1;

    /// <summary>
    /// Picks an option of the NPC's dialog menu (the trade, Warriv's "Go East"): the menu floats above the NPC, so its
    /// options are clicked at heights up the NPC until <paramref name="done"/> holds; the height that worked is kept
    /// (per NPC: only one option is wanted of each) and tried first next time.
    /// </summary>
    public static bool ChooseOption(Bot bot, MonsterId npc, Func<bool> done, double settle, int option = 1)
    {
        if (ChooseOptionByKeys(bot, npc, done, settle, option))
            return true;
        // A menu with no Talk row (Act 4's: Halbu's reads Trade/Repair, Cancel; Jamella's Trade, Gamble, Cancel): the row
        // above, by the keys too, before the clicks.
        if (option > 0 && ChooseOptionByKeys(bot, npc, done, settle, option - 1))
            return true;

        // The learned height and round it first (the dialog grows with its options: Akara gains "Reset Stat/Skill
        // Points" after the Den of Evil), then the whole range again.
        var scan = Enumerable.Range(0, 20).Select(i => 130 + 12 * i);
        IEnumerable<int> heights = TradeHeights.TryGetValue(npc, out var known)
            ? new[] { 0, 8, -8, 16, -16, 24, -24 }.Select(d => known + d).Concat(scan).Distinct()
            : scan;
        foreach (var height in heights)
        {
            if (!bot.OpenDialog(npc))
                return false;
            Thread.Sleep(600);
            if (bot.Reader.ReadMonsters().FirstOrDefault(m => m.Class == npc) is not { } who)
                return false;
            bot.Aim(bot.Player().Position, who.Position, height);
            bot.Input.LeftClick();
            var deadline = DateTime.UtcNow.AddSeconds(settle);
            while (DateTime.UtcNow < deadline && !done())
                Thread.Sleep(150);
            if (done())
            {
                if (!TradeHeights.TryGetValue(npc, out var before) || before != height)
                {
                    TradeHeights[npc] = height;
                    SaveHeights();
                }

                return true;
            }

            bot.CloseDialog();
            Thread.Sleep(500);
        }

        return false;
    }

    /// <summary>
    /// Picks the menu's option at <paramref name="option"/> (0 is the first) with the keys, as on a controller: Home to
    /// the first, Down to the option, Enter. The menu (npcdialogpanelhd.json) is a list sized by its texts and placed
    /// over the NPC, so its rows have no fixed place on screen; the keys need none. The options the bot wants are the
    /// second of each menu: Trade (or Trade/Repair), Warriv's Go East, Meshif's Sail East.
    /// </summary>
    internal static bool ChooseOptionByKeys(Bot bot, MonsterId npc, Func<bool> done, double settle, int option)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (!bot.OpenDialog(npc))
                return false;
            var deadline = DateTime.UtcNow.AddSeconds(2);
            while (DateTime.UtcNow < deadline && !bot.Reader.ReadMenus().NpcInteract)
                Thread.Sleep(100);
            if (!bot.Reader.ReadMenus().NpcInteract)
            {
                bot.CloseDialog();
                continue;
            }

            Thread.Sleep(300);
            // The cursor away from the menu (a hovered row would take the selection) while the keys pick.
            var me = bot.Player();
            bot.Aim(me.Position, me.Position, 0);
            bot.Input.PressKey(VkHome);
            for (var i = 0; i < option; i++)
            {
                Thread.Sleep(120);
                bot.Input.PressKey(Native.VkDown);
            }

            Thread.Sleep(120);
            bot.Input.PressKey(Native.VkReturn);
            deadline = DateTime.UtcNow.AddSeconds(settle);
            while (DateTime.UtcNow < deadline && !done())
                Thread.Sleep(150);
            if (done())
                return true;
            bot.CloseDialog();
            Thread.Sleep(400);
        }

        Bot.Log($"Could not pick option {option} of {npc}'s menu with the keys; trying clicks.");
        return false;
    }

    private const int VkHome = 0x24;

    /// <summary>Opens Akara's shop and lists her goods with their grid cells and pages, leaving the shop open.</summary>
    public static void ListGoods(Bot bot)
    {
        if (!OpenTrade(bot, MonsterId.Akara))
            throw new BotStopped("Akara's shop did not open.");
        foreach (var item in bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Vendor))
            Bot.Log($"  {item.Class} at {item.Position} page {item.Page}, {item.Info?.InventoryWidth}x{item.Info?.InventoryHeight}");
    }

    // The shop's tabs and goods (vendorpanellayouthd.json, a left panel): four tabs from (82, 162), 249 by 75; the grid
    // from (91, 233), 98-pixel cells. A vendor item's page is its tab (Akara: weapons on 1 and 2, the rest on 3).
    private const int TabX = 82, TabY = 162, TabWidth = 249, TabHeight = 75, GridX = 91, GridY = 233, Cell = 98;

    /// <summary>Buys that one item the vendor shows (a right click on it); true when the gold went down.</summary>
    public static bool BuyThis(Bot bot, GameUi ui, Item goods)
    {
        var gold = Purse(bot);
        ui.ClickLeftPanel((TabX + TabWidth * goods.Page + TabWidth / 2, TabY + TabHeight / 2));
        Thread.Sleep(250);
        int width = goods.Info?.InventoryWidth ?? 1, height = goods.Info?.InventoryHeight ?? 1;
        ui.ClickLeftPanel((GridX + Cell * goods.Position.X + Cell * width / 2, GridY + Cell * goods.Position.Y + Cell * height / 2), right: true);
        var deadline = DateTime.UtcNow.AddSeconds(1.5);
        while (DateTime.UtcNow < deadline && Purse(bot) == gold)
            Thread.Sleep(100);
        var bought = Purse(bot) < gold;
        if (bought)
            Bot.Log($"Bought {goods.Quality} {goods.Class} for {gold - Purse(bot)} gold.");
        return bought;
    }

    /// <summary>
    /// Buys up to <paramref name="count"/> of an item from the open shop (a right click on it), while there is gold for it;
    /// returns how many were bought, checked through the gold.
    /// </summary>
    public static int Buy(Bot bot, GameUi ui, ItemId item, int count)
    {
        var bought = 0;
        for (var i = 0; i < count; i++)
        {
            // Gold kept for repairs (potions bought at every visit of a long Act 4 struggle left her 17 gold, and a
            // broken shield).
            if (Purse(bot) < RepairReserve && !IsScroll(item))
                break;
            if (bot.Reader.ReadInventory().Items.FirstOrDefault(v => v.Location == ItemLocation.Vendor && v.Class == item) is not { } goods)
                break;
            var gold = Purse(bot);
            ui.ClickLeftPanel((TabX + TabWidth * goods.Page + TabWidth / 2, TabY + TabHeight / 2));
            Thread.Sleep(250);
            var width = goods.Info?.InventoryWidth ?? 1;
            var height = goods.Info?.InventoryHeight ?? 1;
            ui.ClickLeftPanel((GridX + Cell * goods.Position.X + Cell * width / 2, GridY + Cell * goods.Position.Y + Cell * height / 2), right: true);
            var deadline = DateTime.UtcNow.AddSeconds(1.5);
            while (DateTime.UtcNow < deadline && Purse(bot) == gold)
                Thread.Sleep(100);
            if (Purse(bot) == gold)
                break; // not enough gold, or the click missed
            bought++;
        }

        if (bought > 0)
            Bot.Log($"Bought {bought} {item}.");
        return bought;
    }

    /// <summary>The town's potion seller: Akara, Lysander, Ormus, Jamella, Malah.</summary>
    public static MonsterId PotionVendor(AreaId town) => TownNpcs.Of(town)?.Potions ?? MonsterId.Akara;

    /// <summary>Who sells the tomes and scrolls in the town (in Lut Gholein Drognan, not the potion seller).</summary>
    public static MonsterId ScrollVendor(AreaId town) => TownNpcs.Of(town)?.Scrolls ?? PotionVendor(town);

    /// <summary>
    /// In town, fills the belt at the potion seller: healing potions in the first columns, mana potions in the last,
    /// while the gold lasts; tomes and scrolls where they are sold. Bought potions that the belt has no room for go to
    /// the inventory.
    /// </summary>
    // The scrolls in the Tome of Identify (0 without one).
    private static int IdentifyScrolls(Bot bot) =>
        Carried(bot).FirstOrDefault(i => i.Class == ItemId.TomeOfIdentify)?.GetStat(StatId.Quantity) ?? 0;

    public static void BuyPotions(Bot bot, GameUi ui)
    {
        // (Gold farming: the belt filled with the cheapest potions below; first the scrolls for the tomes, a way to town,
        // and keys for locked chests.)
        if (bot.NoPotions)
        {
            if ((bot.TownPortals() < 4 || bot.KeysCarried() < MinKeys || IdentifyScrolls(bot) < 5) && OpenPotionShop(bot, ui, PotionVendor(bot.Town)))
            {
                try
                {
                    if (bot.TownPortals() < 4)
                        Buy(bot, ui, ItemId.ScrollOfTownPortal, 8 - bot.TownPortals());
                    // Identify scrolls too: without them the tome ran empty, nothing found was identified, and nothing
                    // was sold (129 "Could not identify Amulet" in a night of farming).
                    if (Carried(bot).FirstOrDefault(i => i.Class == ItemId.TomeOfIdentify) is { } idTome && (idTome.GetStat(StatId.Quantity) ?? 0) < 10)
                        Buy(bot, ui, ItemId.ScrollOfIdentify, 10 - (idTome.GetStat(StatId.Quantity) ?? 0));
                    BuyKeys(bot, ui);
                }
                finally
                {
                    bot.CloseDialog();
                }
            }

            // (Lut Gholein's potion seller sells no identify scrolls: Drognan does. Without this the tome stayed empty.)
            if (ScrollVendor(bot.Town) != PotionVendor(bot.Town) && IdentifyScrolls(bot) < 5)
                BuyScrolls(bot, ui, ScrollVendor(bot.Town));
        }

        var inventory = bot.Reader.ReadInventory();
        var (room, spare) = PotionsWanted(bot);
        var tomes = !bot.HasItem(ItemId.TomeOfIdentify) || !bot.HasItem(ItemId.TomeOfTownPortal);
        // (Antidotes missing count too, with the gold for them.)
        var antidotesMissing = Carried(bot).Count(i => i.IsAntidotePotion) < Antidotes(bot) && Purse(bot) >= 500;
        var thawingMissing = Carried(bot).Count(i => i.IsThawingPotion) < Thawings(bot) && Purse(bot) >= 500;
        // (Mana potions missing count too: a belt full of healing potions picked up, the mana columns too, and the
        // spare healing ones carried skipped the shop with no mana potion at all; out of mana in a fight, again and again
        // in Act 5.)
        var caster = bot.Player().Class is CharacterClass.Sorceress or CharacterClass.Necromancer or CharacterClass.Warlock;
        var manaMissing = ManaMissing(bot);
        if ((room + spare <= 0 && !manaMissing && !tomes && !antidotesMissing && !thawingMissing && !WantsCubeRejuvenation(bot) && bot.KeysCarried() >= MinKeys)
            || Purse(bot) < 50 || bot.Player().Area != bot.Town)
            return;
        var vendor = PotionVendor(bot.Town);
        if (!OpenTrade(bot, vendor))
        {
            bot.Failure($"Could not open {vendor}'s shop.");
            return;
        }

        try
        {
            List<Item> Goods() => bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Vendor).ToList();
            var goods = Goods();
            // The goods of a tab are in memory only once it is shown: the other tabs opened, Misc last.
            List<Item> AllTabs()
            {
                var seen = Goods();
                for (var tab = 3; tab >= 1 && !seen.Any(g => g.IsPotion); tab--)
                {
                    ui.ClickLeftPanel((TabX + TabWidth * tab + TabWidth / 2, TabY + TabHeight / 2));
                    Thread.Sleep(400);
                    seen = Goods();
                }

                return seen;
            }

            goods = AllTabs();
            // No potions at all: the menu has no Talk row (Jamella's reads Trade, Gamble, Cancel), so the row picked as
            // Trade was Gamble, whose goods are never potions (nothing was bought in Act 4 for an hour). The row above.
            if (!goods.Any(g => g.IsPotion))
            {
                bot.CloseDialog();
                Thread.Sleep(300);
                if (ChooseOptionByKeys(bot, vendor, () => IsOpen(bot), settle: 1.5, option: 0))
                {
                    Thread.Sleep(400);
                    goods = AllTabs();
                    Bot.Log(goods.Any(g => g.IsPotion) ? $"{vendor}'s Trade is the menu's first row." : $"{vendor}'s first row shows no potions either.");
                }
            }

            if (!goods.Any(g => g.IsPotion))
                Bot.Log($"{vendor}'s goods show no potion: {goods.Count} items on pages {string.Join(", ", goods.Select(g => g.Page).Distinct().Order())}"
                        + $" ({string.Join(", ", goods.Take(12).Select(g => g.Class))}); room {room}, spare {spare}.");
            // The best kind while there is gold for it; below 20,000 the kind below it (greater potions at every visit
            // took 80,000 gold in a few hours).
            var wealthy = Purse(bot) >= 20_000;
            ItemId Kind(PotionType type, ItemId none)
            {
                var kinds = goods.Where(g => g.IsPotionOf(type)).Select(g => g.Class).Distinct().Order().ToList();
                // (Gold farming: the cheapest kind, minor potions cost a few gold.)
            return kinds.Count == 0 ? none : bot.NoPotions ? kinds[0] : wealthy || kinds.Count == 1 ? kinds[^1] : kinds[^2];
            }

            var healing = Kind(PotionType.Healing, ItemId.MinorHealingPotion);
            var mana = Kind(PotionType.Mana, ItemId.MinorManaPotion);
            // The belt's columns as BeltLayout plans them: what each kind lacks (in the belt and carried for it).
            var layout = BeltLayout(bot);
            var belt = bot.Reader.ReadInventory().Belt;
            int Lacking(PotionType type) => Math.Max(0, belt.Rows * layout.Count(t => t == type)
                - belt.Items.Count(i => FitsColumn(i, type)) - Carried(bot).Count(i => FitsColumn(i, type)));
            // The belt first, then the tomes (a way back to town, identifying), then spares with what gold is left.
            Buy(bot, ui, healing, Math.Min(room, Lacking(PotionType.Healing)));
            Buy(bot, ui, mana, Lacking(PotionType.Mana));
            if (bot.NoPotions)
                return;
            foreach (var tome in new[] { ItemId.TomeOfTownPortal, ItemId.TomeOfIdentify })
            {
                if (!bot.HasItem(tome) && TownChores.FreeCellsOf(Carried(bot)) >= 4)
                    Buy(bot, ui, tome, 1);
            }

            // Scrolls for the tomes (bought scrolls go into the tome): town portals to get home, identifying.
            if (bot.HasItem(ItemId.TomeOfTownPortal) && bot.TownPortals() < 8)
                Buy(bot, ui, ItemId.ScrollOfTownPortal, 8 - bot.TownPortals());
            if (Carried(bot).FirstOrDefault(i => i.Class == ItemId.TomeOfIdentify) is { } idTome && (idTome.GetStat(StatId.Quantity) ?? 0) < 5)
                Buy(bot, ui, ItemId.ScrollOfIdentify, 5 - (idTome.GetStat(StatId.Quantity) ?? 0));

            Buy(bot, ui, healing, spare);
            BuyKeys(bot, ui);
            // Antidotes against poison (Andariel's, the spiders' and the Venom Lords'), drunk from the inventory.
            // More while a poisoning boss is ahead (Andariel, Radament: his blows and his skeletons' poison).
            if (goods.Any(g => g.Class == ItemId.AntidotePotion) && Purse(bot) >= 500
                && Carried(bot).Count(i => i.IsAntidotePotion) is var antidotes && antidotes < Antidotes(bot)
                && TownChores.FreeCellsOf(Carried(bot)) >= 4 + Antidotes(bot) - antidotes)
                Buy(bot, ui, ItemId.AntidotePotion, Antidotes(bot) - antidotes);
            // Thawing potions while Duriel is ahead: his Holy Freeze and cold blows, half of it resisted for a while.
            if (goods.Any(g => g.Class == ItemId.ThawingPotion) && Purse(bot) >= 500
                && Carried(bot).Count(i => i.IsThawingPotion) is var thawings && thawings < Thawings(bot)
                && TownChores.FreeCellsOf(Carried(bot)) >= 4 + Thawings(bot) - thawings)
                Buy(bot, ui, ItemId.ThawingPotion, Thawings(bot) - thawings);
            // For a rejuvenation from the cube (none is sold): 3 healing and 3 mana potions in the inventory beyond what
            // the belt takes, the cheapest sold.
            if (WantsCubeRejuvenation(bot))
            {
                var cheapHealing = goods.Where(g => g.IsPotionOf(PotionType.Healing)).Select(g => g.Class).DefaultIfEmpty(healing).Min();
                var cheapMana = goods.Where(g => g.IsPotionOf(PotionType.Mana)).Select(g => g.Class).DefaultIfEmpty(mana).Min();
                var wantedEach = 3 * (Rejuvenations - RejuvenationsCarried(bot));
                Buy(bot, ui, cheapHealing, Math.Min(TownChores.FreeCellsOf(Carried(bot)) / 2, Math.Max(0, wantedEach - Carried(bot).Count(i => i.IsHealingPotion))));
                Buy(bot, ui, cheapMana, Math.Min(TownChores.FreeCellsOf(Carried(bot)), Math.Max(0, wantedEach - Carried(bot).Count(i => i.IsManaPotion))));
            }

            // A caster's spells run on mana (a pack fought with Fire Ball empties it in a minute): spares of it too.
            // (Half the loot room given up for them: with 10 to 12 cells free she bought 6, and levelling in the Worldstone
            // Keep ran out of mana every 8 minutes, back to town at 1 to 4%.)
            // (At least four, keeping two cells for loot: with the cube, the staff and Duriel's thawing potions carried, the
            // loot room left none, and the tombs' tries ended at 0% mana.)
            var manaCarried = Carried(bot).Count(i => i.IsManaPotion);
            var manaRoom = Math.Max(TownChores.FreeCellsOf(Carried(bot)) - LootRoom / 2,
                Math.Min(MinimumSpareMana - manaCarried, TownChores.FreeCellsOf(Carried(bot)) - 2));
            if (caster && manaRoom > 0)
                Buy(bot, ui, mana, Math.Min(manaRoom, Math.Max(0, SpareMana - manaCarried)));
        }
        finally
        {
            bot.CloseDialog();
        }

        if (ScrollVendor(bot.Town) != vendor)
            BuyScrolls(bot, ui, ScrollVendor(bot.Town));
    }

    // The tomes and their scrolls from the town's scroll seller when the potion seller has none (Drognan).
    private static void BuyScrolls(Bot bot, GameUi ui, MonsterId vendor)
    {
        var idTome = Carried(bot).FirstOrDefault(i => i.Class == ItemId.TomeOfIdentify);
        var wanted = !bot.HasItem(ItemId.TomeOfTownPortal) || !bot.HasItem(ItemId.TomeOfIdentify) || bot.TownPortals() < 8
            || (idTome?.GetStat(StatId.Quantity) ?? 0) < 5;
        if (!wanted || Purse(bot) < 50 || !OpenTrade(bot, vendor))
            return;
        try
        {
            foreach (var tome in new[] { ItemId.TomeOfTownPortal, ItemId.TomeOfIdentify })
            {
                if (!bot.HasItem(tome) && TownChores.FreeCellsOf(Carried(bot)) >= 4)
                    Buy(bot, ui, tome, 1);
            }

            if (bot.HasItem(ItemId.TomeOfTownPortal) && bot.TownPortals() < 8)
                Buy(bot, ui, ItemId.ScrollOfTownPortal, 8 - bot.TownPortals());
            if (Carried(bot).FirstOrDefault(i => i.Class == ItemId.TomeOfIdentify) is { } tomeNow && (tomeNow.GetStat(StatId.Quantity) ?? 0) < 5)
                Buy(bot, ui, ItemId.ScrollOfIdentify, 5 - (tomeNow.GetStat(StatId.Quantity) ?? 0));
        }
        finally
        {
            bot.CloseDialog();
        }
    }

    /// <summary>
    /// The potions to buy: the belt's free slots, and the spare healing potions to carry in the inventory, for when a
    /// fight empties the belt (a champion pack can); no spares when the inventory is nearly full.
    /// </summary>
    public static (int Belt, int Spare) PotionsWanted(Bot bot)
    {
        var inventory = bot.Reader.ReadInventory();
        var room = inventory.Belt.Rows * 4 - inventory.Belt.Items.Count;
        var carried = inventory.Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
        // Spares only while LootRoom cells stay free (loot to sell, to wear, to give the mercenary).
        // (Half the loot room, as for mana, and before it: with the loot room whole, the mana spares took the cells and
        // she went into Nightmare's Dark Wood with no healing potion left, and died to a pack of Brutes.)
        var free = TownChores.FreeCellsOf(carried) - LootRoom / 2;
        var spare = Math.Max(0, Math.Min(SpareHealing - carried.Count(i => i.IsHealingPotion), free));
        return (Math.Max(0, room), spare);
    }

    /// <summary>How many healing potions to carry in the inventory besides the belt.</summary>
    public const int SpareHealing = 6;

    /// <summary>
    /// How many mana potions a caster carries in the inventory besides the belt. (5 were drunk before the last of the
    /// three Ancients, who are whole again once she leaves for more.)
    /// </summary>
    public const int SpareMana = 14;

    /// <summary>The mana potions a caster carries besides the belt even when the inventory is short of loot room.</summary>
    public const int MinimumSpareMana = 4;

    /// <summary>A caster with gold for them short of mana potions (belt and inventory): a reason to shop.</summary>
    public static bool ManaMissing(Bot bot) =>
        bot.Player().Class is CharacterClass.Sorceress or CharacterClass.Necromancer or CharacterClass.Warlock && !bot.NoPotions
        // (The stash's gold too: what she carries is stashed after each visit, so a quick visit bought no mana, out of it
        // five times in 18 minutes of Baal's waves.)
        && bot.Reader.ReadInventory() is var inventory && Purse(bot) >= 500
        && bot.Reader.ReadInventory().Belt.Items.Count(i => i.IsManaPotion) + Carried(bot).Count(i => i.IsManaPotion) < SpareMana;

    /// <summary>Keys carried at least: below it a stack is bought (locked chests hold the better loot).</summary>
    public const int MinKeys = 6;

    /// <summary>
    /// The town's seller of keys (misc.txt's key row: Akara, Lysander, Hratli, Jamella, Malah). In Act 3 it is Hratli,
    /// not Ormus the potion seller.
    /// </summary>
    public static MonsterId KeyVendor(AreaId town) => TownNpcs.Of(town)?.Keys ?? PotionVendor(town);

    /// <summary>
    /// Keys from the town's key seller when fewer than <see cref="MinKeys"/> are carried and he is not the potion seller
    /// (Hratli in Act 3; elsewhere they are bought with the potions).
    /// </summary>
    public static void BuyKeysAtKeyVendor(Bot bot, GameUi ui)
    {
        var vendor = KeyVendor(bot.Town);
        if (bot.KeysCarried() >= MinKeys || vendor == PotionVendor(bot.Town) || Purse(bot) < 500)
            return;
        if (!OpenTrade(bot, vendor))
        {
            bot.Failure($"Could not open {vendor}'s shop for keys.");
            return;
        }

        Thread.Sleep(400);
        BuyKeys(bot, ui);
        bot.CloseDialog();
    }

    // A stack of keys when fewer than MinKeys are carried and the shop sells them.
    private static void BuyKeys(Bot bot, GameUi ui)
    {
        if (bot.KeysCarried() >= MinKeys)
            return;
        var before = bot.KeysCarried();
        if (Buy(bot, ui, ItemId.Key, 1) > 0)
            Bot.Log($"Keys: {before} -> {bot.KeysCarried()}.");
    }

    /// <summary>Gold kept back from potions for repairs.</summary>
    public const int RepairReserve = 3000;

    private static bool IsScroll(ItemId item) => item is ItemId.ScrollOfTownPortal or ItemId.ScrollOfIdentify;

    /// <summary>Inventory cells kept free of bought potions for loot.</summary>
    public const int LootRoom = 12;

    /// <summary>The rejuvenation potions to carry (no vendor sells them: made in the Horadric Cube).</summary>
    public const int Rejuvenations = 3;

    // Rejuvenations carried, in the belt and the inventory (full ones too).
    private static int RejuvenationsCarried(Bot bot)
    {
        var inventory = bot.Reader.ReadInventory();
        return inventory.Items.Count(i => i.Location == ItemLocation.Inventory && i.IsRejuvenationPotion)
            + inventory.Belt.Items.Count(i => i.IsRejuvenationPotion);
    }

    // A rejuvenation to make: the cube and a chipped or standard gem carried, fewer than Rejuvenations, room to work.
    // (Room is wanted only to buy the potions for it: the cube itself takes its seven inputs out of the inventory.)
    private static bool WantsCubeRejuvenation(Bot bot, bool toBuy = true) =>
        bot.HasItem(ItemId.HoradricCube) && RejuvenationsCarried(bot) < Rejuvenations
        && Carried(bot).Any(i => i.IsChippedGem || i.IsStandardGem) && (!toBuy || TownChores.FreeCellsOf(Carried(bot)) >= 2);

    /// <summary>
    /// Rejuvenation potions made in the Horadric Cube (cubemain.txt: 3 healing potions, any, and 3 mana potions, any,
    /// with a chipped gem: a rejuvenation; with a standard gem: a full one), the cheapest potions carried going in, while
    /// fewer than <see cref="Rejuvenations"/> are carried and the inputs are there.
    /// </summary>
    public static void CubeRejuvenations(Bot bot)
    {
        if (bot.NoPotions)
            return;
        if (!WantsCubeRejuvenation(bot, toBuy: false))
        {
            if (bot.HasItem(ItemId.HoradricCube) && RejuvenationsCarried(bot) < Rejuvenations)
                Bot.Log($"No rejuvenation from the cube: {RejuvenationsCarried(bot)} carried, no chipped or standard gem in the inventory.");
            return;
        }

        for (var made = 0; made < Rejuvenations && WantsCubeRejuvenation(bot, toBuy: false); made++)
        {
            var carried = Carried(bot);
            var healing = carried.Where(i => i.IsHealingPotion).OrderBy(i => i.Class).Take(CubeRecipes.RejuvenationHealingPotions).ToList();
            var mana = carried.Where(i => i.IsManaPotion).OrderBy(i => i.Class).Take(CubeRecipes.RejuvenationManaPotions).ToList();
            var gem = carried.FirstOrDefault(i => i.IsChippedGem) ?? carried.First(i => i.IsStandardGem);
            if (healing.Count < CubeRecipes.RejuvenationHealingPotions || mana.Count < CubeRecipes.RejuvenationManaPotions)
            {
                Bot.Log($"No rejuvenation from the cube: {healing.Count} healing and {mana.Count} mana potions in the inventory (3 of each wanted).");
                return;
            }

            // (The recipe from D2Dotnet.Data.CubeRecipes, stage 11: a chipped gem makes a rejuvenation, a standard one a full one.)
            var recipe = CubeRecipes.Rejuvenation(healing, mana, gem);
            var output = recipe.Output;
            var before = RejuvenationsCarried(bot);
            Bot.Log($"The Horadric Cube: {string.Join(", ", healing.Concat(mana).Select(i => i.Class))} and a {gem.Class} into a {output}.");
            try
            {
                HoradricCube.Transmute(bot, recipe.Inputs, output);
            }
            catch (Stuck stuck)
            {
                bot.Failure($"The rejuvenation from the cube failed: {stuck.Message}");
                return;
            }

            if (RejuvenationsCarried(bot) <= before)
            {
                bot.Failure("The cube made no rejuvenation potion.");
                return;
            }
        }
    }

    // Antidotes carried: 2, or 4 while a boss whose blows poison is still to be killed in this act.
    internal static int Antidotes(Bot bot) =>
        BossAhead(bot, QuestId.Act1SistersToTheSlaughter, bot.Town == AreaId.RogueEncampment)
        || BossAhead(bot, QuestId.Act2RadamentsLair, bot.Town == AreaId.LutGholein) ? 4 : 2;

    // Thawing potions carried: 3 while Duriel is still to be killed (Act 2), else none.
    // Only once Duriel is next (the Summoner done, the way to the tombs open): carried for all of Act 2 they took a belt
    // column and four cells, room was left for two mana potions, and the Summoner's tries ended at 0% mana three times.
    internal static int Thawings(Bot bot) => BossAhead(bot, QuestId.Act2TheSevenTombs, bot.Town == AreaId.LutGholein)
        && bot.Reader.ReadQuests().GetValueOrDefault(QuestId.Act2TheSummoner) is var summoner
        && summoner.IsGoalMet() ? 4 : 0;

    /// <summary>
    /// What each of the belt's four columns is for, by what lies ahead: healing in the first two, mana in the last one
    /// or two (a caster lives on it: two, the others one); a boss ahead whose blows poison (Andariel, Radament) gets the
    /// last column for antidotes, Duriel for thawing potions, so they are drunk with a key, not from the inventory.
    /// </summary>
    public static PotionType[] BeltLayout(Bot bot)
    {
        var caster = bot.Player().Class is CharacterClass.Sorceress or CharacterClass.Necromancer or CharacterClass.Warlock;
        PotionType? special = Thawings(bot) > 0 ? PotionType.Thawing : Antidotes(bot) > 2 ? PotionType.Antidote : null;
        return special is { } kind
            ? [PotionType.Healing, PotionType.Healing, PotionType.Mana, kind]
            : caster
                ? [PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Mana]
                : [PotionType.Healing, PotionType.Healing, PotionType.Healing, PotionType.Mana];
    }

    /// <summary>
    /// The bottom potion of a column holding <paramref name="type"/> beyond what the layout plans for it (healing potions
    /// picked up fill any empty column, the mana columns too, and the mana potions then stay in the inventory: none were
    /// bought, the inventory counted), the column with the fewest first; null when the kind has no more columns than
    /// planned. Drunk before the others, so the column empties for its own kind.
    /// </summary>
    public static Item? Surplus(Bot bot, Belt belt, PotionType type)
    {
        var columns = Enumerable.Range(0, 4)
            .Select(c => belt.Items.Where(i => i.Position.X % 4 == c).OrderBy(i => i.Position.X).ToList())
            .Where(column => column.Count > 0 && FitsColumn(column[0], type) && column[0].Position.X < 4)
            .ToList();
        return columns.Count > BeltLayout(bot).Count(t => t == type) ? columns.MinBy(column => column.Count)![0] : null;
    }

    /// <summary>True when the potion goes in a column of <paramref name="type"/> (rejuvenations count as healing).</summary>
    public static bool FitsColumn(Item potion, PotionType type) =>
        potion.IsPotionOf(type) || (type == PotionType.Healing && potion.IsRejuvenationPotion);

    private static bool BossAhead(Bot bot, QuestId quest, bool inItsAct) =>
        inItsAct && !bot.Reader.ReadQuests().GetValueOrDefault(quest).IsGoalMet();

    private static List<Item> Carried(Bot bot) => bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();

    /// <summary>True when a vendor's goods are in memory: the shop is open.</summary>
    public static bool IsOpen(Bot bot) => bot.Reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Vendor);

    /// <summary>
    /// Every tab of the open shop shown (a tab's goods are in memory only once it is shown); the goods of them all.
    /// </summary>
    public static List<Item> AllGoods(Bot bot, GameUi ui)
    {
        var seen = new Dictionary<UnitId, Item>();
        for (var tab = 0; tab < 4; tab++)
        {
            ui.ClickLeftPanel((TabX + TabWidth * tab + TabWidth / 2, TabY + TabHeight / 2));
            Thread.Sleep(350);
            foreach (var item in bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Vendor))
                seen[item.Id] = item;
        }

        return [.. seen.Values];
    }

    /// <summary>
    /// The shop of a potion seller opened for trade, not gamble: one showing no potions is Gamble (a menu with no Talk
    /// row: Jamella's reads Trade, Gamble, Cancel), closed, and the first row taken.
    /// </summary>
    public static bool OpenPotionShop(Bot bot, GameUi ui, MonsterId vendor)
    {
        if (!OpenTrade(bot, vendor))
            return false;
        Thread.Sleep(400);
        if (AllGoods(bot, ui).Any(g => g.IsPotion))
            return true;
        bot.CloseDialog();
        Thread.Sleep(300);
        return ChooseOptionByKeys(bot, vendor, () => IsOpen(bot), settle: 1.5, option: 0) && AllGoods(bot, ui).Any(g => g.IsPotion);
    }

    /// <summary>
    /// Finds where the NPC dialog's Trade is: opens Akara's dialog and clicks above her, higher each time, until the shop
    /// opens. The keyboard does not pick dialog options (Up, Down and Enter were tried). Prints what worked.
    /// </summary>
    public static void ProbeTrade(Bot bot)
    {
        try
        {
            if (bot.Player().Area != AreaId.RogueEncampment)
                bot.Retreat("Probing the shop.");
        }
        catch (Died died)
        {
            bot.Respawn(died);
            if (bot.Player().Area != AreaId.RogueEncampment)
                bot.Retreat("Probing the shop.");
        }
        // The dialog floats above the NPC: click straight above them, a little higher each time, until the shop's
        // items appear in memory (wrong options are harmless: Talk starts a speech, Cancel closes the dialog).
        for (var height = 70; height <= 330; height += 12)
        {
            if (!bot.OpenDialog(MonsterId.Akara))
                throw new BotStopped("Akara's dialog did not open.");
            Thread.Sleep(600);
            var akara = bot.Reader.ReadMonsters().First(m => m.Class == MonsterId.Akara);
            bot.Aim(bot.Player().Position, akara.Position, height);
            bot.Input.LeftClick();
            Thread.Sleep(900);
            var open = IsOpen(bot);
            Bot.Log($"{height} pixels above Akara's feet: shop {(open ? "open" : "closed")}, dialog {(bot.Reader.ReadMenus().NpcInteract ? "open" : "closed")}, shop flag {bot.Reader.ReadMenus().NpcShop}.");
            bot.CloseDialog();
            Thread.Sleep(600);
            if (open)
            {
                Bot.Log($"Trade is {height} pixels above Akara's feet (at a height of 720).");
                return;
            }
        }

        Bot.Log("No height above Akara opened the shop.");
    }
}
