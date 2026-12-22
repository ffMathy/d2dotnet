using D2Dotnet.Automation.Steps.Commands;

namespace D2Dotnet.Automation.Items;

/// <summary>Their bag packed so that most of what the character finds still fits.</summary>
public sealed record PackInventory : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "packing their bag";
}

/// <summary>Their stacks of keys merged into one.</summary>
public sealed record MergeKeys : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "merging their keys";
}

/// <summary>A block of their bag kept free for a big find, the cheapest carried items given up for it.</summary>
public sealed record KeepReserve : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "keeping a block free for a big find";
}

/// <summary>The commands run by <see cref="InventoryPacker"/>.</summary>
public static class InventoryPackerHandler
{
    /// <summary>Packs it.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(PackInventory command, InventoryPacker service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.PackInventoryAsync(ui, cancellationToken);
    }

    /// <summary>Merges them.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(MergeKeys command, InventoryPacker service, Steps.Panels.GameUi ui, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.MergeKeysAsync(ui, cancellationToken);
    }

    /// <summary>Keeps it.</summary>
    /// <param name="command">The command.</param>
    /// <param name="service">The service that does it.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(KeepReserve command, InventoryPacker service, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(service);
        return service.KeepReserveAsync(cancellationToken);
    }
}
