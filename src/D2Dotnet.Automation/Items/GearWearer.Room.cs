using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// The room for what comes off, seen to before anything is put on.
public sealed partial class GearWearer
{
    /// <summary>The loot in the bag sold at the town's vendor, when what comes off needs its room; null: none is.</summary>
    public Func<GameUi, CancellationToken, Task>? SellLoot { get; init; }

    /// <summary>
    /// What she wears that comes off when <paramref name="upgrade"/> goes on in place of <paramref name="replaced"/>: with it,
    /// for a two-handed weapon her shield, and for a shield her two-handed weapon (the game puts that one in the bag by itself,
    /// and refuses the swap when it has no room there).
    /// </summary>
    /// <param name="rules">The gear rules: what slot each takes.</param>
    /// <param name="upgrade">What is put on.</param>
    /// <param name="replaced">What is in its slot, or null.</param>
    /// <param name="equipped">What she wears.</param>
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
        ArgumentNullException.ThrowIfNull(incoming);
        var bag = ItemGrid.Inventory(carried);
        foreach (var item in incoming)
        {
            var (width, height) = ItemGrid.SizeOf(item);
            if (bag.FreePlace(width, height) is not { } place)
                return false;
            bag = bag.Occupy(place.X, place.Y, width, height);
        }

        return true;
    }

    // The same, with the bag laid out anew for one thing when that gives it a place.
    private bool Fits(IReadOnlyList<Item> carried, IReadOnlyList<Item> incoming) =>
        HasRoom(carried, incoming) || Mover is not null && incoming is [var one] && ItemGrid.SizeOf(one) is var (width, height)
            && Packing.ItemPacking.RoomInBag(carried, width, height) is not null;

    // The same for several taken one after the other, the bag laid out anew for each as the stash service does.
    private bool FitAll(IReadOnlyList<Item> carried, IReadOnlyList<Item> incoming)
    {
        if (Mover is null)
            return HasRoom(carried, incoming);
        var bag = carried.ToList();
        foreach (var item in incoming)
        {
            var (width, height) = ItemGrid.SizeOf(item);
            if (Packing.ItemPacking.RoomInBag(bag, width, height) is not { } room)
                return false;
            foreach (var move in room.Moves)
                bag[bag.FindIndex(i => i.Id == move.Item.Id)] = move.Item with { Position = new Point(move.To.X, move.To.Y) };
            bag.Add(item with { Location = ItemLocation.Inventory, Position = new Point(room.Place.X, room.Place.Y) });
        }

        return true;
    }

    // What was put in the stash to make room for a swap and belongs in the bag (a runeword's base): taken back after it.
    private readonly HashSet<UnitId> _putAway = [];

    // The set's pieces being worn one by one: none of them is put away for another.
    private HashSet<UnitId> _group = [];

    /// <summary>A new game: its unit ids are other items.</summary>
    public void ForgetGame()
    {
        _putAway.Clear();
        _group.Clear();
    }

    // Room in the bag for what `room` asks: with too little, what she keeps goes to the stash, then the loot is sold, then the
    // rest of the gear goes to the stash too; never the items of `swap`. False when there is still too little: nothing is put on.
    // (14 December 2026: her two-handed Spirit made, two helms in the bag and no place for the shield: the game refused it.)
    private async Task<bool> MakeRoomAsync(GameUi ui, IReadOnlyList<Item> swap, IReadOnlyList<Item> off, Func<bool> room, CancellationToken cancellationToken)
    {
        if (room())
            return true;
        static string Named(IEnumerable<Item> items) => string.Join(" and the ", items.Select(i => i.Info?.Name?.Trim() ?? i.Class.ToString()));
        Log(_logger, off.Count == 0 ? $"No room in the bag for the {Named(swap)} from the stash: the bag cleared first."
            : $"No room in the bag for the {Named(off)} coming off for the {Named(swap)}: the bag cleared first.");
        var keep = swap.Select(i => i.Id).Concat(_group).ToHashSet();
        await _stash.StoreAsync(keep, also: null, cancellationToken).ConfigureAwait(false);
        if (!room() && SellLoot is { } sell)
            await sell(ui, cancellationToken).ConfigureAwait(false);
        if (!room())
        {
            var before = Carried();
            await _stash.StoreAsync(keep, also: i => _rules.SlotOf(i) != GearSlot.None && !i.IsQuestItem, cancellationToken).ConfigureAwait(false);
            _putAway.UnionWith(before.Select(i => i.Id).Except(Carried().Select(i => i.Id)));
        }

        if (room())
            return true;
        _roles.Proof.Failure($"No room for the {Named(off.Count == 0 ? swap : off)} with all that can go out of the bag: the {Named(swap)} not worn yet.");
        return false;
    }

    private async Task TakeBackAsync(CancellationToken cancellationToken)
    {
        if (_putAway.Count == 0)
            return;
        var back = _reader.ReadInventory().Items.Where(i => i.Location is ItemLocation.Stash or ItemLocation.SharedStash && _putAway.Contains(i.Id) && _rules.IsBase(i)).ToList();
        _putAway.Clear();
        await _stash.TakeAsync(back, "put away for the swap", cancellationToken).ConfigureAwait(false);
    }
}
