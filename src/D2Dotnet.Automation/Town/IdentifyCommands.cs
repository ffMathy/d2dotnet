using D2Dotnet.Automation.Steps.Commands;

namespace D2Dotnet.Automation.Town;

/// <summary>What the character carries unidentified identified, with the tome for a few, at Cain for many.</summary>
public sealed record IdentifyItems : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "identifying their finds";
}

/// <summary>The commands run by <see cref="IdentifyService"/>.</summary>
public static class IdentifyServiceHandler
{
    /// <summary>Identifies them.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(IdentifyItems command, IdentifyService service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.IdentifyAsync(ui, cancellationToken);
    }
}
