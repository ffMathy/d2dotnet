using D2Dotnet.Automation.Steps.Commands;

namespace D2Dotnet.Automation.Items;

/// <summary>The cube's crafts worth making made, their ingredients taken from the stash: true when one was.</summary>
public sealed record CraftItems : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "crafting in the cube";
}

/// <summary>The commands run by <see cref="ItemCrafter"/>.</summary>
public static class ItemCrafterHandler
{
    /// <summary>Crafts them.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(CraftItems command, ItemCrafter service, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.CraftAsync(cancellationToken);
    }
}
