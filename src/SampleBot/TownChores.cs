using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;

/// <summary>
/// What the bot does with items in town: stashes its gold, identifies with the Tome of Identify, wears upgrades, and
/// sells what it does not need (while total gold is below <see cref="ItemRules.SellingBelowGold"/>, or when the
/// inventory is nearly full). Every step is checked through memory.
/// </summary>
/// <remarks>
/// Positions from the HD layouts (reference pixels from the panel's corner): the inventory (playerinventory*layouthd,
/// a right panel) has a 10 by 4 grid from (93, 897) with 98-pixel cells, the gold button at (429, 1347), and slots
/// head (482, 185, 196x196), neck (718, 353, 98x98), torso (482, 428, 196x294), weapon (108, 232, 196x392), shield
/// (860, 232, 196x392), rings (344, 770) and (718, 770) (98x98), belt (483, 769, 196x98), feet (859, 672, 196x196),
/// gloves (107, 672, 196x196). A shop's goods (vendorpanellayouthd, a left panel) are from (91, 233).
/// </remarks>
internal sealed class TownChores(Bot bot, GameUi ui, ItemRules rules)
{
    private const int GridX = 93, GridY = 897, Cell = 98, Columns = 10, Rows = 4;

    // Potions kept in the inventory besides the belt; more are sold.
    private const int PotionReserve = 11;
    private static readonly (int X, int Y) GoldButton = (429 + 30, 1347 + 30);
    private static readonly (int X, int Y) ShopDropPoint = (91 + 5 * Cell, 233 + 4 * Cell);

    internal static readonly Dictionary<Slot, (int X, int Y, int Width, int Height)> SlotRects = new()
    {
        [Slot.Head] = (482, 185, 196, 196), [Slot.Neck] = (718, 353, 98, 98), [Slot.Torso] = (482, 428, 196, 294),
        [Slot.Weapon] = (108, 232, 196, 392), [Slot.Shield] = (860, 232, 196, 392), [Slot.Belt] = (483, 769, 196, 98),
        [Slot.Feet] = (859, 672, 196, 196), [Slot.Gloves] = (107, 672, 196, 196),
    };

    private static readonly (int X, int Y, int Width, int Height)[] RingRects = [(344, 770, 98, 98), (718, 770, 98, 98)];

    /// <summary>Everything, in order: identify, wear upgrades, sell, buy potions, potions from the inventory to the belt, the gold left to the stash.</summary>
    public void Run(bool quick = false)
    {
        if (bot.Player().Area != bot.Town)
            return;
        // Back from a hit-and-run fight (healed already): the belt refilled, potions bought only when it runs short.
        if (quick && !bot.Reader.ReadPlayers().Any(p => p.IsCorpse))
        {
            try
            {
                Bot.Log("A quick town visit: the belt refilled, then back to the fight.");
                // Something worn broken (the reason for the trip, often): repaired first. (Skipped, her boots stayed
                // broken through five trips back from Baal's waves, each leaving the fight for it, the last to her death.)
                if (Equipped().Any(i => i.IsBroken))
                {
                    Repair();
                    // Still broken (the smith would not: ethereal, or "Repair all: 0" for her chain boots at Larzuk): any
                    // other for the slot worn instead, a broken item scoring nothing.
                    if (Equipped().Any(i => i.IsBroken))
                        WearUpgrades();
                }
                InventoryPanel.RefillBelt(bot, ui);
                var belt = bot.Reader.ReadInventory().Belt;
                // (Or no mana potion in it: a belt full of healing potions bought none, out of mana again in Act 5.)
                if (belt.Items.Count < belt.Rows * 4 / 2 || Shop.ManaMissing(bot))
                {
                    // (Paid from the stash's gold too: no trip to the stash for it.)
                    Shop.BuyPotions(bot, ui);
                    InventoryPanel.RefillBelt(bot, ui);
                }
            }
            finally
            {
                bot.CloseDialog();
                ClosePanels();
                bot.ClearCursor();
            }

            return;
        }

        try
        {
            // Gold is stashed last: what selling brings in pays for the potions first.
            // Her corpse lying in town (a run stopped while she was dead: the next one played on naked) picked up first.
            if (bot.Reader.ReadPlayers().Any(p => p.IsCorpse))
            {
                Bot.Log("Her corpse lies in town: picking it up.");
                bot.PickUpCorpse();
            }

            // What she carries, for seeing why a shop sells her nothing (no room, a full belt...).
            {
                var carried = Carried();
                var belt = bot.Reader.ReadInventory().Belt;
                Bot.Log($"Carrying ({FreeCells()} cells free, a 2x4 block {(HasReserve(carried) ? "free" : "not free")}): "
                        + string.Join(", ", carried.GroupBy(i => $"{i.Quality} {i.Class}").Select(g => g.Count() > 1 ? $"{g.Count()} {g.Key}" : g.Key))
                        + $"; belt {belt.Items.Count}/{belt.Rows * 4}: {string.Join(", ", belt.Items.GroupBy(i => i.Class).Select(g => $"{g.Count()} {g.Key}"))}.");
            }

            using (Bot.Because("quest items left in the stash or cube, wanted carried"))
                bot.RecoverQuestItems();
            bot.Runewords.LogMakeable();
            using (Bot.Because("unidentified items: to see whether they are worth keeping"))
                Identify();
            // Unique and set items in the stash that are of use now, taken out to be worn.
            using (Bot.Because("stashed items that beat what she wears"))
                StashPanel.TakeUpgrades(bot);
            // (Khalim's Will still in hand once the orb is smashed: her own weapon back.)
            if (Act3.OrbSmashed(bot))
                Act3.WearOldWeapon(bot);
            // Repairs before anything that spends gold (a broken item does nothing worn).
            using (Bot.Because("worn items lose durability: repairs before gold goes elsewhere"))
                Repair();
            using (Bot.Because("carried items that beat what she wears"))
                WearUpgrades();
            // Set items that pay only together (Sigon's pieces with their set bonuses): worn as a group.
            if (WearSetGroup())
                WearUpgrades();
            using (Bot.Because("items that beat what the mercenary wears"))
                GearMercenary();
            // Surplus low runes, three into the next in the cube (they filled the stash), then the rest stashed.
            using (Bot.Because("surplus low runes: three into the next in the cube"))
                RuneUpgrades.Run(bot);
            // Unique and set items of no use now: into the stash, never sold.
            using (Bot.Because("unique and set items of no use now: kept in the stash"))
                StashPanel.StoreTreasures(bot);
            using (Bot.Because("belt rows wanted for healing potions"))
                FreeBeltForHealing();
            using (Bot.Because("worn items lose durability: repairs before gold goes elsewhere"))
                Repair();
            using (Bot.Because("a mercenary wanted at her side: hired again if he is gone"))
                HireMercenary();
            using (Bot.Because("the belt refilled with potions"))
                InventoryPanel.RefillBelt(bot, ui);
            // Key stacks put together before selling, so a small one picked up is not taken for a spare stack.
            using (Bot.Because("key stacks put together before selling"))
                MergeKeys();
            using (Bot.Because("loot of no use to her: sold for gold, room made"))
                Sell();
            bot.CloseDialog();
            using (Bot.Because("a mercenary wanted at her side: brought back with the sale's gold"))
                HireWithSaleGold();
            // Empty gear slots (a belt holds potions, gloves, boots and a helm defense): filled from the smith's goods.
            using (Bot.Because("empty gear slots: filled from the smith's goods"))
                if (BuyMissingGear())
                    WearUpgrades();
            // With gold to spare, the shops looked over now and then for something better to wear.
            using (Bot.Because("gold to spare: the shops looked over for something better to wear"))
                if (InspectShops())
                {
                    WearUpgrades();
                    GearMercenary();
                }

            // A base wanted for a runeword whose runes she has all of, and none here: every reached town's shops looked over
            // for it (every act's), now and then.
            using (Bot.Because("a runeword whose runes she has wants a base: every town's shops looked over"))
                if (HuntBases())
                {
                    WearUpgrades();
                    GearMercenary();
                }


            // Runewords her runes make in the bases carried (bought, or found), worn when they are upgrades.
            if (bot.Runewords.MakeAll())
            {
                WearUpgrades();
                GearMercenary();
            }
            Shop.BuyPotions(bot, ui);
            Shop.BuyKeysAtKeyVendor(bot, ui);
            // Items still unidentified (the tome was empty until the scrolls just bought): identified and sold now, not
            // carried until the inventory is full.
            if (Carried().Any(i => !i.IsIdentified && i.Quality is ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique))
            {
                Identify();
                Sell();
                bot.CloseDialog();
            }

            Shop.CubeRejuvenations(bot);
            InventoryPanel.RefillBelt(bot, ui);
            MergeKeys();
            PackInventory();
            KeepReserve();
            CorpseGuard.RememberGear(bot);
            StashGold();
        }
        finally
        {
            bot.CloseDialog();
            ClosePanels();
            bot.ClearCursor();
        }
    }

    /// <summary>
    /// The inventory packed for the most room: the items moved to the right, the biggest first, each to the rightmost
    /// (then lowest) place it fits, so the free cells make one block on the left (scattered cells hold no 2 by 4 item).
    /// Moves an item only when it goes further right; at most 24 moves.
    /// </summary>
    public void PackInventory()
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
                    var places = Enumerable.Range(0, Columns - width + 1).SelectMany(x => Enumerable.Range(0, Rows - height + 1).Select(y => (X: x, Y: y)))
                        .Where(p => FitsAt(others, p.X, p.Y, width, height))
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
                    OpenInventory();
                    opened = true;
                }

                int w = m.Item.Info?.InventoryWidth ?? 1, h = m.Item.Info?.InventoryHeight ?? 1;
                ui.ClickRightPanel(CentreOf(m.Item));
                if (!Wait(() => OnCursor()?.Id == m.Item.Id, 1.5))
                    break;
                ui.ClickRightPanel(InventoryPanel.CentreOfCells(m.To, w, h));
                if (!Wait(() => OnCursor() is null, 1.5))
                {
                    bot.ClearCursor();
                    break;
                }
            }

            if (opened)
                Bot.Log($"Inventory packed: {FreeCells()} cells free, a 2x4 block {(HasReserve(Carried()) ? "free" : "not free")}.");
        }
        finally
        {
            if (opened)
                ClosePanels();
        }
    }

    /// <summary>
    /// A short visit for a selling trip (no room left for loot): identified, sold, packed, the gold stashed; then back
    /// through the portal to the loot.
    /// </summary>
    public void SellingVisit()
    {
        try
        {
            Identify();
            Sell();
            bot.CloseDialog();
            MergeKeys();
            PackInventory();
            StashGold();
        }
        finally
        {
            bot.CloseDialog();
            ClosePanels();
            bot.ClearCursor();
        }
    }

    /// <summary>
    /// Key stacks put together (three stacks of a few keys took three cells): the smallest stack dropped on another,
    /// which the game merges up to 12, while that saves a cell.
    /// </summary>
    public void MergeKeys()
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
                    OpenInventory();
                    opened = true;
                }

                ui.ClickRightPanel(CentreOf(from));
                if (!Wait(() => OnCursor()?.Id == from.Id, 1.5))
                {
                    bot.Failure($"Keys: could not pick up the stack at {from.Position} (on the cursor: {OnCursor()?.Class.ToString() ?? "nothing"}).");
                    bot.ClearCursor();
                    break;
                }

                ui.ClickRightPanel(CentreOf(onto));
                Wait(() => OnCursor() is null, 1.5);
                if (OnCursor() is not null)
                {
                    // (The other stack full after all: the rest back where it was.)
                    ui.ClickRightPanel(CentreOf(from));
                    Wait(() => OnCursor() is null, 1.5);
                    bot.ClearCursor();
                    break;
                }

                Bot.Log($"Keys: {Count(from)} put onto a stack of {Count(onto)}.");
            }
        }
        finally
        {
            if (opened)
                ClosePanels();
        }
    }

    // True when an item of the size fits with its top-left cell at (x, y) among the items.
    private static bool FitsAt(IReadOnlyList<Item> items, int x, int y, int width, int height)
    {
        var used = Used(items);
        for (var dx = 0; dx < width; dx++)
        {
            for (var dy = 0; dy < height; dy++)
            {
                if (used[x + dx, y + dy])
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The free block for a really big item made again before leaving town (a big item picked up into it, potions bought
    /// round it): the cheapest carried items given up (see <see cref="Bot.MakeRoomFor"/>).
    /// </summary>
    public void KeepReserve()
    {
        if (HasReserve(Carried()))
            return;
        Bot.Log($"No free {ReserveWidth}x{ReserveHeight} block for a big item: making room.");
        bot.ClosePanels();
        // (Not the potions just bought: two greater mana potions were bought and dropped again at once, and she ran
        // dry in the desert.)
        bot.MakeRoomFor(ReserveWidth, ReserveHeight, keepPotions: true);
        if (!HasReserve(Carried()))
            Bot.Log($"Still no free {ReserveWidth}x{ReserveHeight} block (only kept items left).");
    }

    // ---- The inventory ----

    private IReadOnlyList<Item> Carried() => bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();

    private IReadOnlyList<Item> Equipped() => bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped).ToList();

    /// <summary>The free cells of the 10 by 4 inventory.</summary>
    public int FreeCells() => Columns * Rows - Used(Carried()).Cast<bool>().Count(u => u);

    /// <summary>The free cells of the 10 by 4 inventory with these items carried.</summary>
    public static int FreeCellsOf(IReadOnlyList<Item> carried) => Columns * Rows - Used(carried).Cast<bool>().Count(u => u);

    /// <summary>The block kept free in the inventory for a really big item (a two-handed weapon or a body armour is 2 by 4 or 2 by 3).</summary>
    public const int ReserveWidth = 2, ReserveHeight = 4;

    /// <summary>True when the inventory has the free <see cref="ReserveWidth"/> by <see cref="ReserveHeight"/> block.</summary>
    public static bool HasReserve(IReadOnlyList<Item> carried) => Fits(carried, ReserveWidth, ReserveHeight);

    /// <summary>
    /// True when an item of the size fits somewhere among the carried items and leaves the free block for a really big
    /// item (<see cref="ReserveWidth"/> by <see cref="ReserveHeight"/>).
    /// </summary>
    public static bool FitsKeepingReserve(IReadOnlyList<Item> carried, int width, int height)
    {
        var used = Used(carried);
        foreach (var (x, y) in Places(used, width, height))
        {
            Mark(used, x, y, width, height, true);
            var reserve = Places(used, ReserveWidth, ReserveHeight).Any();
            Mark(used, x, y, width, height, false);
            if (reserve)
                return true;
        }

        return false;
    }

    private static void Mark(bool[,] used, int x, int y, int width, int height, bool value)
    {
        for (var dx = 0; dx < width; dx++)
        {
            for (var dy = 0; dy < height; dy++)
                used[x + dx, y + dy] = value;
        }
    }

    private static IEnumerable<(int X, int Y)> Places(bool[,] used, int width, int height)
    {
        for (var x = 0; x + width <= Columns; x++)
        {
            for (var y = 0; y + height <= Rows; y++)
            {
                var free = true;
                for (var dx = 0; dx < width && free; dx++)
                {
                    for (var dy = 0; dy < height && free; dy++)
                        free = !used[x + dx, y + dy];
                }

                if (free)
                    yield return (x, y);
            }
        }
    }

    /// <summary>True when an item of the size fits somewhere among the carried items.</summary>
    public static bool Fits(IReadOnlyList<Item> carried, int width, int height)
    {
        var used = Used(carried);
        for (var x = 0; x + width <= Columns; x++)
        {
            for (var y = 0; y + height <= Rows; y++)
            {
                var free = true;
                for (var dx = 0; dx < width && free; dx++)
                {
                    for (var dy = 0; dy < height && free; dy++)
                        free = !used[x + dx, y + dy];
                }

                if (free)
                    return true;
            }
        }

        return false;
    }

    private static bool[,] Used(IReadOnlyList<Item> carried)
    {
        var used = new bool[Columns, Rows];
        foreach (var item in carried.Where(i => i.Location == ItemLocation.Inventory))
        {
            for (var dx = 0; dx < (item.Info?.InventoryWidth ?? 1); dx++)
            {
                for (var dy = 0; dy < (item.Info?.InventoryHeight ?? 1); dy++)
                {
                    int x = item.Position.X + dx, y = item.Position.Y + dy;
                    if (x is >= 0 and < Columns && y is >= 0 and < Rows)
                        used[x, y] = true;
                }
            }
        }

        return used;
    }

    private static (int X, int Y) CentreOf(Item item) => InventoryPanel.CentreOf(item);

    private void OpenInventory() => InventoryPanel.Open(bot);

    // Never closed with an item on the cursor (a Crown the mercenary would not wear stayed on it when its cell had
    // been taken): it goes into the inventory first.
    private void ClosePanels()
    {
        StowCursorItem();
        bot.ClosePanels();
    }

    /// <summary>
    /// Puts the item on the cursor (if any) into the inventory: into the first free place it fits, with the inventory
    /// open; where none is free, dropped on the ground rather than left on the cursor. True when the cursor is empty.
    /// </summary>
    public bool StowCursorItem()
    {
        if (OnCursor() is not { } held)
            return true;
        OpenInventory();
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
    private static (int X, int Y)? FreeSpot(IReadOnlyList<Item> carried, int width, int height)
    {
        for (var x = 0; x + width <= Columns; x++)
        {
            for (var y = 0; y + height <= Rows; y++)
            {
                if (FitsAt(carried, x, y, width, height))
                    return (x, y);
            }
        }

        return null;
    }

    private Item? OnCursor() => bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor);

    // ---- Gold ----

    /// <summary>Puts the carried gold in the stash: opens the stash, clicks the inventory's gold button, and confirms with Enter.</summary>
    /// <summary>
    /// Gold kept carried for the town's purchases (potions about 100 each, repairs, the reserve): a visit then needs no
    /// trip to the stash to pay, and a death costs a share of this, not of all of it.
    /// </summary>
    public const int CarryFloat = 12_000;

    /// <summary>
    /// At the stash (only on a visit that goes there anyway): what she carries over <see cref="CarryFloat"/> into it, or
    /// what she lacks of it taken out.
    /// </summary>
    public void StashGold()
    {
        var purse = bot.Reader.ReadInventory();
        if (purse.Gold < CarryFloat && purse.StashGold.Sum() > 0)
        {
            WithdrawGold(Math.Min(CarryFloat - purse.Gold, purse.StashGold.Sum()));
            return;
        }

        if (purse.Gold <= CarryFloat)
            return;
        var deposit = purse.Gold - CarryFloat;
        if (!bot.UseObject(ObjectId.Bank, until: () => bot.Reader.ReadMenus().Stash))
        {
            bot.Failure("Could not open the stash.");
            return;
        }

        Thread.Sleep(400);
        // (The game opens the stash on the tab last shown: the gold is on the personal one.)
        StashPanel.ShowTab(bot, StashPanel.PersonalTab);
        OpenInventory();
        var gold = bot.Reader.ReadInventory().Gold;
        ui.ClickRightPanel(GoldButton);
        Thread.Sleep(500);
        // (The dialog offers all of it: the amount typed over it.)
        for (var i = 0; i < 8; i++)
            bot.Input.PressKey(Native.VkBack);
        bot.Input.TypeText(deposit.ToString());
        Thread.Sleep(200);
        bot.Input.PressKey(Native.VkReturn);
        if (Wait(() => bot.Reader.ReadInventory().Gold < gold, 2))
            Bot.Log($"Stashed {gold - bot.Reader.ReadInventory().Gold} gold (stash: {bot.Reader.ReadInventory().StashGold.Sum()}).");
        else
            bot.Failure("Could not stash the gold.");
        ClosePanels();
    }

    // The stash panel's (bankexpansionlayouthd, a left panel) gold withdraw button.
    private static readonly (int X, int Y) WithdrawButton = (424 + 30, 1356 + 30);

    /// <summary>
    /// Takes gold out of the stash when potions, tomes or a repair are needed and little is carried: the withdraw button offers all of
    /// it (as much as can be carried), confirmed with Enter. The rest goes back with <see cref="StashGold"/>.
    /// </summary>
    // The slots worth filling from a shop when empty.
    private static readonly Slot[] ShopSlots = [Slot.Belt, Slot.Gloves, Slot.Feet, Slot.Head];

    /// <summary>
    /// An empty belt, gloves, boots or helm slot: the best item for it she can wear bought from the town's smith (gold
    /// out of the stash for it if need be). She lost hers with a corpse, and with no belt only four potions fit in it.
    /// True when something was bought.
    /// </summary>
    public bool BuyMissingGear()
    {
        var player = bot.Player();
        var empty = ShopSlots.Where(s => !Equipped().Any(e => rules.SlotOf(e) == s)
            && !Carried().Any(c => rules.SlotOf(c) == s && rules.CanWear(player, c))).ToList();
        if (empty.Count == 0)
            return false;
        if (bot.Reader.ReadInventory().Gold < 5000)
            WithdrawGold();
        var smith = Smith();
        if (!Shop.OpenTrade(bot, smith))
        {
            bot.Failure($"Could not open {smith}'s shop to buy gear.");
            return false;
        }

        var bought = false;
        try
        {
            Thread.Sleep(400);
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

                bought |= Shop.BuyThis(bot, ui, best);
            }
        }
        finally
        {
            bot.CloseDialog();
        }

        if (bought)
            bot.Proof("gear bought");
        return bought;
    }

    private static uint? _shopsLookedOverIn;

    /// <summary>
    /// With 10,000 gold or more (at most every ten minutes): the smith's and the potion seller's goods (staves, wands
    /// and orbs are the potion seller's) looked over for what she or the mercenary would wear instead of theirs, clearly
    /// better (a score 5 higher); the best for each slot bought while the repair reserve stays. True when bought.
    /// </summary>
    /// <summary>The gold (carried and stashed) from which the shops are looked over for upgrades.</summary>
    public const int InspectFromGold = 10_000;

    public bool InspectShops(bool now = false)
    {
        var inventory = bot.Reader.ReadInventory();
        // (Its own mark, 10,000: gold farming stops at 5,000 now, and shopping from there spent it all.)
        // Once a game, at its start (the shops' goods are new each game), in this town only: a look over every shop
        // takes a minute or more.
        if ((!now && _shopsLookedOverIn == bot.Act.Seed) || inventory.Gold + inventory.StashGold.Sum() < InspectFromGold)
            return false;
        _shopsLookedOverIn = bot.Act.Seed;
        // The visit's budget counted, not carried: the game pays from the stash too, so no trips there to carry only the
        // budget (four a visit, 25 s each); buying stops once it is spent. (Unbounded, a magic Gothic Plate for the
        // mercenary took 106,496 of 157,000, and he died the same hour.)
        var purseBefore = Shop.Purse(bot);
        var budget = ShopBudget(purseBefore);
        bool BudgetLeft() => purseBefore - Shop.Purse(bot) < budget;
        Bot.Log($"Looking over the shops with {budget:N0} gold to spend (of {purseBefore:N0}).");
        var bought = false;
        foreach (var vendor in GearVendors())
        {
            var open = vendor == Shop.PotionVendor(bot.Town) ? Shop.OpenPotionShop(bot, ui, vendor) : Shop.OpenTrade(bot, vendor);
            if (!open)
                continue;
            try
            {
                Thread.Sleep(400);
                var goods = Shop.AllGoods(bot, ui);
                var player = bot.Player();
                var equipped = Equipped();
                var mercenary = bot.Reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0);
                var wears = bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Mercenary).ToList();
                // What the worn set gains with it (resistances counted up to the cap over the whole set, skills only the
                // build's), clearly: 8 or more, about 8 life's worth. The best for each slot.
                var forHer = goods.Where(g => rules.IsUpgrade(g, player, equipped, margin: ShopGain))
                    .GroupBy(g => rules.SlotOf(g)).Select(s => s.MaxBy(g => rules.Gain(g, player, equipped) ?? 0)!)
                    .OrderByDescending(g => rules.Gain(g, player, equipped) ?? 0).ToList();
                // (The mercenary's too only clearly better, 5 more than his: a bardiche and a spetum took turns, one bought
                // at each visit, 11,500 gold in 40 minutes.)
                double HisWorn(Slot slot) => wears.Where(w => mercenary is not null && rules.MercenarySlotOf(w, mercenary.Class) == slot)
                    .Select(w => rules.MercenaryScore(w) ?? 0).DefaultIfEmpty(0).Min();
                var forMercenary = mercenary is null
                    ? []
                    : goods.Where(g => rules.IsMercenaryUpgrade(g, mercenary, wears)
                                       && !_refusedKinds.Contains((g.Class, mercenary.GetStat(StatId.Level) ?? 0))
                                       && (rules.MercenaryScore(g) ?? 0) >= HisWorn(rules.MercenarySlotOf(g, mercenary.Class)) + 5)
                        .GroupBy(g => rules.MercenarySlotOf(g, mercenary.Class)).Select(s => s.MaxBy(g => rules.MercenaryScore(g) ?? 0)!);
                // A base for the best runeword her runes make, unless one as good is carried already.
                var carriedPlan = bot.Runewords.BestFor(Carried().Where(i => i.Quality is ItemQuality.Normal or ItemQuality.Superior && !i.IsRuneword && Runewords.Sockets(i) is > 0))
                    .Max(p => (double?)p.Gain) ?? 0;
                var basePlan = bot.Runewords.BestFor(goods.Where(g => g.Quality is ItemQuality.Normal or ItemQuality.Superior && Runewords.Sockets(g) is > 0))
                    .Where(p => p.Gain >= ShopGain && p.Gain > carriedPlan + 1).MaxBy(p => p.Gain);
                if (basePlan is not null)
                {
                    Runewords.RememberSockets(basePlan.Base);
                    if (BudgetLeft() && Shop.Purse(bot) >= Shop.RepairReserve * 2
                        && Fits(Carried(), basePlan.Base.Info?.InventoryWidth ?? 1, basePlan.Base.Info?.InventoryHeight ?? 1)
                        && Shop.BuyThis(bot, ui, basePlan.Base))
                    {
                        bought = true;
                        Bot.Log($"From {vendor}'s shop: a base for {basePlan}.");
                    }
                }

                foreach (var item in forHer.Concat(forMercenary).DistinctBy(i => i.Id))
                {
                    if (!BudgetLeft() || Shop.Purse(bot) < Shop.RepairReserve * 2
                        || !Fits(Carried(), item.Info?.InventoryWidth ?? 1, item.Info?.InventoryHeight ?? 1))
                        break;
                    if (Shop.BuyThis(bot, ui, item))
                    {
                        bought = true;
                        Bot.Log(forHer.Contains(item)
                            ? $"From {vendor}'s shop: {item.Quality} {item.Class} for her (the set {rules.Gain(item, player, equipped):+0;-0} with it: {Describe(item)})."
                            : $"From {vendor}'s shop: {item.Quality} {item.Class} for the mercenary (score {rules.MercenaryScore(item):F0}: {Describe(item)}).");
                    }
                }
            }
            finally
            {
                bot.CloseDialog();
            }
        }

        if (bought)
            bot.Proof("bought from the shops");

        return bought;
    }

    /// <summary>What a look over the shops may spend: 15% of all her gold, at most 25,000.</summary>
    public static int ShopBudget(int totalGold) => Math.Min(25_000, totalGold * 15 / 100);

    /// <summary>What the worn set must gain from an item bought (about this much life's worth).</summary>
    public const double ShopGain = 8;

    // The town's vendors of weapons and armour: the smith, the potion seller (staves, wands and orbs: Akara, Ormus,
    // Jamella), Drognan (Lut Gholein's staves and orbs), and the gamblers' shops of plain gear (Elzix, Asheara, Anya).
    private static DateTime _nextBaseHunt = DateTime.MinValue;

    /// <summary>
    /// The runeword bases worth having (see <see cref="Runewords.Wanted"/>: clearly better than what she or the mercenary
    /// wears, and than the best base carried) looked for in the shops of every other town she has reached, by waypoint,
    /// at most every 30 minutes; then back to this town. True when something was bought.
    /// </summary>
    private bool HuntBases()
    {
        var inventory = bot.Reader.ReadInventory();
        if (DateTime.UtcNow < _nextBaseHunt || inventory.Gold + inventory.StashGold.Sum() < InspectFromGold)
            return false;
        _nextBaseHunt = DateTime.UtcNow.AddMinutes(30);
        var weighing = System.Diagnostics.Stopwatch.StartNew();
        var carriedBest = bot.Runewords.BestFor(Carried().Where(i => i.Quality is ItemQuality.Normal or ItemQuality.Superior && !i.IsRuneword && Runewords.Sockets(i) is > 0))
            .Max(p => (double?)p.Gain) ?? 0;
        var worth = bot.Runewords.Wanted().Where(p => p.Gain >= ShopGain && p.Gain > carriedBest + 1).ToList();
        if (worth.Count == 0)
            return false;
        Bot.Log($"Runeword bases wanted (weighed in {weighing.ElapsedMilliseconds} ms): {string.Join("; ", worth.Take(5))}. Looking in every town's shops.");
        var home = bot.Town;
        var bought = false;
        AreaId[] towns = [AreaId.RogueEncampment, AreaId.LutGholein, AreaId.KurastDocks, AreaId.PandemoniumFortress, AreaId.Harrogath];
        foreach (var town in towns.Where(t => t != home && bot.Data.Levels.Find(t)?.Act is { } act && bot.HasBeenInAct(act)))
        {
            bot.TravelTo(town);
            bought |= InspectShops(now: true);
        }

        if (bot.Town != home)
            bot.TravelTo(home);
        return bought;
    }

    private IEnumerable<MonsterId> GearVendors() => GearVendorsIn(bot.Town);

    // A forwarder to TownNpcs (out of town, as the old switch's default: the smith and the potion seller).
    private static IEnumerable<MonsterId> GearVendorsIn(AreaId town) =>
        TownNpcs.Of(town)?.GearShops ?? new[] { SmithIn(town), Shop.PotionVendor(town) }.Distinct();

    // An item's stats in a line, for the log.
    private static string Describe(Item item) =>
        string.Join(", ", item.Stats.Where(s => s.Id is not (StatId.Durability or StatId.MaxDurability or StatId.Quantity))
            .Select(s => s.Layer == 0 ? $"{s.Id}={s.Value}" : $"{s.Id}[{s.Layer}]={s.Value}"));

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
    public void WithdrawGold(int? amount = null)
    {
        if (bot.Reader.ReadInventory().StashGold.Sum() <= 0 || !bot.UseObject(ObjectId.Bank, until: () => bot.Reader.ReadMenus().Stash))
            return;
        Thread.Sleep(400);
        // (The game opens the stash on the tab last shown: the gold is on the personal one.)
        StashPanel.ShowTab(bot, StashPanel.PersonalTab);
        var gold = bot.Reader.ReadInventory().Gold;
        ui.ClickLeftPanel(WithdrawButton);
        Thread.Sleep(500);
        if (amount is { } wanted)
        {
            for (var i = 0; i < 8; i++)
                bot.Input.PressKey(Native.VkBack);
            bot.Input.TypeText(wanted.ToString());
            Thread.Sleep(200);
        }

        bot.Input.PressKey(Native.VkReturn);
        if (Wait(() => bot.Reader.ReadInventory().Gold > gold, 2))
            Bot.Log($"Took {bot.Reader.ReadInventory().Gold - gold} gold out of the stash{(amount is { } asked ? $" (asked for {asked})" : "")}.");
        ClosePanels();
    }

    public void WithdrawForPotions()
    {
        if (bot.NoPotions)
            return;
        var inventory = bot.Reader.ReadInventory();
        var (room, spare) = Shop.PotionsWanted(bot);
        var tomes = !bot.HasItem(ItemId.TomeOfIdentify) || !bot.HasItem(ItemId.TomeOfTownPortal);
        // What it may cost: potions about 100 each, a tome 500, repairs a few thousand.
        // (Mana potions missing count too, and the shop keeps the repair reserve unspent: with 1,595 carried, none was
        // taken out and none bought, Shop.Buy stopping under the reserve; out of mana again at Baal's waves.)
        var mana = Shop.ManaMissing(bot) ? Shop.SpareMana * 300 : 0;
        var needed = (room + spare) * 100 + mana + (tomes ? 500 : 0) + (LowestDurability() < 0.5 ? 3000 : 0);
        if (needed > 0)
            needed += Shop.RepairReserve;
        if (needed <= 0 || inventory.Gold >= needed || inventory.StashGold.Sum() <= 0)
            return;
        if (!bot.UseObject(ObjectId.Bank, until: () => bot.Reader.ReadMenus().Stash))
        {
            bot.Failure("Could not open the stash to take gold out.");
            return;
        }

        Thread.Sleep(400);
        // (The game opens the stash on the tab last shown: the gold is on the personal one.)
        StashPanel.ShowTab(bot, StashPanel.PersonalTab);
        var gold = inventory.Gold;
        ui.ClickLeftPanel(WithdrawButton);
        Thread.Sleep(500);
        bot.Input.PressKey(Native.VkReturn);
        if (Wait(() => bot.Reader.ReadInventory().Gold > gold, 2))
            Bot.Log($"Took {bot.Reader.ReadInventory().Gold - gold} gold out of the stash for potions.");
        else
            bot.Failure("Could not take gold out of the stash.");
        ClosePanels();
    }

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
            Thread.Sleep(700);
        }
    }

    // ---- Identifying ----

    /// <summary>Identifies the carried magic items with the Tome of Identify: right click on the tome, left click on the item.</summary>
    // Deckard Cain, one in each act's town once he is freed.
    // (A forwarder to TownNpcs.)
    private static readonly HashSet<MonsterId> Cains = [.. TownNpcs.DeckardCains];

    // The town's Cain: in every act's town, in the Rogue Encampment once he is freed from Tristram.
    private static MonsterId? CainOf(Bot bot) =>
        CainIn(bot.Town, bot.Town == AreaId.RogueEncampment && bot.Reader.ReadQuests().GetValueOrDefault(QuestId.Act1TheSearchForCain).IsCompleted());

    // A forwarder to TownNpcs: the town's Cain, but none in the Rogue Encampment until he is freed.
    private static MonsterId? CainIn(AreaId town, bool cainFreed) =>
        town == AreaId.RogueEncampment && !cainFreed ? null : TownNpcs.Of(town)?.Cain;

    public void Identify()
    {
        var unknown = Carried().Where(i => !i.IsIdentified && i.Quality is ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique).ToList();
        if (unknown.Count == 0)
            return;

        // Deckard Cain in town identifies everything at once, for nothing: his menu's second row (Talk, Identify Items).
        // The tome only when he is not there (Act 1 before he is freed).
        // (Out of sight too: the dialog walks to where the town's map places him, as for the vendors.)
        if ((bot.Reader.ReadMonsters().FirstOrDefault(m => Cains.Contains(m.Class))?.Class ?? CainOf(bot)) is { } cain)
        {
            bool AllKnown() => Carried().All(i => !unknown.Any(u => u.Id == i.Id) || i.IsIdentified);
            Shop.ChooseOptionByKeys(bot, cain, AllKnown, settle: 2, option: 1);
            bot.CloseDialog();
            if (AllKnown())
            {
                Bot.Log($"Identified {unknown.Count} items at Deckard Cain: {string.Join(", ", unknown.Select(i => $"{i.Quality} {i.Class}"))}.");
                return;
            }

            bot.Failure("Deckard Cain did not identify the items: the tome instead.");
            unknown = Carried().Where(i => !i.IsIdentified && i.Quality is ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique).ToList();
        }

        OpenInventory();
        foreach (var item in unknown)
        {
            // The tome, else a scroll.
            // (An empty tome identifies nothing: a loose scroll then, else nothing.)
            var tome = Carried().FirstOrDefault(i => i.Class == ItemId.TomeOfIdentify && (i.GetStat(StatId.Quantity) ?? 0) > 0)
                       ?? Carried().FirstOrDefault(i => i.Class == ItemId.ScrollOfIdentify);
            if (tome is null)
            {
                Bot.Log("Nothing to identify with (no Tome or Scroll of Identify).");
                return;
            }

            ui.ClickRightPanel(CentreOf(tome), right: true);
            Thread.Sleep(300);
            ui.ClickRightPanel(CentreOf(item));
            if (Wait(() => Carried().FirstOrDefault(i => i.Id == item.Id) is { IsIdentified: true }, 2))
            {
                Bot.Log($"Identified {item.Quality} {item.Class}.");
                continue;
            }

            // The click picked the item up instead (identifying had not started): put it back.
            bot.Failure($"Could not identify {item.Class}.");
            if (OnCursor()?.Id == item.Id)
            {
                ui.ClickRightPanel(CentreOf(item));
                Wait(() => OnCursor() is null, 2);
            }

            return;
        }
    }

    // ---- Wearing ----

    /// <summary>Wears the carried items that score better than what is worn: picks the item up, clicks its slot, and puts what comes off back in the inventory.</summary>
    public void WearUpgrades()
    {
        for (var round = 0; round < 6; round++)
        {
            var player = bot.Player();
            var equipped = Equipped();
            var upgrade = Carried().Where(i => rules.IsUpgrade(i, player, equipped)).MaxBy(i => rules.Gain(i, player, equipped));
            if (upgrade is null)
                return;
            if (!Wear(upgrade))
                return;
        }
    }

    /// <summary>
    /// Set items worth wearing together (their bonuses), though no one of them is alone: taken from the stash and worn,
    /// all of the group. True when the group is worn.
    /// </summary>
    public bool WearSetGroup()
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
        if (stashed.Count > 0 && !StashPanel.Take(bot, stashed, "to wear with the rest of its set"))
            return false;
        foreach (var piece in group)
        {
            if (Carried().FirstOrDefault(i => i.Id == piece.Id) is not { } carried || !Wear(carried))
                return false;
        }

        bot.Proof("set items worn together");
        return true;
    }

    /// <summary>Wears the carried item: picks it up, clicks its slot, and puts what comes off back where it was. True when worn.</summary>
    private bool Wear(Item upgrade)
    {
        {
            var player = bot.Player();
            var equipped = Equipped();
            var slot = rules.SlotOf(upgrade);
            var replaced = rules.Replaces(upgrade, player, equipped);
            var rect = slot == Slot.Ring ? RingRects[RingIndex(replaced, equipped)] : SlotRects[slot];
            OpenInventory();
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
                StowCursorItem();
                return false;
            }

            // What came off is on the cursor: back into the inventory, where the upgrade was.
            Thread.Sleep(200);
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

    // The mercenary's panel (hirelinginventorypanelhd.json, a left panel): its slots for the head, the torso, the weapon
    // hand and the shield hand.
    private static readonly Dictionary<Slot, (int X, int Y, int Width, int Height)> MercenarySlotRects = new()
    {
        [Slot.Head] = (481, 193, 196, 196), [Slot.Torso] = (481, 433, 196, 294),
        [Slot.Weapon] = (108, 336, 196, 392), [Slot.Shield] = (861, 336, 196, 392),
    };

    /// <summary>
    /// Gives the mercenary the carried items it would do better with than with its own (a polearm, a helm, armour no use
    /// to the player): the mercenary's panel and the inventory open, the item picked up and dropped on its slot; what
    /// it wore comes back to the cursor and goes where the item was (sold later).
    /// </summary>
    // Items the mercenary would not wear (its affixes ask a higher level than the base item's), and the kinds of them at
    // his level: not offered again, nor bought for him.
    private static readonly HashSet<UnitId> _refusedByMercenary = [];
    private static readonly HashSet<(ItemId, int)> _refusedKinds = [];

    public void GearMercenary()
    {
        for (var round = 0; round < 4; round++)
        {
            if (bot.Reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0) is not { } mercenary)
                return;
            var inventory = bot.Reader.ReadInventory();
            var wears = inventory.Items.Where(i => i.Location == ItemLocation.Mercenary).ToList();
            var player = bot.Player();
            var equipped = Equipped();
            var upgrade = Carried()
                .Where(i => rules.IsMercenaryUpgrade(i, mercenary, wears) && !rules.IsUpgrade(i, player, equipped) && !_refusedByMercenary.Contains(i.Id))
                .MaxBy(i => rules.MercenaryScore(i) ?? 0);
            if (upgrade is null)
                return;

            var slot = rules.MercenarySlotOf(upgrade, mercenary.Class);
            var rect = MercenarySlotRects[slot];
            bot.ClosePanels();
            bot.Press(bot.Keys.MercenaryScreen);
            Wait(() => bot.Reader.IsWidgetShown("HirelingInventoryPanel"), 2);
            OpenInventory();
            ui.ClickRightPanel(CentreOf(upgrade));
            if (!Wait(() => OnCursor()?.Id == upgrade.Id, 2))
            {
                bot.Failure($"Could not pick up {upgrade.Class} for the mercenary.");
                return;
            }

            ui.ClickLeftPanel((rect.X + rect.Width / 2, rect.Y + rect.Height / 2));
            if (!Wait(() => bot.Reader.ReadInventory().Items.Any(i => i.Id == upgrade.Id && i.Location == ItemLocation.Mercenary), 2))
            {
                // (A magic item's affixes raise its level requirement past the base item's, which is all that is read:
                // not offered to him again.)
                bot.Failure($"The mercenary would not wear {upgrade.Class}; putting it back.");
                _refusedByMercenary.Add(upgrade.Id);
                _refusedKinds.Add((upgrade.Class, mercenary.GetStat(StatId.Level) ?? 0));
                StowCursorItem();
                ClosePanels();
                return;
            }

            Thread.Sleep(200);
            if (OnCursor() is { } off)
            {
                ui.ClickRightPanel(CentreOf(upgrade));
                Wait(() => OnCursor() is null, 2);
                Bot.Log($"The mercenary wears {upgrade.Quality} {upgrade.Class} instead of {off.Class}.");
            }
            else
            {
                Bot.Log($"The mercenary wears {upgrade.Quality} {upgrade.Class}.");
            }

            bot.Proof($"the mercenary wears {upgrade.Class}");
            ClosePanels();
        }
    }

    // Which ring slot holds the ring to replace: 0 (right hand) or 1 (left hand). The equipped item's position is taken
    // as its body location (7 for the left hand), else the first slot.
    private static int RingIndex(Item? replaced, IReadOnlyList<Item> equipped) =>
        replaced is null ? (equipped.Count(e => e.Info?.Type == "ring") == 0 ? 0 : 1) : replaced.Position.X == 7 ? 1 : 0;

    // ---- Repairing ----

    // The shop's (vendorpanellayouthd, a left panel) repair-all button (button_repair_all; button_repair at x 169 repairs one item at a time).
    private static readonly (int X, int Y) RepairButton = (877 + 40, 1277 + 40);

    /// <summary>The worn items' lowest durability, as a share of their maximum (1 when nothing wears out).</summary>
    public double LowestDurability() => bot.LowestDurability();

    /// <summary>Repairs everything at the town's smith (Charsi, Fara, Hratli, Halbu, Larzuk) once something worn is below half its durability.</summary>
    private static DateTime _noRepairUntil = DateTime.MinValue;

    /// <summary>
    /// The gold she had (carried and stashed) when the smith last did not repair (-1 after a repair): a trip to town for
    /// repairs with no more than that fails the same way (run2488: "Repair all equipment: 2030" with 1,809 gold, and a
    /// trip out of the Pit for it twice in three minutes while gold farming).
    /// </summary>
    public static int RepairFailedWithGold { get; private set; } = -1;

    public void Repair()
    {
        var lowest = LowestDurability();
        var broken = Equipped().Any(i => i.IsBroken);
        var gold = bot.Reader.ReadInventory().Gold + bot.Reader.ReadInventory().StashGold.Sum();
        // (Not again with no more gold than when the smith last did not: the second try of a visit failed the same way.)
        if (lowest >= 0.5 || gold < 100 || (DateTime.UtcNow < _noRepairUntil && !broken) || gold <= RepairFailedWithGold)
            return;
        // The gold for it (a broken shield went unrepaired for want of it: "You do not have enough gold for that").
        if (bot.Reader.ReadInventory().Gold < Shop.RepairReserve)
            WithdrawGold();
        var smith = Smith();
        if (!Shop.OpenTrade(bot, smith))
        {
            bot.Failure($"Could not open {smith}'s shop to repair.");
            return;
        }

        Thread.Sleep(400);
        Bot.Log("Durability: " + string.Join(", ", Equipped().Select(i => $"{i.Class} {i.GetStat(StatId.Durability)}/{i.GetStat(StatId.MaxDurability)}"
            + (i.IsBroken ? " broken" : "") + (i.IsEthereal ? " ethereal" : ""))));
        ui.ClickLeftPanel(RepairButton);
        Thread.Sleep(300);
        bot.Proof("after the repair click");
        var repaired = Wait(() => LowestDurability() > lowest, 2);
        // Short of gold with the smith's shop open: the loot sold to him here (every smith buys) and the repair tried
        // again in the same shop. The repairs come before the visit's sale, which is where her gold comes from (run2611:
        // "Could not repair at Charsi (gold 1,809)", the game's "You do not have enough gold for that", then 15,115 gold
        // from the sale 11 s later and off to the quest with the armour at 39%). Tried once, here: a try after the sale
        // came back at every later visit that sold anything, with a walk to the smith and the half hour's lock cleared
        // (run2612: three failures in five minutes, the third after 88 gold from a key); the cost is not known, so no
        // gold measures a later try.
        if (!repaired && SellLootHere() > 0)
        {
            ui.ClickLeftPanel(RepairButton);
            Thread.Sleep(300);
            repaired = Wait(() => LowestDurability() > lowest, 2);
        }

        if (repaired)
        {
            Bot.Log($"Repaired at {smith} (lowest durability was {lowest:P0}).");
            RepairFailedWithGold = -1;
        }
        else
        {
            var inventory = bot.Reader.ReadInventory();
            RepairFailedWithGold = inventory.Gold + inventory.StashGold.Sum();
            bot.Failure($"Could not repair at {smith} (gold {RepairFailedWithGold:N0}).");
            // (The smith asked nothing: what looks worn is not repairable that way. Not again for a while.)
            _noRepairUntil = DateTime.UtcNow.AddMinutes(30);
        }
        bot.CloseDialog();
    }

    /// <summary>
    /// Sells, in the open shop, the carried loot the rules sell, but nothing the mercenary would wear better (the visit's
    /// sale comes after his gear is seen to); the gold it brought.
    /// </summary>
    private int SellLootHere()
    {
        var player = bot.Player();
        var equipped = Equipped();
        var mercenary = bot.Reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0);
        var mercenaryWears = bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Mercenary).ToList();
        var loot = Carried().Where(i => rules.IsToSell(i, player, equipped)
                                        && (mercenary is null || !rules.IsMercenaryUpgrade(i, mercenary, mercenaryWears))).ToList();
        if (loot.Count == 0)
            return 0;
        var before = Shop.Purse(bot);
        Bot.Log($"Short of gold for the repair: {loot.Count} items of loot sold to the smith, the repair tried again.");
        SellInOpenShop(loot);
        return Shop.Purse(bot) - before;
    }

    // ---- The mercenary ----

    private static DateTime _noHireUntil = DateTime.MinValue;

    // This visit's HireMercenary left her without a mercenary for want of gold (too little for any, or the resurrection
    // not paid for): the visit's sale may bring it.
    private bool _mercenaryWantsGold;

    /// <summary>
    /// Whether her mercenary is dead (null: not known yet), for the rows of a hireling's menu (Resurrect above Hire):
    /// set when he dies, when one is seen alive, when a resurrection fails or succeeds, and when the hireling's list
    /// opens on the Resurrect row's place (none dead).
    /// </summary>
    public static bool? MercenaryDead { get; set; }

    /// <summary>
    /// A mercenary the gold did not reach, seen to again after the sale once she has the most it can cost: the mercenary
    /// is seen to before the sale, which is where her gold comes from (run2612: "Could not resurrect the mercenary at
    /// Kashya (gold 9513)", then 35,846 gold from the sale at Charsi 14 s later, and the ten minutes of no hiring after
    /// the failure ahead of her). Measured against the resurrection's top price (<see cref="ResurrectionCostAtMost"/>,
    /// above any hire's), not against the gold at the failure: any gain over that sent her back for a try that failed
    /// the same way. Both of this visit's ways of going without for want of gold (too little for any; the resurrection
    /// not paid for), and only this visit's.
    /// </summary>
    private void HireWithSaleGold()
    {
        if (!_mercenaryWantsGold)
            return;
        _mercenaryWantsGold = false;
        if (Shop.Purse(bot) < ResurrectionCostAtMost() || Hired())
            return;
        _noHireUntil = DateTime.MinValue;
        HireMercenary();
    }

    private const int VkUp = 0x26;

    /// <summary>The kind of mercenary a class takes, kept all game long.</summary>
    private enum MercenaryKind
    {
        // Act 2 Defensive: Defiance in Normal and Hell, Holy Freeze in Nightmare.
        Act2Defensive,

        // Act 2 Offensive: Blessed Aim in Normal and Hell, Might in Nightmare.
        Act2Offensive,
    }

    // The guides (icy-veins fireball sorceress, gameslikefinder's mercenary guide, maxroll; read 2026-11-30): the Act 2
    // mercenary for nearly every build; Holy Freeze (Defensive, Nightmare) the safe choice for a caster who stays back,
    // Might (Offensive) for those who fight up close.
    private static MercenaryKind KindFor(CharacterClass c) => c is CharacterClass.Sorceress or CharacterClass.Necromancer
        ? MercenaryKind.Act2Defensive
        : MercenaryKind.Act2Offensive;

    // True when the mercenary by her is of the kind: by the aura state it puts on her (Holy Freeze puts none on her:
    // then neither of the Nightmare guard's others, Might or Thorns). Only out of town: auras do nothing in town (four
    // were hired in a row there, each "not of the kind", none with any aura).
    private static bool IsKind(Bot bot, MainPlayer player, MercenaryKind kind)
    {
        var nightmare = bot.Act.Difficulty == Difficulty.Nightmare;
        return kind switch
        {
            MercenaryKind.Act2Defensive => nightmare ? !player.HasState(StateId.Might) && !player.HasState(StateId.Thorns) : player.HasState(StateId.Defiance),
            _ => player.HasState(nightmare ? StateId.Might : StateId.BlessedAim),
        };
    }

    // What the field showed of the mercenary's kind (null: not looked at yet since he was hired or brought back).
    private static bool? _rightKind;
    private static DateTime _besideSince = DateTime.MaxValue;

    // The next entry of Greiz's list to hire when the kind was wrong, and how many were tried (at most four).
    private static int _nextEntry;

    /// <summary>
    /// Out of town, with the mercenary beside her (within 6) for two seconds: whether he is of the class's kind, read
    /// from her aura states and kept until the next hire (the town visit swaps a wrong one). Cheap; called often.
    /// </summary>
    public static void CheckMercenaryKind(Bot bot)
    {
        if (_rightKind is not null || bot.Reader.ReadMainPlayer() is not { } player || player.Area.IsTown())
            return;
        if (!bot.Reader.ReadMonsters().Any(m => m.IsMercenary && m.GetStat(StatId.Life) > 0 && m.Position.DistanceTo(player.Position) <= 6))
        {
            _besideSince = DateTime.MaxValue;
            return;
        }

        if (_besideSince == DateTime.MaxValue)
            _besideSince = DateTime.UtcNow;
        if (DateTime.UtcNow - _besideSince < TimeSpan.FromSeconds(2))
            return;
        var kind = KindFor(player.Class);
        // No Act 2 aura on her at all (stunned, or his aura not reached her yet: "states Stunned, Warmth, FireMastery,
        // Alignment" judged one wrong and he was swapped, his gear lost): not judged now.
        if (bot.Act.Difficulty != Difficulty.Nightmare
            && !player.HasState(StateId.Defiance) && !player.HasState(StateId.Prayer) && !player.HasState(StateId.BlessedAim))
            return;
        _rightKind = IsKind(bot, player, kind);
        Bot.Log(_rightKind.Value
            ? $"The mercenary is {kind} (states {string.Join(", ", player.States)})."
            : $"The mercenary is not {kind} (states {string.Join(", ", player.States)}): swapped at the next town visit only if he wears nothing.");
    }

    /// <summary>
    /// A mercenary when none follows her, of one kind all game long (see <see cref="KindFor"/>; hired in every act's
    /// town before, a new kind each act). A dead one is first resurrected, at any town's hireling NPC, so its gear is
    /// kept; with too little gold for that, gold farming is asked for, and no new one hired over it (that loses the
    /// gear). A new one only at the Act 2 town (Greiz), checked by its aura, up to four from his list.
    /// </summary>
    public void HireMercenary()
    {
        var inventory = bot.Reader.ReadInventory();
        var kind = KindFor(bot.Player().Class);
        var total = inventory.Gold + inventory.StashGold.Sum();
        // Whether one follows her, looked for up to 5 s: just in a game (or in town), a living one is not read at once
        // (one was "resurrected" at Tyrael beside her, who resurrects none; taken for gone, he would have been replaced).
        var hired = HiredSettled();
        _mercenaryWantsGold = false;
        // One the field showed of another kind: swapped for the next of Greiz's list (one a visit, judged again in the
        // field), up to four tries, with 10,000 gold or more.
        // Never one who wears gear: a new one comes bare, and his armour, helm and polearm were bought again each time
        // (a 106,496 Gothic Plate among them; 284,603 gold on mercenary gear in one day). His aura matters far less.
        var geared = inventory.Items.Any(i => i.Location == ItemLocation.Mercenary);
        var swap = hired && _rightKind == false && !geared && _nextEntry < 4 && total >= 10_000 && bot.HasBeenInAct(ActId.Act2);
        if (!hired && total < 3_000)
        {
            // Too little gold for any mercenary: gold farmed for one (she fought Act 4 alone for hours at 2,835).
            _mercenaryWantsGold = true;
            GoldFarmQuest.Request("a mercenary", Math.Max(12_000, ResurrectionCostAtMost() + 1_000));
            return;
        }
        if ((hired && !swap) || DateTime.UtcNow < _noHireUntil)
            return;
        if (swap)
            Bot.Log($"The mercenary is not {kind}: Greiz's entry {_nextEntry + 1} instead.");

        // All the gold on her: the hireling NPC is paid from what she carries (stashed again at the visit's end).
        WithdrawGold();

        var home = bot.Town;
        if (Hireling(home) is null && !bot.HasBeenInAct(ActId.Act2))
            return;
        try
        {
            // A town with no hireling (Act 4's: Tyrael resurrects none, his menu is Talk and Cancel): Lut Gholein's
            // Greiz, for the resurrection first (a dead one was replaced there at once, his gear lost).
            if (Hireling(home) is null || (swap && home != AreaId.LutGholein))
            {
                Bot.Log(swap ? $"To Lut Gholein for another {kind} one." : "No mercenary: to Lut Gholein, to bring him back or hire one.");
                bot.TravelTo(AreaId.LutGholein);
            }

            // A dead one brought back, its gear with it: the menu's second option is Resurrect when one is dead, else
            // Hire (which opens the list: none dead).
            if (!swap && Hireling(bot.Town) is { } here)
            {
                var before = bot.Reader.ReadInventory().Gold;
                Shop.ChooseOptionByKeys(bot, here, () => Hired() || ListOpen(), settle: 2, option: 1);
                if (Hired())
                {
                    // (The gold goes down a moment after he stands there: run2613 logged "for 0 gold", the panel
                    // showing 30,279 then 7,599 gold, 22,680 paid. Waited for, a second at most, for the log.)
                    Wait(() => bot.Reader.ReadInventory().Gold != before, 1);
                    var paid = before - bot.Reader.ReadInventory().Gold;
                    (_rightKind, _besideSince) = (null, DateTime.MaxValue);
                    MercenaryDead = false;
                    Bot.Log($"Resurrected the mercenary at {here}, with its gear, for {paid} gold.");
                    bot.Proof("resurrected the mercenary");
                    return;
                }

                var noneDead = ListOpen();
                bot.CloseDialog();
                if (noneDead)
                    MercenaryDead = false;
                if (!noneDead)
                {
                    var purse = bot.Reader.ReadInventory();
                    (MercenaryDead, _mercenaryWantsGold) = (true, true);
                    bot.Failure($"Could not resurrect the mercenary at {here} (gold {purse.Gold}): not hiring a new one over it.");
                    // (Farmed to the most it can cost and some: it costs far more than the usual 5,000.)
                    GoldFarmQuest.Request("the mercenary's resurrection", Math.Max(12_000, ResurrectionCostAtMost() + 1_000));
                    _noHireUntil = DateTime.UtcNow.AddMinutes(10);
                    return;
                }
            }

            // A new one: before Act 2, the first of the town's list (Kashya's rogues); else of the class's kind, from Greiz.
            if (bot.Town != AreaId.LutGholein)
            {
                if (!bot.HasBeenInAct(ActId.Act2))
                {
                    HireFirst(Hireling(bot.Town));
                    return;
                }

                bot.TravelTo(AreaId.LutGholein);
            }

            // One hire: the list's next entry (the first for one that died unbought); its kind judged in the field.
            var entry = swap ? _nextEntry : 0;
            if (Shop.ChooseOptionByKeys(bot, MonsterId.Greiz, ListOpen, settle: 2, option: 1))
            {
                for (var i = 0; i < entry; i++)
                {
                    bot.Input.PressKey(Native.VkDown);
                    Thread.Sleep(150);
                }

                Confirm();
            }

            bot.CloseDialog();
            if (Hired())
            {
                _nextEntry = entry + 1;
                MercenaryDead = false;
                (_rightKind, _besideSince) = (null, DateTime.MaxValue);
                Bot.Log($"Hired a mercenary at Greiz (the list's entry {entry + 1}); whether he is {kind} shows out of town.");
                bot.Proof("hired a mercenary");
            }
            else
            {
                bot.Failure($"Could not hire a mercenary at Greiz (gold {bot.Reader.ReadInventory().Gold}).");
                _noHireUntil = DateTime.UtcNow.AddMinutes(20);
                GoldFarmQuest.Request("a mercenary", Math.Max(12_000, ResurrectionCostAtMost() + 1_000));
            }
        }
        finally
        {
            bot.CloseDialog();
            if (bot.Town != home)
                bot.TravelTo(home);
        }
    }

    // Hired, looked at for up to 5 s (true as soon as he is seen).
    private bool HiredSettled()
    {
        var until = DateTime.UtcNow.AddSeconds(5);
        while (!Hired())
        {
            if (DateTime.UtcNow >= until)
                return false;
            Thread.Sleep(250);
        }

        MercenaryDead = false;
        return true;
    }

    // The most resurrecting the mercenary can cost: the game's min(int(level * level / 2) * 15, 50,000) at his level,
    // which is never above hers (9,180 at 35, 9,720 at 36, 10,830 at 38, 22,680 at 55: the logs and Kashya's menu). The
    // last price paid, the measure before, was learnt only once one was paid, and from the carried gold, which the game
    // spares by drawing on the stash ("for 0 gold"): the farm stopped at 12,000 and the visit failed on "You do not
    // have enough gold for that" with 10,254 against 22,680 (run2107 and run2254, Kashya).
    private int ResurrectionCostAtMost()
    {
        var level = bot.Player().Level;
        return Math.Min(level * level / 2 * 15, 50_000);
    }

    private bool Hired() => bot.Reader.ReadMonsters().Any(m => m.IsMercenary && m.GetStat(StatId.Life) > 0);

    private bool ListOpen() => bot.Reader.IsWidgetShown("HireMenuPanel");

    // A forwarder to TownNpcs.
    private static MonsterId? Hireling(AreaId town) => TownNpcs.Of(town)?.Hireling;

    // Return on the selected entry hires it; over a living one, "This mercenary will replace your current one." comes
    // with No selected: Up to Yes, Return.
    private void Confirm()
    {
        var had = bot.Reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0)?.Id;
        bool New() => bot.Reader.ReadMonsters().Any(m => m.IsMercenary && m.GetStat(StatId.Life) > 0 && m.Id != had);
        bot.Input.PressKey(Native.VkReturn);
        if (!Wait(New, 1.5))
        {
            bot.Input.PressKey(VkUp);
            Thread.Sleep(200);
            bot.Input.PressKey(Native.VkReturn);
            Wait(New, 3);
        }
    }

    // Before Act 2: the first of the town's list (Kashya's rogues), until Greiz can be reached.
    private void HireFirst(MonsterId? npc)
    {
        if (npc is not { } at || !Shop.ChooseOptionByKeys(bot, at, ListOpen, settle: 2, option: 1))
        {
            bot.CloseDialog();
            return;
        }

        Confirm();
        bot.CloseDialog();
        if (Hired())
        {
            MercenaryDead = false;
            Bot.Log($"Hired a mercenary at {at} (Greiz not reached yet).");
            bot.Proof("hired a mercenary");
        }
        else
        {
            bot.Failure($"Could not hire a mercenary at {at}.");
            _noHireUntil = DateTime.UtcNow.AddMinutes(20);
        }
    }

    // ---- Selling ----

    /// <summary>
    /// Sells the carried items that are not kept, worn, supplies or upgrades, at the town's vendor: picks each up and
    /// drops it on the shop. Only while total gold is below <see cref="ItemRules.SellingBelowGold"/>, unless the
    /// inventory is nearly full.
    /// </summary>
    private static readonly HashSet<UnitId> _whyLogged = [];

    public void Sell()
    {
        var player = bot.Player();
        var inventory = bot.Reader.ReadInventory();
        var total = inventory.Gold + inventory.StashGold.Sum();
        var equipped = Equipped();
        var toSell = Carried().Where(i => rules.IsToSell(i, player, equipped)).ToList();
        // Why gear that is neither worn nor sold is carried (a Plate Mail went round for an hour, six cells).
        foreach (var kept in Carried().Where(i => toSell.All(t => t.Id != i.Id) && bot.Items.SlotOf(i) != Slot.None && !i.IsQuestItem && _whyLogged.Add(i.Id)))
            Bot.Log($"Carried, not sold: the {kept.Quality} {kept.Class}: upgrade {rules.IsUpgrade(kept, player, equipped)}, runeword base {bot.Runewords.IsWorthyBase(kept)}, score {rules.Score(kept, player.Class):F0}, identified {kept.IsIdentified}, slot {bot.Items.SlotOf(kept)}, type {kept.TypeCode}, sockets {kept.GetStat(StatId.NumSockets)}, charm {rules.IsGoodCharm(kept, player)}, kept {ItemRules.IsKept(kept)}, supply {ItemRules.IsSupply(kept)}, to sell {rules.IsToSell(kept, player, equipped)}, location {kept.Location}, quest item {kept.IsQuestItem}.");
        // Potions beyond the reserve (after the belt is filled from them): the weakest go.
        // Rejuvenation potions are never sold; of the others, the strongest (the highest class of each kind) are kept.
        // Counted by kind (mana potions sorted below healing ones were all sold, and the sorceress ran out of mana):
        // up to 6 healing and 5 mana kept, the strongest of each (more filled every cell, and nothing could be picked up
        // to sell or to give the mercenary).
        // (Gold farming, no potions drunk: none kept in the inventory but two rejuvenations; the cells are for loot.)
        toSell.AddRange(Carried().Where(i => i.IsHealingPotion).OrderByDescending(i => i.Class).Skip(bot.NoPotions ? 0 : Shop.SpareHealing));
        toSell.AddRange(Carried().Where(i => i.IsManaPotion).OrderByDescending(i => i.Class).Skip(bot.NoPotions ? 0 : Shop.SpareMana));
        if (bot.NoPotions)
            toSell.AddRange(Carried().Where(i => i.IsRejuvenationPotion).Skip(2));
        // Loose scrolls beside their tome: they only take cells.
        var looseScrolls = Carried().Where(i => ItemRules.IsLooseScroll(i, Carried(), full: false)).ToList();
        toSell.AddRange(looseScrolls);
        // Clutter: gems beyond two (two are for the cube's rejuvenations), the best kept; thawing potions and antidotes
        // beyond what the bosses ahead call for (four thawing potions carried on long after Duriel was dead).
        // (Not with the stash's gems tab: there they stack, put there at the next full town visit; a quick selling
        // visit sold a Chipped Ruby.)
        var clutter = Carried().Where(i => StashPanel.Slots.Count == 0 && (i.IsChippedGem || i.IsStandardGem)).OrderByDescending(i => i.IsStandardGem).Skip(2)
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
        var swapped = Carried().Where(i => StashPanel.ToSell.Contains(i.Id) && toSell.All(t => t.Id != i.Id)).ToList();
        toSell.AddRange(swapped);
        // (Not with the 2x4 block taken either: a normal Plate Mail was carried for hours, nine cells free around it, and
        // her armour could not come off for Charsi's imbue, nor a big item be picked up. Nor with a big item to sell: the
        // block was free at the selling, and the potions bought after it filled it.)
        if (toSell.Count == 0 || (total >= ItemRules.SellingBelowGold && FreeCells() > 8 && HasReserve(Carried()) && !toSell.Any(i => (i.Info?.InventoryWidth ?? 1) * (i.Info?.InventoryHeight ?? 1) >= 4) && looseScrolls.Count == 0 && clutter.Count == 0 && swapped.Count == 0 && useless.Count == 0))
            return;

        var vendor = BuyerIn(bot.Town);
        if (!Shop.OpenTrade(bot, vendor))
        {
            bot.Failure($"Could not open {vendor}'s shop to sell.");
            return;
        }

        Thread.Sleep(400);
        SellInOpenShop(toSell);
    }

    // Each item picked up and dropped on the open shop, checked through the gold.
    private void SellInOpenShop(IReadOnlyList<Item> toSell)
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
                bot.ClearCursor();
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
            Thread.Sleep(100);
        }

        return condition();
    }
}

/// <summary>The inventory panel: where its cells are, opening it, and moving potions with it.</summary>
internal static class InventoryPanel
{
    private const int GridX = 93, GridY = 897, Cell = 98;

    /// <summary>Where an inventory item's centre is, in the right panel's reference pixels.</summary>
    public static (int X, int Y) CentreOf(Item item) =>
        (GridX + Cell * item.Position.X + Cell * (item.Info?.InventoryWidth ?? 1) / 2,
         GridY + Cell * item.Position.Y + Cell * (item.Info?.InventoryHeight ?? 1) / 2);

    public static void Open(Bot bot)
    {
        if (bot.Reader.ReadMenus().Inventory)
            return;
        bot.Press(bot.Keys.Inventory);
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (!bot.Reader.ReadMenus().Inventory && DateTime.UtcNow < deadline)
            Thread.Sleep(100);
        Thread.Sleep(200);
    }

    public static void Close(Bot bot)
    {
        if (!bot.Reader.ReadMenus().Inventory)
            return;
        bot.Press(bot.Keys.Inventory);
        Thread.Sleep(200);
    }

    /// <summary>Where an item of the size spanning <paramref name="cell"/> (its top-left cell) is centred.</summary>
    public static (int X, int Y) CentreOfCells((int X, int Y) cell, int width, int height) =>
        (GridX + Cell * cell.X + Cell * width / 2, GridY + Cell * cell.Y + Cell * height / 2);

    /// <summary>The top-left cell of the first free place an item of the size fits in among the carried items, or null.</summary>
    public static (int X, int Y)? FreePlace(IReadOnlyList<Item> items, int width, int height)
    {
        var used = new bool[10, 4];
        foreach (var item in items.Where(i => i.Location == ItemLocation.Inventory))
        {
            for (var dx = 0; dx < (item.Info?.InventoryWidth ?? 1); dx++)
            {
                for (var dy = 0; dy < (item.Info?.InventoryHeight ?? 1); dy++)
                {
                    int x = item.Position.X + dx, y = item.Position.Y + dy;
                    if (x is >= 0 and < 10 && y is >= 0 and < 4)
                        used[x, y] = true;
                }
            }
        }

        for (var y = 0; y + height <= 4; y++)
        {
            for (var x = 0; x + width <= 10; x++)
            {
                var free = true;
                for (var dx = 0; dx < width && free; dx++)
                {
                    for (var dy = 0; dy < height && free; dy++)
                        free = !used[x + dx, y + dy];
                }

                if (free)
                    return (x, y);
            }
        }

        return null;
    }

    /// <summary>Drinks a potion of the kind from the inventory (a right click on it); false when there is none.</summary>
    public static bool Drink(Bot bot, GameUi ui, PotionType type)
    {
        var potion = bot.Reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Inventory && i.IsPotionOf(type));
        if (potion is null)
            return false;
        Open(bot);
        ui.ClickRightPanel(CentreOf(potion), right: true);
        Thread.Sleep(250);
        Close(bot);
        return true;
    }

    /// <summary>
    /// Moves potions from the inventory into the belt's free slots (a shift click on each): healing potions first, a
    /// third of the room for mana potions. Returns how many moved.
    /// </summary>
    public static int RefillBelt(Bot bot, GameUi ui)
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
        var waiting = layout.Distinct().Any(type => potions.Any(p => Shop.FitsColumn(p, type))
            && !Enumerable.Range(0, 4).Any(c => inventory.Belt.Items.Where(i => i.Position.X % 4 == c).ToList() is var column
                                              && column.Count > 0 && column.Count < inventory.Belt.Rows && Shop.FitsColumn(column[0], type)));
        if (columnsFree == 0 && waiting)
        {
            // (Also a column of a kind beyond its columns in the layout, the one with the fewest: the two mana columns
            // held healing potions picked up, and her mana potions stayed in the inventory, none bought, the inventory
            // counted; she fought Diablo's seals at 0 to 10% mana.)
            var surplus = layout.Distinct().Select(type => Shop.Surplus(bot, inventory.Belt, type)).OfType<Item>().Select(i => i.Position.X % 4).ToHashSet();
            if (surplus.Count > 0)
                Bot.Log($"Belt columns {string.Join(", ", surplus.Select(c => c + 1))} hold a kind beyond the layout's ({string.Join(", ", layout)}): drunk, for the potions waiting.");
            foreach (var column in inventory.Belt.Items.GroupBy(i => i.Position.X % 4)
                         .Where(g => surplus.Contains(g.Key) || !layout.Any(type => g.All(i => Shop.FitsColumn(i, type)))))
            {
                Bot.Log($"Drinking the {column.First().Class} in belt column {column.Key + 1} (more of its kind than the layout plans, or none planned): room for the potions waiting.");
                foreach (var _ in column)
                {
                    bot.Press(bot.Keys.UseBelt[column.Key]);
                    Thread.Sleep(400);
                }
            }

            inventory = bot.Reader.ReadInventory();
            room = inventory.Belt.Rows * 4 - inventory.Belt.Items.Count;
        }

        var order = new List<Item>();
        foreach (var type in layout.Distinct())
        {
            var wanted = inventory.Belt.Rows * layout.Count(t => t == type) - inventory.Belt.Items.Count(i => Shop.FitsColumn(i, type));
            order.AddRange(potions.Where(p => Shop.FitsColumn(p, type) && !order.Contains(p))
                .OrderBy(p => p.IsRejuvenationPotion).Take(Math.Max(0, wanted)));
        }

        order = order.Take(room).ToList();
        if (order.Count == 0)
            return 0;
        Open(bot);
        var moved = 0;
        foreach (var potion in order)
        {
            var belt = bot.Reader.ReadInventory().Belt;
            var before = belt.Items.Count;
            ui.ClickRightPanel(CentreOf(potion), shift: true);
            var deadline = DateTime.UtcNow.AddSeconds(1);
            while (bot.Reader.ReadInventory().Belt.Items.Count == before && DateTime.UtcNow < deadline)
                Thread.Sleep(20);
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

        Close(bot);
        if (moved > 0)
            Bot.Log($"Moved {moved} potions from the inventory to the belt.");
        return moved;
    }
}
