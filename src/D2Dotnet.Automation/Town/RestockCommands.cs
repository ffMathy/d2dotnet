using D2Dotnet.Automation.Steps.Commands;

namespace D2Dotnet.Automation.Town;

/// <summary>The restock plan's potions, scrolls and tomes bought.</summary>
public sealed record BuyPotions : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "buying potions and scrolls";
}

/// <summary>Keys bought at the town's key vendor when the character wants them.</summary>
public sealed record BuyKeys : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "buying keys";
}

/// <summary>Rejuvenation potions made in the Horadric Cube from the potions carried and a gem.</summary>
public sealed record CubeRejuvenations : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "making rejuvenation potions in the cube";
}

/// <summary>The commands run by <see cref="RestockService"/>.</summary>
public static class RestockServiceHandler
{
    /// <summary>Buys them.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(BuyPotions command, RestockService service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.BuyPotionsAsync(ui, cancellationToken);
    }

    /// <summary>Buys them.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(BuyKeys command, RestockService service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.BuyKeysAtKeyVendorAsync(ui, cancellationToken);
    }

    /// <summary>Makes them.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(CubeRejuvenations command, RestockService service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.CubeRejuvenationsAsync(ui, cancellationToken);
    }
}
