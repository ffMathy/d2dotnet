using D2Dotnet.Automation.Steps.Commands;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Town;

/// <summary>Their loot sold at the smith for gold (for a repair the character cannot pay): how much gold it brought.</summary>
public sealed record SellLootToSmith : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "selling loot to the smith";
}

/// <summary>The items sold in the shop that is open.</summary>
/// <param name="Items">What to sell.</param>
public sealed record SellItems(IReadOnlyList<Item> Items) : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => Items.Count == 1 ? "selling an item" : $"selling {Items.Count} items";
}

/// <summary>The commands run by <see cref="LootSale"/>.</summary>
public static class LootSaleHandler
{
    /// <summary>Sells to the smith.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<int> Handle(SellLootToSmith command, LootSale service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.SellLootToSmithAsync(ui, cancellationToken);
    }

    /// <summary>Sells them.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(SellItems command, LootSale service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.SellInOpenShopAsync(ui, command.Items, cancellationToken: cancellationToken);
    }
}
