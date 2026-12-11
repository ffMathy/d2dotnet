using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

internal sealed partial class Bot
{
    /// <summary>
    /// Puts an item held on the cursor back in the inventory (the first free place it fits), or drops it when none:
    /// with an item held, every click to walk tries to put it down instead.
    /// </summary>
    /// <summary>Leaves the item where it is: never picked up in this game (one dropped for want of room).</summary>
    public void IgnoreItem(UnitId id) => _unreachableItems.Add(id);

    public void ClearCursor()
    {
        if (reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is not { } held)
            return;
        Log($"Holding {held.Class}: putting it back.");
        InventoryPanel.Open(this);
        if (InventoryPanel.FreePlace(reader.ReadInventory().Items, held.Info?.InventoryWidth ?? 1, held.Info?.InventoryHeight ?? 1) is { } place)
        {
            Ui.ClickRightPanel(InventoryPanel.CentreOfCells(place, held.Info?.InventoryWidth ?? 1, held.Info?.InventoryHeight ?? 1));
            Thread.Sleep(300);
        }

        // No room for a quest item: swapped in for one droppable item (a place it covers that only item), which then
        // goes to the ground in its stead (a transmuted Horadric Staff was dropped in town).
        if (reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Cursor) && (held.IsQuestItem || ItemRules.IsTreasure(held))
            && SwapPlace(held) is { } swap)
        {
            Ui.ClickRightPanel(InventoryPanel.CentreOfCells(swap.Cell, held.Info?.InventoryWidth ?? 1, held.Info?.InventoryHeight ?? 1));
            Thread.Sleep(400);
            Log($"No room for {held.Class}: swapped it in for {swap.Out.Class}.");
            if (reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is { } now)
            {
                held = now;
                _unreachableItems.Add(now.Id);
            }
        }

        InventoryPanel.Close(this);
        if (reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Cursor))
        {
            // No room: drop it at the player's feet.
            Aim(Player().Position, Player().Position, aimHeight: 0);
            input.LeftClick();
            Thread.Sleep(300);
            Log($"No room for {held.Class}: dropped it.");
        }
    }

    // Where the held item can go in for exactly one droppable item (the game swaps them): the cell, and that item.
    private ((int X, int Y) Cell, Item Out)? SwapPlace(Item held)
    {
        int width = held.Info?.InventoryWidth ?? 1, height = held.Info?.InventoryHeight ?? 1;
        var inventory = reader.ReadInventory();
        var player = Player();
        var equipped = inventory.Items.Where(i => i.Location == ItemLocation.Equipped).ToList();
        var carried = inventory.Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
        bool Droppable(Item i) => !ItemRules.IsKept(i) && !(ItemRules.IsSupply(i) && !i.IsPotion) && !Items.IsGoodCharm(i, player);
        bool Covers(Item i, int x, int y) =>
            i.Position.X < x + width && x < i.Position.X + (i.Info?.InventoryWidth ?? 1)
            && i.Position.Y < y + height && y < i.Position.Y + (i.Info?.InventoryHeight ?? 1);
        ((int X, int Y) Cell, Item Out)? best = null;
        for (var x = 0; x + width <= 10; x++)
        {
            for (var y = 0; y + height <= 4; y++)
            {
                var under = carried.Where(i => Covers(i, x, y)).ToList();
                if (under is [var only] && Droppable(only)
                    && (best is null || (Items.IsToSell(only, player, equipped) && !Items.IsToSell(best.Value.Out, player, equipped))))
                    best = ((x, y), only);
            }
        }

        return best;
    }

    /// <summary>
    /// Drops carried items at the player's feet until an item of <paramref name="width"/> by <paramref name="height"/>
    /// fits: those to sell first, then other unkept items, then spare potions (never tomes, scrolls, quest items or
    /// good charms). A quest item is never left lying for want of room (a full inventory left the Staff of Kings):
    /// with <paramref name="dropKept"/> kept items (runes, gems, keys) go too, dearly; without it (the free block kept
    /// for a big find) never (Tir, Ral, the Leaf staff itself and five Tal runes were dropped for that block).
    /// </summary>
    public void MakeRoomFor(int width, int height, bool dropKept = false, bool keepPotions = false)
    {
        for (var dropped = 0; dropped < 8; dropped++)
        {
            var inventory = reader.ReadInventory();
            if (TownChores.Fits(inventory.Items, width, height))
                return;
            var player = Player();
            var equipped = inventory.Items.Where(i => i.Location == ItemLocation.Equipped).ToList();
            var carried = inventory.Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
            // What giving an item up costs: one to sell least, then other unkept items, then potions, a rejuvenation
            // (none is sold: made in the cube) most; tomes, scrolls, quest items and good charms never go.
            // (Gems, keys, loose scrolls and good charms too, dearly, before a quest item is left lying: Khalim's Flail,
            // 2x3, found no place free of them, and the game was left with it on the ground. Tomes, the cube and quest
            // items never.)
            double? Cost(Item i) =>
                i.IsQuestItem || ItemRules.IsTreasure(i) || i.Class is ItemId.TomeOfIdentify or ItemId.TomeOfTownPortal or ItemId.HoradricCube ? null
                : i.IsRuneword || (!dropKept && ItemRules.IsKept(i)) ? null
                : i.Class is ItemId.ScrollOfIdentify or ItemId.ScrollOfTownPortal ? 2
                : i.IsChippedGem || i.IsStandardGem || i.Class == ItemId.Key ? 15
                : Items.IsGoodCharm(i, player) ? 25
                : ItemRules.IsKept(i) ? 30
                : Items.IsToSell(i, player, equipped) ? 1
                : keepPotions && i.IsPotion ? null
                : i.IsRejuvenationPotion ? 20
                : i.IsPotion ? 3 : 2;
            bool Covers(Item i, int x, int y) =>
                i.Position.X < x + width && x < i.Position.X + (i.Info?.InventoryWidth ?? 1)
                && i.Position.Y < y + height && y < i.Position.Y + (i.Info?.InventoryHeight ?? 1);
            // The place whose items cost least to give up (dropping single cells here and there never made a 2x2 hole:
            // eight potions went, three rejuvenations among them, and the tome still did not fit): its items go, the
            // cheapest first, until the place is free.
            List<Item>? cheapest = null;
            var cheapestCost = double.MaxValue;
            for (var x = 0; x + width <= 10; x++)
            {
                for (var y = 0; y + height <= 4; y++)
                {
                    var under = carried.Where(i => Covers(i, x, y)).ToList();
                    var costs = under.Select(Cost).ToList();
                    if (costs.Any(c => c is null) || costs.Sum(c => c!.Value) is var total && total >= cheapestCost)
                        continue;
                    cheapest = under;
                    cheapestCost = total;
                }
            }

            var drop = cheapest?.OrderBy(i => Cost(i)).FirstOrDefault();
            if (drop is null)
                return;
            InventoryPanel.Open(this);
            Ui.ClickRightPanel(InventoryPanel.CentreOf(drop));
            var deadline = DateTime.UtcNow.AddSeconds(2);
            while (DateTime.UtcNow < deadline && !reader.ReadInventory().Items.Any(i => i.Id == drop.Id && i.Location == ItemLocation.Cursor))
                Thread.Sleep(100);
            InventoryPanel.Close(this);
            Aim(Player().Position, Player().Position, aimHeight: 0);
            input.LeftClick();
            Thread.Sleep(400);
            _unreachableItems.Add(drop.Id);
            Log($"Dropped {drop.Class} to make room for a {width}x{height} item.");
        }
    }

    /// <summary>The worn items' lowest durability, as a share of their maximum (1 when nothing wears out).</summary>
    public double LowestDurability() =>
        reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Equipped && i.IsBroken) ? 0 :
        reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped && i.GetStat(StatId.Durability) is not null)
            // (An item whose durability does not read is not counted as broken: heavy gloves read "/8", and the smith
            // then has nothing to repair.)
            .Select(i => (Now: i.GetStat(StatId.Durability) ?? 0, Max: i.GetStat(StatId.MaxDurability) ?? 0))
            .Where(d => d.Max > 0).Select(d => (double)d.Now / d.Max).DefaultIfEmpty(1).Min();

    /// <summary>True when the player carries an item of the class (inventory, belt or cursor).</summary>
    public bool HasItem(ItemId item) =>
        reader.ReadInventory().Items.Any(i => i.Class == item && i.Location is ItemLocation.Inventory or ItemLocation.Cursor or ItemLocation.Equipped);

    // ---- Picking up ----

    private readonly HashSet<UnitId> _unreachableItems = [];
    private readonly Dictionary<UnitId, int> _pickTries = [];

    // What the bot picks up: supplies, items worth selling or wearing (ItemRules), quest items; what does not fit in
    // the inventory is left (gold and potions need no room: gold is counted, potions go to the belt first).
    private bool IsWanted(Item item, MainPlayer player, Inventory inventory)
    {
        var equipped = inventory.Items.Where(i => i.Location == ItemLocation.Equipped).ToList();
        var mercenary = reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary);
        var mercenaryWears = inventory.Items.Where(i => i.Location == ItemLocation.Mercenary).ToList();
        if (!Items.IsWorthPickingUp(item, player, equipped, inventory.Gold + inventory.StashGold.Sum(), mercenary, mercenaryWears))
            return false;
        if (item.Class == ItemId.Gold)
            return true;
        // (Gold farming: plain weapons and armour too, they sell.)
        if (NoPotions && item.Quality is ItemQuality.Normal or ItemQuality.Superior && Items.SlotOf(item) != Slot.None
            && TownChores.FitsKeepingReserve(inventory.Items, item.Info?.InventoryWidth ?? 1, item.Info?.InventoryHeight ?? 1))
            return true;
        if (ItemRules.IsLooseScroll(item, inventory.Items.Where(i => i.Location == ItemLocation.Inventory), full: true))
            return false;
        // Always a free 2 by 4 block left for a really big item; only such an item (2 by 3 or more) may take it (the
        // next town visit makes it again, see TownChores.KeepReserve).
        int width = item.Info?.InventoryWidth ?? 1, height = item.Info?.InventoryHeight ?? 1;
        // (A small one, 2 cells or fewer, such as a charm: also when the block is already gone; it would not have been
        // free for the next big item anyway. A small charm with 8 cells free sent her to town mid-Countess.)
        var fits = TownChores.FitsKeepingReserve(inventory.Items, width, height)
                   || (width * height >= 6 && TownChores.Fits(inventory.Items, width, height))
                   || (width * height <= 2 && !TownChores.HasReserve(inventory.Items)
                       && TownChores.Fits(inventory.Items, width, height));
        if (item.IsPotion)
        {
            // Into the belt when it has room; else into the inventory only up to a reserve, and only where it fits.
            var beltRoom = inventory.Belt.Rows * 4 - inventory.Belt.Items.Count;
            var carried = inventory.Items.Count(i => i.Location == ItemLocation.Inventory && i.IsPotion);
            // A potion picked up goes into the belt by itself: into a column of its kind with room, else into an empty
            // column. One is left lying when it would take a column beyond its kind's in the layout (Shop.BeltLayout):
            // a belt all mana left nothing to heal with at the Countess, and a belt all healing left the mana potions
            // in the inventory, none bought, the Chaos Sanctuary fought at 0 to 10% mana.
            var kind = PotionType.Healing;
            if (item.IsManaPotion)
                kind = PotionType.Mana;
            if (!item.IsRejuvenationPotion)
            {
                var belt = inventory.Belt;
                var columns = Enumerable.Range(0, 4).Select(c => belt.Items.Where(i => i.Position.X % 4 == c).ToList()).ToList();
                var ofKind = columns.Where(column => column.Count > 0 && Shop.FitsColumn(column[0], kind)).ToList();
                var roomInKind = ofKind.Any(column => column.Count < belt.Rows);
                var emptyColumn = columns.Any(column => column.Count == 0);
                if (!roomInKind && emptyColumn && ofKind.Count >= Shop.BeltLayout(this).Count(t => t == kind))
                    return false;
            }

            return (beltRoom > 0 && inventory.Belt.Items.Any(b => b.Class == item.Class))
                   || (fits && !NoPotions && carried < PotionReserve
                       && TownChores.FreeCellsOf(inventory.Items.Where(i => i.Location == ItemLocation.Inventory).ToList()) > Shop.LootRoom);
        }

        // A valuable item that fits only into the 2 by 4 block kept free: taken (the next town visit makes the block
        // again). A trip to town to sell only once the inventory is really full.
        var valuable = item.Quality is ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique;
        if (!fits && valuable && TownChores.Fits(inventory.Items, width, height))
            return true;

        // A valuable item with no room for it: to town to sell (by town portal), once in a while.
        if (!fits && valuable
            && !_retreating && (DateTime.UtcNow > _nextSellingTrip || NoPotions) && TownPortals() > 0)
        {
            _nextSellingTrip = DateTime.UtcNow.AddMinutes(5);
            // To town to sell and straight back through the portal, picking up on where she was (the old way, a town
            // errand, began the quest over: the waypoint, the level explored again from its first room).
            if (SellingTrip($"No room for the {item.Quality} {item.Class}"))
                return TownChores.FitsKeepingReserve(reader.ReadInventory().Items, width, height)
                       || (width * height <= 2 && TownChores.Fits(reader.ReadInventory().Items, width, height));
            throw new NeedTown($"No room for the {item.Quality} {item.Class}: to town to sell.");
        }

        return fits;
    }

    // Potions carried in the inventory besides the belt, at most.
    private const int PotionReserve = 11;
    private DateTime _nextSellingTrip = DateTime.MinValue;

    /// <summary>Quest items the bot picks up too (the Scroll of Inifuss, the Horadric Malus...).</summary>
    public HashSet<ItemId> QuestItems { get; } = [];

    /// <summary>
    /// Walks to the quest items lying on the ground in sight (a Horadric Staff dropped for want of room) and picks them
    /// up: a quest item left lying is lost with the game.
    /// </summary>
    public void RecoverQuestItems()
    {
        var lying = reader.ReadInventory().Items
            .Where(i => i.Location == ItemLocation.Ground && i.IsQuestItem && !_unreachableItems.Contains(i.Id))
            .OrderBy(i => Player().Position.DistanceTo(i.Position))
            .ToList();
        foreach (var item in lying.Take(3))
        {
            Log($"The {item.Class} lies at {item.Position}: picking it up.");
            QuestItems.Add(item.Class);
            if (Player().Position.DistanceTo(item.Position) > 3)
                WalkTo(GridHere(), item.Position, arriveWithin: 2, fight: false);
            PickUpNearby(6);
        }
    }

    /// <summary>Picks up the potions, gold and quest items on the ground within <paramref name="range"/>, nearest first.</summary>
    public void PickUpNearby(int range = 15)
    {
        // (Gold farming: wider, Fire Ball kills at 20 and more, and their drops were left lying as she walked on.)
        range = Math.Max(range, PickupReach);
        for (var picked = 0; picked < 12; picked++)
        {
            var player = Player();
            // Not with monsters close (they stand over the items, and pick ups neither fight nor drink): the fight first,
            // the items after it.
            DrinkIfNeeded(player);
            if (!_retreating && Enemies(player.Position, 10).Any(m => !IsImmune(player, m)))
                return;
            var inventory = reader.ReadInventory();
            var item = inventory.Items
                .Where(i => i.Location == ItemLocation.Ground && !_unreachableItems.Contains(i.Id) && player.Position.DistanceTo(i.Position) <= range)
                .Where(i => QuestItems.Contains(i.Class) || IsWanted(i, player, inventory))
                // Quest items first (loot picked up before Khalim's Flail took its room).
                .OrderBy(i => QuestItems.Contains(i.Class) || i.IsQuestItem ? 0 : 1)
                .ThenBy(i => player.Position.DistanceTo(i.Position))
                .FirstOrDefault();
            if (item is null)
                return;

            var step = Step;
            if (player.Position.DistanceTo(item.Position) > 3)
                WalkTo(GridHere(), item.Position, arriveWithin: 2, fight: false);
            Step = $"{step} (picking up {item.Class})";
            if (QuestItems.Contains(item.Class) || item.IsQuestItem)
                MakeRoomFor(item.Info?.InventoryWidth ?? 1, item.Info?.InventoryHeight ?? 1, dropKept: item.IsQuestItem);

            // The item clicked through the game's memory (see ClickTargets).
            var clicked = Clicks.Click("Item", UnitType.Item, item.Id, item.Position, null, (0, -5));

            // Gold is small and not always reported under the cursor: a plain low click on it (a miss only walks a step).
            if (!clicked && item.Class == ItemId.Gold)
            {
                Aim(Player().Position, item.Position, 5);
                input.LeftClick();
                clicked = true;
            }

            var deadline = DateTime.UtcNow.AddSeconds(2);
            while (clicked && DateTime.UtcNow < deadline && reader.ReadInventory().Items.Any(i => i.Id == item.Id && i.Location == ItemLocation.Ground))
                Thread.Sleep(100);
            Step = step;
            if (!clicked || reader.ReadInventory().Items.Any(i => i.Id == item.Id && i.Location == ItemLocation.Ground))
            {
                // Items lying on top of each other: the click can take the other one. Three tries, then leave it.
                _pickTries[item.Id] = _pickTries.GetValueOrDefault(item.Id) + 1;
                if (clicked && _pickTries[item.Id] < 3)
                    continue;
                // (A quest item is tried again on the next pick up, never given up on.)
                if (!QuestItems.Contains(item.Class) && !item.IsQuestItem)
                    _unreachableItems.Add(item.Id);
                else
                {
                    _pickTries.Remove(item.Id);
                    Failure($"Could not pick up {item.Class} at {item.Position}; trying again later.");
                    return;
                }
                Failure($"Could not pick up {item.Class} at {item.Position} ({(clicked ? "clicked, but it stayed" : "never under the cursor")}).");
            }
            else
                Log($"Picked up {(item.Quality is ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique ? item.Quality + " " : "")}{item.Class}.");
        }
    }
}
