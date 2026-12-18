namespace D2Dotnet.Automation.Items;

// Stage 69 (step 11) of the architecture's migration: the cursor emptied at the start of a walk, which the walk asked of the
// SampleBot's bot through ILegacyWalk.ClearCursorAsync (Bot.ClearCursorAsync, the InventoryKeeper's). A role, so the
// walk's tests note it rather than read the inventory.

/// <summary>Puts down whatever is on the cursor.</summary>
/// <remarks>
/// Default <see cref="InventoryKeeper"/>. Register one of your own before <c>AddD2Automation</c>, and every
/// consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/ItemRoles.cs" region="ICursorClearer"/></example>
public interface ICursorClearer
{
    /// <summary>Puts an item held on the cursor back in the inventory (the first free place it fits), or drops it when none.</summary>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task ClearCursorAsync(CancellationToken cancellationToken = default);
}
