using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// The room for what comes off, seen to before anything is put on.
public sealed partial class GearWearer
{
    /// <summary>
    /// What the character wears that comes off when <paramref name="upgrade"/> goes on in place of <paramref name="replaced"/>: with it,
    /// for a two-handed weapon their shield, and for a shield their two-handed weapon (the game puts that one in the bag by itself,
    /// and refuses the swap when it has no room there).
    /// </summary>
    /// <param name="rules">The gear rules: what slot each takes.</param>
    /// <param name="upgrade">What is put on.</param>
    /// <param name="replaced">What is in its slot, or null.</param>
    /// <param name="equipped">What the character wears.</param>
    public static IReadOnlyList<Item> ComesOff(GearEvaluator rules, Item upgrade, Item? replaced, IEnumerable<Item> equipped)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(upgrade);
        var slot = rules.SlotOf(upgrade);
        var other = equipped.Where(e => !WeaponSkills.IsOnSwap(e) && e.Id != replaced?.Id
            && (slot == GearSlot.Weapon && upgrade.Info?.IsTwoHanded == true ? rules.SlotOf(e) == GearSlot.Shield
                : slot == GearSlot.Shield && rules.SlotOf(e) == GearSlot.Weapon && e.Info?.IsTwoHanded == true));
        return [.. other, .. replaced is null ? Array.Empty<Item>() : [replaced]];
    }

    /// <summary>True when all of <paramref name="incoming"/> have a place in the bag beside <paramref name="carried"/>.</summary>
    /// <param name="carried">What stays in the bag.</param>
    /// <param name="incoming">What is put in it, in that order.</param>
    public static bool HasRoom(IEnumerable<Item> carried, IEnumerable<Item> incoming)
    {
        ArgumentNullException.ThrowIfNull(carried);
        return InventoryRoom.FitsAll([.. carried], incoming);
    }

    // The same, with the bag laid out anew for one thing when that gives it a place.
    private bool Fits(IReadOnlyList<Item> carried, IReadOnlyList<Item> incoming) =>
        HasRoom(carried, incoming) || Mover is not null && incoming is [var one] && ItemGrid.SizeOf(one) is var (width, height)
            && Packing.ItemPacking.RoomInBag(carried, width, height) is not null;

    // The same for several taken one after the other, the bag laid out anew for each as the stash service does.
    private bool FitAll(IReadOnlyList<Item> carried, IReadOnlyList<Item> incoming) =>
        Mover is null ? HasRoom(carried, incoming) : InventoryRoom.FitsLaidOut(carried, incoming);

    // The set's pieces being worn one by one: none of them is put away for another.
    private HashSet<UnitId> _group = [];

    /// <summary>A new game: its unit ids are other items.</summary>
    public void ForgetGame()
    {
        _group.Clear();
    }

    // Room in the bag for what `room` asks: with too little, what the character keeps goes to the stash, then the loot is sold, then the
    // rest of the gear goes to the stash too; never the items of `swap`. False when there is still too little: nothing is put on.
    // (14 December 2026: their two-handed Spirit made, two helms in the bag and no place for the shield: the game refused it.)
    private async Task<bool> MakeRoomAsync(GameUi ui, IReadOnlyList<Item> swap, IReadOnlyList<Item> off, Func<bool> room, CancellationToken cancellationToken)
    {
        if (room())
            return true;
        static string Named(IEnumerable<Item> items) => string.Join(" and the ", items.Select(i => i.Info?.Name?.Trim() ?? i.Class.ToString()));
        Log(_logger, off.Count == 0 ? $"No room in the bag for the {Named(swap)} from the stash: the bag cleared first."
            : $"No room in the bag for the {Named(off)} coming off for the {Named(swap)}: the bag cleared first.");
        var keep = swap.Select(i => i.Id).Concat(_group).ToHashSet();
        await _bus.InvokeAsync(new StoreTreasuresBut(keep), cancellationToken).ConfigureAwait(false);
        // (The loot in the bag sold at the town's vendor, when what comes off needs its room.)
        if (!room())
        {
            await _bus.InvokeAsync(new SellLoot(), cancellationToken).ConfigureAwait(false);
            await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        // (Still too little: what else the character carries parked in the stash for the swap, carried again after it.)
        if (!room())
            await _bus.InvokeAsync<bool>(new ParkInStash(off.Count == 0 ? swap : off, keep), cancellationToken).ConfigureAwait(false);

        if (room())
            return true;
        _roles.Proof.Failure($"No room for the {Named(off.Count == 0 ? swap : off)} with all that can go out of the bag: the {Named(swap)} not worn yet.");
        return false;
    }

    private Task TakeBackAsync(CancellationToken cancellationToken) => _bus.InvokeAsync(new ReturnParked(), cancellationToken);
}
