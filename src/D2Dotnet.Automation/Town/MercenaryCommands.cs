using D2Dotnet.Automation.Steps.Commands;

namespace D2Dotnet.Automation.Town;

/// <summary>The mercenary of her plan hired, or hers resurrected: true when it left her without one for want of gold (the visit's sale may bring it).</summary>
public sealed record HireMercenary : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "hiring or reviving the mercenary";
}

/// <summary>The mercenary hired with the gold the visit's sale brought: true when it went without for want of gold again.</summary>
public sealed record HireWithSaleGold : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "hiring the mercenary with the sale's gold";
}

/// <summary>The mercenary's upgrades put on him.</summary>
public sealed record GearMercenary : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "gearing the mercenary";
}

/// <summary>The commands run by <see cref="MercenaryService"/>.</summary>
public static class MercenaryServiceHandler
{
    /// <summary>Hires.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(HireMercenary command, MercenaryService service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.HireMercenaryAsync(ui, cancellationToken);
    }

    /// <summary>Hires.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(HireWithSaleGold command, MercenaryService service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.HireWithSaleGoldAsync(ui, cancellationToken);
    }

    /// <summary>Gears him.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(GearMercenary command, MercenaryService service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.GearMercenaryAsync(ui, cancellationToken);
    }
}
