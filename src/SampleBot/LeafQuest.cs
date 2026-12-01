using D2Dotnet;
using D2Dotnet.Game;

/// <summary>
/// Leaf (Tir then Ral in a 2-socket staff) for a Sorceress from level 19: +3 to Fire skills, +3 Fire Bolt, +2 mana after
/// each kill. The guides (d2runewizard, gamertweak, blizzplanet; read 2026-11-30) call it one of the best starter
/// runewords for a Fire Sorceress, from level 19; the staff from Akara, Tir and Ral from the Countess. A normal 2-socket
/// staff is bought from a potion seller (the town's, else Akara's, Drognan's, Ormus's), the runes farmed from the Countess
/// (a new game each run, ten runs at a time, then again later), socketed Tir first, and the staff is then worn by the
/// town chores (its score is far above a sword's). Done once she wears a runeword staff.
/// </summary>
internal sealed class LeafQuest : IQuest
{
    private static readonly ItemId[] Staves = [ItemId.ShortStaff, ItemId.LongStaff, ItemId.GnarledStaff, ItemId.BattleStaff, ItemId.WarStaff];
    private static readonly MonsterId[] StaffSellers = [MonsterId.Akara, MonsterId.Drognan, MonsterId.Ormus];

    // New games tried for a staff in the shops.
    private int _shopRerolls;

    // Countess runs left before trying again later.
    private int _runsLeft = 10;
    private DateTime _retryAt = DateTime.MinValue;

    public QuestId Id => QuestId.Act1TheForgottenTower;

    public string Title => "Leaf staff (Tir + Ral)";

    public int MinimumLevel => 19;

    public bool IsDone(Bot bot)
    {
        if (bot.Reader.ReadMainPlayer() is not { Class: CharacterClass.Sorceress } player || player.Level < MinimumLevel)
            return true;
        if (DateTime.UtcNow < _retryAt)
            return true;
        // Gold first (the staff): below GoldFarmQuest.StopAt, gold farming before it; not once the staff is bought (the
        // runes cost nothing: buying it took her under the mark, and she went back to farming).
        var inventory = bot.Reader.ReadInventory();
        if (inventory.Gold + inventory.StashGold.Sum() < GoldFarmQuest.StopAt
            && !inventory.Items.Any(i => (i.IsRuneword && Staves.Contains(i.Class)) || (i.Location == ItemLocation.Inventory && IsBase(i))))
        {
            GoldFarmQuest.Request($"the Leaf staff waits for {GoldFarmQuest.StopAt:N0} gold");
            return true;
        }
        return bot.Reader.ReadInventory().Items.Any(i => i.Location is ItemLocation.Equipped or ItemLocation.Inventory && i.IsRuneword
                                                         && Staves.Contains(i.Class));
    }

    public void Run(Bot bot)
    {
        bot.QuestItems.UnionWith([ItemId.TirRune, ItemId.RalRune]);
        if (Base(bot) is null && !BuyStaff(bot, onlyHere: _shopRerolls > 0))
        {
            // A new game stocks the vendors anew: again at once, ten times, before waiting.
            if (_shopRerolls++ < 10)
            {
                Bot.Log($"Leaf: no 2-socket staff for sale; a new game for new stock ({_shopRerolls} of 10).");
                GameSession.NewGame(bot);
                return;
            }

            _shopRerolls = 0;
            Later(bot, "no 2-socket staff for sale in ten new games");
            return;
        }

        _shopRerolls = 0;

        if (!bot.HasItem(ItemId.TirRune) || !bot.HasItem(ItemId.RalRune))
        {
            if (_runsLeft-- <= 0)
            {
                _runsLeft = 10;
                Later(bot, "the Countess dropped no Tir and Ral in ten runs");
                return;
            }

            Bot.Log($"Leaf: the Countess for {(bot.HasItem(ItemId.TirRune) ? "" : "Tir ")}{(bot.HasItem(ItemId.RalRune) ? "" : "Ral")} ({_runsLeft} runs left).");
            bot.TravelTo(AreaId.TowerCellarLevel5);
            bool IsCountess(Monster m) => m.IsEnemy && m.Type == MonsterType.SuperUnique;
            bot.ExploreLevel(until: () => bot.Reader.ReadMonsters().Any(IsCountess));
            Boss.Fight(bot, IsCountess, "The Countess");
            Thread.Sleep(800);
            bot.PickUpNearby(30);
            GameSession.NewGame(bot);
            return;
        }

        Socket(bot);
    }

    private void Later(Bot bot, string why)
    {
        _retryAt = DateTime.UtcNow.AddMinutes(30);
        Bot.Log($"Leaf: {why}; trying again in 30 minutes.");
    }

    // A normal staff with two empty sockets, carried.
    private static Item? Base(Bot bot)
    {
        var carried = bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
        if (carried.FirstOrDefault(IsBase) is { } found)
            return found;
        // (A carried staff that is not taken for a base: why, for the log.)
        foreach (var staff in carried.Where(i => Staves.Contains(i.Class)))
            Bot.Log($"Leaf: a {staff.Quality} {staff.Class} carried is no base (sockets {staff.GetStat(StatId.NumSockets)?.ToString() ?? "unread"}, socketed flag {staff.IsSocketed}, runeword {staff.IsRuneword}).");
        return null;
    }

    // The most gold carried while buying the staff: the most it can cost.
    private const int MaxPrice = 5_000;

    /// <summary>A Leaf base: a normal (or superior) staff with two empty sockets; never sold.</summary>
    // (The socket count reads for a shop's goods but not always once carried: the staff bought was then sold, or
    // dropped, as no base, and another bought, seven times. The item's socketed flag is the fallback.)
    public static bool IsBase(Item item) =>
        Staves.Contains(item.Class) && item.Quality is ItemQuality.Normal or ItemQuality.Superior && !item.IsRuneword
        && (item.GetStat(StatId.NumSockets) is { } sockets ? sockets == 2 : item.IsSocketed);

    // (After a new game, only the town she is in: going round three acts for each new stock takes minutes.)
    private static bool BuyStaff(Bot bot, bool onlyHere)
    {
        var ui = new GameUi(bot);
        // (After a new game, the staff seller of this town: Lysander, Lut Gholein's potion seller, sells no staves, and
        // ten new games were looked at him alone.)
        var here = bot.Town switch
        {
            AreaId.RogueEncampment => MonsterId.Akara,
            AreaId.LutGholein => MonsterId.Drognan,
            AreaId.KurastDocks => MonsterId.Ormus,
            _ => Shop.PotionVendor(bot.Town),
        };
        var sellers = onlyHere ? new[] { here } : new[] { here }.Concat(StaffSellers).Distinct();
        foreach (var seller in sellers)
        {
            var town = seller switch
            {
                MonsterId.Akara => AreaId.RogueEncampment,
                MonsterId.Drognan => AreaId.LutGholein,
                MonsterId.Ormus => AreaId.KurastDocks,
                _ => bot.Town,
            };
            if (bot.Data.Levels.Find(town)?.Act is { } act && !bot.HasBeenInAct(act))
                continue;
            bot.TravelTo(town);
            // The gold for it, and no more: all of it to the stash, then 5,000 out (a staff costs about 1,000; with all of
            // it carried, one "staff" took 29,266 gold). Not bought when only that much could not be taken out.
            var chores = new TownChores(bot, ui, bot.Items);
            if (bot.Reader.ReadInventory().Gold > MaxPrice)
                chores.StashGold();
            if (bot.Reader.ReadInventory().Gold < 2_000)
                chores.WithdrawGold(MaxPrice);
            if (bot.Reader.ReadInventory().Gold > MaxPrice)
            {
                bot.Failure($"Leaf: could not carry only {MaxPrice} gold for the staff ({bot.Reader.ReadInventory().Gold} carried): not buying it.");
                chores.StashGold();
                return false;
            }
            var open = seller == Shop.PotionVendor(bot.Town) ? Shop.OpenPotionShop(bot, ui, seller) : Shop.OpenTrade(bot, seller);
            if (!open)
                continue;
            try
            {
                var staff = Shop.AllGoods(bot, ui).Where(g => Staves.Contains(g.Class) && g.Quality is ItemQuality.Normal or ItemQuality.Superior
                                                               && (g.GetStat(StatId.NumSockets) ?? 0) == 2)
                    .MinBy(g => (int)g.Class);
                if (staff is null)
                {
                    Bot.Log($"Leaf: {seller} sells no 2-socket staff.");
                    continue;
                }

                if (Shop.BuyThis(bot, ui, staff))
                {
                    Bot.Log($"Leaf: bought a 2-socket {staff.Class} from {seller}.");
                    bot.CloseDialog();
                    // The gold back in the stash at once (carried, a death drops some).
                    new TownChores(bot, ui, bot.Items).StashGold();
                    return true;
                }

                Bot.Log($"Leaf: could not buy the {staff.Class} from {seller} (gold {bot.Reader.ReadInventory().Gold}).");
            }
            finally
            {
                bot.CloseDialog();
            }
        }

        return false;
    }

    // Tir, then Ral, into the staff (a rune picked up and dropped on the staff in the inventory).
    private static void Socket(Bot bot)
    {
        var ui = new GameUi(bot);
        foreach (var rune in new[] { ItemId.TirRune, ItemId.RalRune })
        {
            var inventory = bot.Reader.ReadInventory().Items;
            if (inventory.FirstOrDefault(i => i.Location == ItemLocation.Inventory && i.Class == rune) is not { } stone
                || inventory.FirstOrDefault(i => i.Location == ItemLocation.Inventory && Staves.Contains(i.Class) && !i.IsRuneword
                                                 && (i.GetStat(StatId.NumSockets) ?? 0) == 2) is not { } staff)
                throw new Stuck($"Leaf: no {rune} or staff to socket.");
            bot.ClosePanels();
            InventoryPanel.Open(bot);
            ui.ClickRightPanel(InventoryPanel.CentreOf(stone));
            Thread.Sleep(400);
            ui.ClickRightPanel(InventoryPanel.CentreOf(staff));
            Thread.Sleep(600);
            bot.ClearCursor();
            Bot.Log(bot.Reader.ReadInventory().Items.Any(i => i.Class == rune && i.Location == ItemLocation.Socket)
                ? $"Leaf: {rune} is in the staff."
                : $"Leaf: {rune} did not go into the staff.");
        }

        bot.ClosePanels();
        var made = bot.Reader.ReadInventory().Items.Any(i => i.IsRuneword && Staves.Contains(i.Class));
        Bot.Log(made ? "Leaf is made." : "Leaf: the staff is no runeword after the runes.");
        bot.Proof(made ? "Leaf made" : "Leaf not made");
        if (made)
            Wear(bot);
    }

    /// <summary>
    /// Leaf from the inventory into the weapon slot: the shield off first (a staff takes both hands), the old weapon
    /// back where the staff was. Also when Leaf is carried but not worn (made before this was done).
    /// </summary>
    public static void Wear(Bot bot)
    {
        var items = bot.Reader.ReadInventory().Items;
        if (items.FirstOrDefault(i => i.Location == ItemLocation.Inventory && i.IsRuneword && Staves.Contains(i.Class)) is not { } leaf)
            return;
        var ui = new GameUi(bot);
        bot.ClosePanels();
        if (items.Any(i => i.Location == ItemLocation.Equipped && bot.Items.SlotOf(i) == Slot.Shield))
        {
            InventoryPanel.Open(bot);
            var shield = TownChores.SlotRects[Slot.Shield];
            ui.ClickRightPanel((shield.X + shield.Width / 2, shield.Y + shield.Height / 2));
            Thread.Sleep(400);
            bot.ClearCursor();
        }

        InventoryPanel.Open(bot);
        ui.ClickRightPanel(InventoryPanel.CentreOf(leaf));
        Thread.Sleep(400);
        var weapon = TownChores.SlotRects[Slot.Weapon];
        ui.ClickRightPanel((weapon.X + weapon.Width / 2, weapon.Y + weapon.Height / 2));
        Thread.Sleep(500);
        if (bot.Reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Cursor))
        {
            ui.ClickRightPanel(InventoryPanel.CentreOf(leaf));
            Thread.Sleep(400);
        }

        bot.ClosePanels();
        bot.ClearCursor();
        var worn = bot.Reader.ReadInventory().Items.Any(i => i.Id == leaf.Id && i.Location == ItemLocation.Equipped);
        if (worn)
            Bot.Log("Leaf: wearing it.");
        else
            bot.Failure("Leaf: could not wear it.");
        bot.Proof(worn ? "wearing Leaf" : "Leaf not worn");
    }
}
