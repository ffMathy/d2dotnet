using D2Dotnet.Automation.Steps.Commands;

namespace D2Dotnet.Automation.Town;

/// <summary>Runes and gems combined in the Horadric Cube while the stash is full, and the cube's upgrades made.</summary>
public sealed record UpgradeInCube : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "combining runes and gems in the cube";
}

/// <summary>The commands run by <see cref="CubeUpgrades"/>.</summary>
public static class CubeUpgradesHandler
{
    /// <summary>Upgrades.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(UpgradeInCube command, CubeUpgrades service, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.RunAsync(cancellationToken);
    }
}
