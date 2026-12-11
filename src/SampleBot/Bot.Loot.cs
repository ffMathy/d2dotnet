using D2Dotnet.Automation.World;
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
    // (Stage 33: the LootCollector's, a forwarder until stage 69.)
    public void IgnoreItem(UnitId id) => Loot.Ignore(id);

    public async Task ClearCursorAsync(CancellationToken cancellationToken = default)
    {
        if (reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is not { } held)
            return;
        Log($"Holding {held.Class}: putting it back.");
        await InventoryPanel.OpenAsync(this, cancellationToken: cancellationToken);
        if (InventoryPanel.FreePlace(reader.ReadInventory().Items, held.Info?.InventoryWidth ?? 1, held.Info?.InventoryHeight ?? 1) is { } place)
        {
            Ui.ClickRightPanel(InventoryPanel.CentreOfCells(place, held.Info?.InventoryWidth ?? 1, held.Info?.InventoryHeight ?? 1));
            await Clock.DelayAsync(TimeSpan.FromMilliseconds(300), "ClearCursor", cancellationToken);
        }

        // No room for a quest item: swapped in for one droppable item (a place it covers that only item), which then
        // goes to the ground in its stead (a transmuted Horadric Staff was dropped in town).
        if (reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Cursor) && (held.IsQuestItem || ItemRules.IsTreasure(held))
            && SwapPlace(held) is { } swap)
        {
            Ui.ClickRightPanel(InventoryPanel.CentreOfCells(swap.Cell, held.Info?.InventoryWidth ?? 1, held.Info?.InventoryHeight ?? 1));
            await Clock.DelayAsync(TimeSpan.FromMilliseconds(400), "ClearCursor", cancellationToken);
            Log($"No room for {held.Class}: swapped it in for {swap.Out.Class}.");
            if (reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is { } now)
            {
                held = now;
                Loot.Ignore(now.Id);
            }
        }

        await InventoryPanel.CloseAsync(this, cancellationToken: cancellationToken);
        if (reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Cursor))
        {
            // No room: drop it at the player's feet.
            Aim(Player().Position, Player().Position, aimHeight: 0);
            input.LeftClick();
            await Clock.DelayAsync(TimeSpan.FromMilliseconds(300), "ClearCursor", cancellationToken);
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
        var grid = ItemGrid.Inventory(inventory.Items);
        bool Droppable(Item i) => !ItemRules.IsKept(i) && !(ItemRules.IsSupply(i) && !i.IsPotion) && !Selling.IsGoodCharm(i, player);
        ((int X, int Y) Cell, Item Out)? best = null;
        foreach (var (x, y) in grid.Positions(width, height))
        {
            var under = grid.Covering(x, y, width, height);
            if (under is [var only] && Droppable(only)
                && (best is null || (Selling.IsToSell(only, player, equipped) && !Selling.IsToSell(best.Value.Out, player, equipped))))
                best = ((x, y), only);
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
    public async Task MakeRoomForAsync(int width, int height, bool dropKept = false, bool keepPotions = false, CancellationToken cancellationToken = default)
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
                : Selling.IsGoodCharm(i, player) ? 25
                : ItemRules.IsKept(i) ? 30
                : Selling.IsToSell(i, player, equipped) ? 1
                : keepPotions && i.IsPotion ? null
                : i.IsRejuvenationPotion ? 20
                : i.IsPotion ? 3 : 2;
            // The place whose items cost least to give up (dropping single cells here and there never made a 2x2 hole:
            // eight potions went, three rejuvenations among them, and the tome still did not fit): its items go, the
            // cheapest first, until the place is free.
            var grid = ItemGrid.Inventory(carried);
            IReadOnlyList<Item>? cheapest = null;
            var cheapestCost = double.MaxValue;
            foreach (var (x, y) in grid.Positions(width, height))
            {
                var under = grid.Covering(x, y, width, height);
                var costs = under.Select(Cost).ToList();
                if (costs.Any(c => c is null) || costs.Sum(c => c!.Value) is var total && total >= cheapestCost)
                    continue;
                cheapest = under;
                cheapestCost = total;
            }

            var drop = cheapest?.OrderBy(Cost).FirstOrDefault();
            if (drop is null)
                return;
            await InventoryPanel.OpenAsync(this, cancellationToken: cancellationToken);
            Ui.ClickRightPanel(InventoryPanel.CentreOf(drop));
            var deadline = DateTime.UtcNow.AddSeconds(2);
            while (DateTime.UtcNow < deadline && !reader.ReadInventory().Items.Any(i => i.Id == drop.Id && i.Location == ItemLocation.Cursor))
                await Clock.DelayAsync(TimeSpan.FromMilliseconds(100), "MakeRoomFor", cancellationToken);
            await InventoryPanel.CloseAsync(this, cancellationToken: cancellationToken);
            Aim(Player().Position, Player().Position, aimHeight: 0);
            input.LeftClick();
            await Clock.DelayAsync(TimeSpan.FromMilliseconds(400), "MakeRoomFor", cancellationToken);
            Loot.Ignore(drop.Id);
            Log($"Dropped {drop.Class} to make room for a {width}x{height} item.");
        }
    }

    /// <summary>The worn items' lowest durability, as a share of their maximum (1 when nothing wears out).</summary>
    // (Measured by D2Dotnet.Game.InventoryExtensions.LowestDurability over one read of the inventory, stage 11; it was
    // read twice, once for a broken item and once for the rest.)
    // (Stage 47: or the share of throws left in the javelins in her hands, which the smith's repair fills again.)
    public double LowestDurability()
    {
        var inventory = reader.ReadInventory();
        return Math.Min(inventory.LowestDurability(), D2Dotnet.Automation.Items.WeaponSkills.ThrowsLeft(data, inventory.Items));
    }

    /// <summary>True when the player carries an item of the class (inventory, belt or cursor).</summary>
    public bool HasItem(ItemId item) =>
        reader.ReadInventory().Items.Any(i => i.Class == item && i.Location is ItemLocation.Inventory or ItemLocation.Cursor or ItemLocation.Equipped);

    // ---- Picking up ----

    // Stage 33 of docs/architecture.md: the pick-up (PickUpNearby, RecoverQuestItems, QuestItems, with the items left for
    // good, _unreachableItems, and the tries at each, _pickTries) moved verbatim to the library's Interaction.LootCollector;
    // IsWanted is its DefaultPickupPolicy (pure: a valuable find with no room is NeedsRoom) and the selling trip it started
    // the Town.TownTripCheck's, asked at the same moment (with _nextSellingTrip). Forwarders until stage 69.

    // What the bot picks up (the golden IsWanted tests ask it): the LootCollector's.
    private async Task<bool> IsWantedAsync(Item item, MainPlayer player, Inventory inventory, CancellationToken cancellationToken) => await Loot.IsWantedAsync(item, player, inventory, cancellationToken: cancellationToken);

    /// <summary>Quest items the bot picks up too (the Scroll of Inifuss, the Horadric Malus...).</summary>
    public HashSet<ItemId> QuestItems => Loot.QuestItems;

    /// <summary>
    /// Walks to the quest items lying on the ground in sight (a Horadric Staff dropped for want of room) and picks them
    /// up: a quest item left lying is lost with the game.
    /// </summary>
    public Task RecoverQuestItemsAsync(CancellationToken cancellationToken = default) => Loot.RecoverQuestItemsAsync(cancellationToken: cancellationToken);

    /// <summary>Picks up the potions, gold and quest items on the ground within <paramref name="range"/>, nearest first.</summary>
    public Task PickUpNearbyAsync(int range = 15, CancellationToken cancellationToken = default) => Loot.PickUpNearbyAsync(range, cancellationToken: cancellationToken);
}
