using D2Dotnet.Automation.Steps.Commands;

namespace D2Dotnet.Automation.Town;

/// <summary>An empty slot filled from the smith's goods: true when something was bought.</summary>
public sealed record BuyMissingGear : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "buying gear for an empty slot";
}

/// <summary>A better weapon than theirs bought, when their attack swings it: true when one was.</summary>
public sealed record BuyBetterWeapon : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "looking for a better weapon";
}

/// <summary>Their bow's arrows or crossbow's bolts bought when they run low: true when some were.</summary>
public sealed record SeeToAmmunition : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "seeing to their arrows";
}

/// <summary>The commands run by <see cref="GearShopper"/>.</summary>
public static class GearShopperHandler
{
    /// <summary>Buys it.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(BuyMissingGear command, GearShopper service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.BuyMissingGearAsync(ui, cancellationToken);
    }

    /// <summary>Buys it.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(BuyBetterWeapon command, GearShopper service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.BuyBetterWeaponAsync(ui, cancellationToken);
    }

    /// <summary>Buys them.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(SeeToAmmunition command, GearShopper service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.SeeToAmmunitionAsync(ui, cancellationToken);
    }
}
