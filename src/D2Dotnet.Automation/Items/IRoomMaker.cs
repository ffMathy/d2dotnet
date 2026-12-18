using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// Stage 69 (step 13) of the architecture's migration: the room made in the inventory for an item, as the pick-up asks it for a
// quest item (was ILegacyInteraction.MakeRoomForAsync, the SampleBot's InventoryKeeper.MakeRoomForAsync). A small role, as
// ICursorClearer is, so the pick-up's tests note it rather than drop items; the InventoryKeeper implements it.

/// <summary>Room made in the inventory: carried items dropped until an item of a size fits.</summary>
/// <remarks>
/// Default <see cref="InventoryKeeper"/>. Register one of your own before <c>AddD2Automation</c>, and every
/// consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/ItemRoles.cs" region="IRoomMaker"/></example>
public interface IRoomMaker
{
    /// <summary>Drops carried items at her feet until an item of <paramref name="width"/> by <paramref name="height"/> fits.</summary>
    /// <param name="width">The item's width, in cells.</param>
    /// <param name="height">The item's height, in cells.</param>
    /// <param name="dropKept">Kept items may go too (for a quest item).</param>
    /// <param name="keepPotions">Potions stay.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task MakeRoomForAsync(int width, int height, bool dropKept = false, bool keepPotions = false, CancellationToken cancellationToken = default);

    /// <summary>What is given up next for an item of <paramref name="width"/> by <paramref name="height"/> to fit.</summary>
    /// <param name="width">The item's width, in cells.</param>
    /// <param name="height">The item's height, in cells.</param>
    /// <param name="dropKept">Kept items may go too (for a quest item).</param>
    /// <param name="keepPotions">No potion goes.</param>
    /// <returns>The item, or null when it fits already or nothing more may go.</returns>
    Item? GivenUpFor(int width, int height, bool dropKept = false, bool keepPotions = false);
}
