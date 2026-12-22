using D2Dotnet.Automation.Steps.Commands;

namespace D2Dotnet.Automation.Town;

/// <summary>What the character does not keep sold at the town's buyer, identified first where that pays.</summary>
public sealed record SellLoot : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "selling what the character does not keep";
}

/// <summary>Items sold until their gold reaches the reserve a visit keeps (repairs, potions).</summary>
public sealed record SellForReserve : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "selling for the gold the character keeps in reserve";
}

/// <summary>What is still unidentified (the tome was empty until the scrolls just bought) identified, and sold when not kept.</summary>
public sealed record IdentifyLeftovers : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "identifying what is still unknown";
}

/// <summary>The commands run by <see cref="TownSeller"/>.</summary>
public static class TownSellerHandler
{
    /// <summary>Sells it.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(SellLoot command, TownSeller service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.SellAsync(ui, cancellationToken);
    }

    /// <summary>Sells for the reserve.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(SellForReserve command, TownSeller service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.SellForReserveAsync(ui, cancellationToken);
    }

    /// <summary>Identifies the leftovers.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(IdentifyLeftovers command, TownSeller service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.IdentifyLeftoversAsync(ui, cancellationToken);
    }
}
