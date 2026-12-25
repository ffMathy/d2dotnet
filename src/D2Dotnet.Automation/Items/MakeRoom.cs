using D2Dotnet.Automation.Steps.Commands;

namespace D2Dotnet.Automation.Items;

// (Was the role IRoomMaker, 18 December 2026: the room made is an action, a command; what goes first is the
// InventoryKeeper's decision, GivenUpFor.)

/// <summary>Room made in their bag: carried items dropped at their feet, the cheapest first, until an item of the size fits.</summary>
/// <param name="Width">The item's width, in cells.</param>
/// <param name="Height">The item's height, in cells.</param>
/// <param name="DropKept">Kept items (runes, gems, keys) may go too: for a quest item.</param>
/// <param name="KeepPotions">No potion goes.</param>
/// <example><code source="../../../docs/samples/Roles/ItemRoles.cs" region="MakeRoom"/></example>
public sealed record MakeRoom(int Width, int Height, bool DropKept = false, bool KeepPotions = false) : ITellsPanel
{
    /// <summary>Nothing goes but healing and mana potions of their bag, which every shop sells: for a small find worth more than they are.</summary>
    public bool SparePotionsOnly { get; init; }

    /// <inheritdoc/>
    public string Doing => "making room in the bag";
}

/// <summary>Makes the room for <see cref="MakeRoom"/>.</summary>
public static class MakeRoomHandler
{
    /// <summary>Makes it.</summary>
    /// <param name="command">The command.</param>
    /// <param name="keeper">What the character carries, and what goes first.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(MakeRoom command, InventoryKeeper keeper, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(keeper);
        return keeper.MakeRoomForAsync(command.Width, command.Height, command.DropKept, command.KeepPotions, command.SparePotionsOnly, cancellationToken);
    }
}
