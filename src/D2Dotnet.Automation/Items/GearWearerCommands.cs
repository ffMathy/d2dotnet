using D2Dotnet.Automation.Steps.Commands;

namespace D2Dotnet.Automation.Items;

/// <summary>What the character carries that is better than what the character wears put on, the mercenary's given to them.</summary>
public sealed record WearUpgrades : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "putting on their upgrades";
}

/// <summary>A weapon and a shield worth more together than one two-handed (or the other way round) put on: true when they were.</summary>
public sealed record WearPair : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "putting on a weapon and shield together";
}

/// <summary>Set items worth more worn together put on, those in the stash taken out: true when they were.</summary>
public sealed record WearSetGroup : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "putting on a set together";
}

/// <summary>The weapon swap given what it is for (the Lower Resistance wand): true when something was put on.</summary>
public sealed record WearOnSwap : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "putting a wand on the weapon swap";
}

/// <summary>Their other hands taken in use (the weapon swap's key), the inventory or a shop open or not: true when they were.</summary>
public sealed record SwapHands : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "changing to their other weapons";
}

/// <summary>A carried stack of javelins (or throwing axes, knives) put in hand for one thrown to its end: true when it was.</summary>
public sealed record WearSpareThrows : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "taking the spare javelins in hand";
}

/// <summary>The commands run by <see cref="GearWearer"/>.</summary>
public static class GearWearerHandler
{
    /// <summary>Swaps them.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(SwapHands command, GearWearer service, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.ChangeHandsAsync(cancellationToken);
    }

    /// <summary>Wears it.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(WearSpareThrows command, GearWearer service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.WearSpareThrowsAsync(ui, cancellationToken);
    }

    /// <summary>Wears them.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(WearUpgrades command, GearWearer service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.WearUpgradesAsync(ui, cancellationToken);
    }

    /// <summary>Wears them.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(WearPair command, GearWearer service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.WearPairAsync(ui, cancellationToken);
    }

    /// <summary>Wears them.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(WearSetGroup command, GearWearer service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.WearSetGroupAsync(ui, cancellationToken);
    }

    /// <summary>Wears it.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(WearOnSwap command, GearWearer service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.WearOnSwapAsync(ui, cancellationToken);
    }
}
