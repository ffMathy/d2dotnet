using D2Dotnet.Automation.Steps.Commands;

namespace D2Dotnet.Automation.Town;

/// <summary>Their gear repaired at the town's smith, gold brought from the stash or loot sold for it.</summary>
public sealed record RepairGear : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "having their gear repaired";
}

/// <summary>The commands run by <see cref="RepairService"/>.</summary>
public static class RepairServiceHandler
{
    /// <summary>Repairs.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(RepairGear command, RepairService service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.RepairAsync(ui, cancellationToken);
    }
}
