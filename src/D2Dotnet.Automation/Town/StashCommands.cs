using D2Dotnet.Game;
using D2Dotnet.Automation.Steps.Commands;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Town;

/// <summary>The stash opened on its personal tab, the inventory beside it: true when it opened.</summary>
public sealed record OpenStash : ITellsPanel, ITimed
{
    /// <inheritdoc/>
    public string Doing => "opening the stash";

    /// <inheritdoc/>
    // (A walk to the bank from anywhere in town and the click: some 3 s at most when nothing is in the way.)
    public TimeSpan Budget => TimeSpan.FromSeconds(3);
}

/// <summary>Stashed items taken into their bag (runes for a runeword, gear to wear, gems for the cube): true when all came.</summary>
/// <param name="Items">What to take, as read from the stash.</param>
/// <param name="Why">What they are for, in a player's words ("to wear", "for Spirit").</param>
public sealed record TakeFromStash(IReadOnlyList<Item> Items, string Why) : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => Items.Count == 1 ? $"taking an item from the stash {Why}" : $"taking {Items.Count} items from the stash {Why}";
}

/// <summary>The stashed unique and set items, and what the character wore before, that are now of use, taken into their bag to be worn.</summary>
public sealed record TakeStashedUpgrades : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "taking upgrades from the stash";
}

/// <summary>
/// The carried unique and set items of no use now, gear for later, what the character has just replaced, and the runes and gems put
/// in the stash instead of being sold or dropped; what was parked for a swap carried again.
/// </summary>
public sealed record StoreTreasures : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "putting treasures in the stash";
}

/// <summary>
/// The same as <see cref="StoreTreasures"/>, the items of <paramref name="But"/> left carried (a swap's); nothing in the
/// stash makes way for them.
/// </summary>
/// <param name="But">What stays in the bag.</param>
public sealed record StoreTreasuresBut(IReadOnlySet<UnitId> But) : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "putting treasures in the stash";
}

/// <summary>
/// The bag cleared once the runewords are made: the treasures, and the bases no runeword was made in yet, put in the
/// stash. True when something came out of the stash to be sold, a better one in its place.
/// </summary>
public sealed record ClearBag : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "clearing the bag into the stash";
}

/// <summary>
/// Room in the bag for all of <paramref name="Incoming"/> at once, carried items other than those of
/// <paramref name="Keep"/> parked in the stash, the biggest first: true when the bag has room for them all.
/// </summary>
/// <param name="Incoming">What is to come into the bag, together.</param>
/// <param name="Keep">What stays in the bag in any case.</param>
public sealed record ParkInStash(IReadOnlyList<Item> Incoming, IReadOnlySet<UnitId> Keep) : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "making room in the bag";
}

/// <summary>What <see cref="ParkInStash"/> parked carried again, the biggest first, as far as the bag has room.</summary>
public sealed record ReturnParked : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "taking back what was parked in the stash";
}

/// <summary>The best charms of all the character owns carried, the ones they take the place of kept in the stash.</summary>
public sealed record CarryBestCharms : ITellsPanel
{
    /// <inheritdoc/>
    public string Doing => "choosing which charms to carry";
}

/// <summary>The stash's commands, each run by <see cref="StashService"/>, whose layout and parked items they use.</summary>
public static class StashHandler
{
    /// <summary>Opens the stash.</summary>
    /// <param name="command">The command.</param>
    /// <param name="stash">The stash.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(OpenStash command, StashService stash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(stash);
        return stash.OpenStashAsync(cancellationToken);
    }

    /// <summary>Takes the items.</summary>
    /// <param name="command">The command.</param>
    /// <param name="stash">The stash.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(TakeFromStash command, StashService stash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(stash);
        return stash.TakeAsync(command.Items, command.Why, cancellationToken);
    }

    /// <summary>Takes the upgrades.</summary>
    /// <param name="command">The command.</param>
    /// <param name="stash">The stash.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(TakeStashedUpgrades command, StashService stash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(stash);
        return stash.TakeUpgradesAsync(cancellationToken);
    }

    /// <summary>Stores the treasures.</summary>
    /// <param name="command">The command.</param>
    /// <param name="stash">The stash.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(StoreTreasures command, StashService stash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(stash);
        return stash.StoreTreasuresAsync(cancellationToken);
    }

    /// <summary>Stores the treasures but those named.</summary>
    /// <param name="command">The command.</param>
    /// <param name="stash">The stash.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(StoreTreasuresBut command, StashService stash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(stash);
        return stash.StoreAsync(command.But, also: null, cancellationToken);
    }

    /// <summary>Clears the bag.</summary>
    /// <param name="command">The command.</param>
    /// <param name="stash">The stash.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(ClearBag command, StashService stash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(stash);
        return stash.ClearBagAsync(cancellationToken);
    }

    /// <summary>Parks what is in the way.</summary>
    /// <param name="command">The command.</param>
    /// <param name="stash">The stash.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(ParkInStash command, StashService stash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(stash);
        return stash.ParkForAsync(command.Incoming, command.Keep, cancellationToken);
    }

    /// <summary>Carries the best charms.</summary>
    /// <param name="command">The command.</param>
    /// <param name="stash">The stash.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(CarryBestCharms command, StashService stash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(stash);
        return stash.CarryBestCharmsAsync(cancellationToken);
    }

    /// <summary>Carries the parked items again.</summary>
    /// <param name="command">The command.</param>
    /// <param name="stash">The stash.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(ReturnParked command, StashService stash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(stash);
        return stash.ReturnParkedAsync(cancellationToken);
    }
}
