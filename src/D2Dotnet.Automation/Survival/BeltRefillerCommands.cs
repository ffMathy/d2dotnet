using D2Dotnet.Automation.Steps.Commands;

namespace D2Dotnet.Automation.Survival;

/// <summary>The belt's empty places filled from the potions in their bag: how many were moved.</summary>
public sealed record RefillBelt : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "refilling the belt from the bag";

    /// <summary>The most potions moved, one of each kind wanted in turn: a few with monsters about, as the character stands still meanwhile.</summary>
    public int Most { get; init; } = int.MaxValue;
}

/// <summary>The commands run by <see cref="BeltRefiller"/>.</summary>
public static class BeltRefillerHandler
{
    /// <summary>Refills it.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<int> Handle(RefillBelt command, BeltRefiller service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.RefillBeltAsync(ui, command.Most, cancellationToken);
    }
}
