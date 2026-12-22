namespace D2Dotnet.Automation.Items;

// Stage 69 (step 14) of the architecture's migration: what the town's services read of what the character carries, which they asked of the
// SampleBot's bot through ILegacyTownServices (HasItem, KeysCarried, TownPortals, LowestDurability: the InventoryKeeper's).
// A small role, as ICursorClearer and IRoomMaker are, so the restock plan's tests give what the character carries without the
// keeper's panels and clicks; the InventoryKeeper implements it.

/// <summary>The counts and checks over what the character carries and wears.</summary>
/// <remarks>
/// Default <see cref="InventoryKeeper"/>. Register one of your own before <c>AddD2Automation</c>, and every
/// consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/ItemRoles.cs" region="ICarriedItems"/></example>
public interface ICarriedItems
{
    /// <summary>True when the player carries an item of the class (inventory, cursor or worn).</summary>
    /// <param name="item">The item's class.</param>
    /// <returns>Whether one is carried.</returns>
    bool HasItem(ItemId item);

    /// <summary>The keys carried (the stacks' quantities).</summary>
    /// <returns>How many keys.</returns>
    int KeysCarried();

    /// <summary>The town portal scrolls carried: the Tome of Town Portal's charges and loose scrolls.</summary>
    /// <returns>How many town portals.</returns>
    int TownPortals();

    /// <summary>The worn items' lowest durability, as a share of their maximum (1 when nothing wears out).</summary>
    /// <returns>The lowest share.</returns>
    double LowestDurability();
}
