using D2Dotnet.Automation.Steps.Commands;

namespace D2Dotnet.Automation.Town;

/// <summary>Potions bought and put in the belt when it runs short.</summary>
public sealed record TopUpPotions : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "topping up the belt";
}

/// <summary>The belt's mana columns drunk empty where healing potions should stand.</summary>
public sealed record FreeBeltForHealing : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "freeing the belt for healing potions";
}

/// <summary>The commands run by <see cref="BeltStocker"/>.</summary>
public static class BeltStockerHandler
{
    /// <summary>Tops it up.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(TopUpPotions command, BeltStocker service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.TopUpPotionsAsync(ui, cancellationToken);
    }

    /// <summary>Frees it.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(FreeBeltForHealing command, BeltStocker service, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.FreeBeltForHealingAsync(cancellationToken);
    }
}
