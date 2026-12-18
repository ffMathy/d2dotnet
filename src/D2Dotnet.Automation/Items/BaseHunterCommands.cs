using D2Dotnet.Automation.Steps.Commands;

namespace D2Dotnet.Automation.Items;

/// <summary>The town's shops looked over for a base a runeword wants: true when one was bought.</summary>
/// <param name="Now">Looked over even when they were in this game already.</param>
public sealed record InspectShops(bool Now = false) : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "looking over the shops for bases";
}

/// <summary>Bases hunted for in the shops, the vendors' goods refreshed by leaving and coming back: true when one was bought.</summary>
public sealed record HuntBases : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "hunting a base in the shops";
}

/// <summary>The commands run by <see cref="BaseHunter"/>.</summary>
public static class BaseHunterHandler
{
    /// <summary>Inspects them.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(InspectShops command, BaseHunter service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.InspectShopsAsync(ui, command.Now, cancellationToken);
    }

    /// <summary>Hunts them.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(HuntBases command, BaseHunter service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.HuntBasesAsync(ui, cancellationToken);
    }
}
