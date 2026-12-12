using D2Dotnet.Automation.World;
using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

internal sealed partial class Bot
{
    // Stage 69 (step 4) of docs/architecture.md: ClearCursorAsync, SwapPlace, MakeRoomForAsync (its cost table),
    // LowestDurability and HasItem moved verbatim to the library's Items.InventoryKeeper (with Bot.Portals' KeysCarried
    // and TownPortals). Forwarders while the seams and the SampleBot's files call them.

    /// <summary>What she carries and the room for more (stage 69: the library's InventoryKeeper, hand-built: it takes the pick-up and the sell policy).</summary>
    public D2Dotnet.Automation.Items.InventoryKeeper InventoryKeeper => field ??= new(reader, data, input, Clock, InventoryUi, Ui, Player, ScreenAim,
        new Lazy<D2Dotnet.Automation.Interaction.LootCollector>(() => Loot), Selling, new BotLogger<D2Dotnet.Automation.Items.InventoryKeeper>());

    /// <summary>
    /// Puts an item held on the cursor back in the inventory (the first free place it fits), or drops it when none
    /// (the InventoryKeeper's).
    /// </summary>
    public Task ClearCursorAsync(CancellationToken cancellationToken = default) => InventoryKeeper.ClearCursorAsync(cancellationToken: cancellationToken);

    /// <summary>Drops carried items at her feet until an item of the size fits (the InventoryKeeper's).</summary>
    public Task MakeRoomForAsync(int width, int height, bool dropKept = false, bool keepPotions = false, CancellationToken cancellationToken = default) =>
        InventoryKeeper.MakeRoomForAsync(width, height, dropKept, keepPotions, cancellationToken: cancellationToken);

    /// <summary>The worn items' lowest durability, as a share of their maximum (the InventoryKeeper's).</summary>
    public double LowestDurability() => InventoryKeeper.LowestDurability();

    /// <summary>True when the player carries an item of the class (the InventoryKeeper's).</summary>
    public bool HasItem(ItemId item) => InventoryKeeper.HasItem(item);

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
