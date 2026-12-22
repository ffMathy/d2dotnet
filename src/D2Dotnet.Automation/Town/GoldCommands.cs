using D2Dotnet.Automation.Steps.Commands;

namespace D2Dotnet.Automation.Town;

/// <summary>Gold taken from the stash until the character carries what is wanted (the stash's gold does not pay a vendor).</summary>
/// <param name="Wanted">The gold wanted in hand.</param>
public sealed record BringGoldWithinReach(int Wanted) : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "fetching gold from the stash";
}

/// <summary>The gold the character carries beyond what the character keeps in hand put in the stash, where a death does not take it.</summary>
public sealed record StashGold : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "putting gold in the stash";
}

/// <summary>Gold taken out of the stash.</summary>
/// <param name="Amount">How much; null: all the character can carry.</param>
public sealed record WithdrawGold(int? Amount = null) : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "taking gold from the stash";
}

/// <summary>Gold taken out of the stash for the potions, scrolls and repairs of this visit.</summary>
public sealed record WithdrawForPotions : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "taking gold for the purchases";
}

/// <summary>The commands run by <see cref="GoldService"/>.</summary>
public static class GoldServiceHandler
{
    /// <summary>Fetches the gold.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(BringGoldWithinReach command, GoldService service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.BringWithinReachAsync(ui, command.Wanted, cancellationToken);
    }

    /// <summary>Stashes it.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(StashGold command, GoldService service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.StashGoldAsync(ui, cancellationToken);
    }

    /// <summary>Withdraws it.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(WithdrawGold command, GoldService service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.WithdrawGoldAsync(ui, command.Amount, cancellationToken);
    }

    /// <summary>Withdraws it.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(WithdrawForPotions command, GoldService service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.WithdrawForPotionsAsync(ui, cancellationToken);
    }
}
