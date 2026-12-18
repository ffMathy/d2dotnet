using D2Dotnet.Automation.Steps.Commands;

namespace D2Dotnet.Automation.Town;

/// <summary>Gold spent at the town's gambler on what might be an upgrade: true when something was bought.</summary>
public sealed record Gamble : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "gambling";
}

/// <summary>The commands run by <see cref="GambleService"/>.</summary>
public static class GambleServiceHandler
{
    /// <summary>Gambles.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(Gamble command, GambleService service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.GambleAsync(ui, cancellationToken);
    }
}
