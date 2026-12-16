using D2Dotnet.Automation.Items;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Town;

// The stash lent as a buffer: what the bag carries (charms too, which work only carried) parked in it for a while, so
// something wanted from the stash (an outfit's pieces at once) has its room; taken back once that is done.
// (2026-12-16: the Stealth armour, the Magefist and Tearhaunch were her best outfit, the bag full of charms: the armour had
// no room, the gauntlets came out alone and went back in after a walk round the town.)

public sealed partial class StashService
{
    // What is parked in the stash for a while, to be carried again (unit ids: one game's).
    private readonly HashSet<UnitId> _parked = [];

    /// <summary>
    /// Room in the bag for all of <paramref name="incoming"/> at once: when it has too little, carried items other than
    /// those of <paramref name="keep"/>, quest items and her tomes and cube are parked in the stash, the biggest first, until
    /// it has room. <see cref="ReturnParkedAsync"/> carries them again. True when the bag has room for them all.
    /// </summary>
    /// <param name="incoming">What is to come into the bag, together.</param>
    /// <param name="keep">What stays in the bag in any case.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<bool> ParkForAsync(IReadOnlyList<Item> incoming, IReadOnlySet<UnitId> keep, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        ArgumentNullException.ThrowIfNull(keep);
        var bag = Bag();
        if (InventoryRoom.FitsAll(bag, incoming))
            return true;
        if (ToPark(bag, incoming, i => !keep.Contains(i.Id) && MayPark(i)) is not { } park)
        {
            Log(_logger, $"No room in the bag for the {Named(incoming)}, even with all that may go out of it parked in the stash.");
            return false;
        }

        if (!await OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
            return false;
        Log(_logger, $"The {Named(park)} parked in the stash for a while: room in the bag for the {Named(incoming)}.");
        var shown = 0;
        foreach (var item in park)
        {
            if (RoomFor(item, shared: true) is not { } room)
            {
                _roles.Proof.Failure($"No room in the stash to park the {WantedGuard.NameOf(item)}.");
                break;
            }

            shown = await PlaceAsync(item, room, shown, "parked for a while", cancellationToken).ConfigureAwait(false);
            if (_reader.ReadInventory().Items.Any(i => i.Id == item.Id && i.Location is ItemLocation.Stash or ItemLocation.SharedStash))
                _parked.Add(item.Id);
        }

        _roles.Panels.ClosePanels();
        await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        return InventoryRoom.FitsAll(Bag(), incoming);
    }

    /// <summary>
    /// What is parked (<see cref="ParkForAsync"/>) carried again, the biggest first, as far as the bag has room; what has
    /// none waits parked for the next call.
    /// </summary>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task ReturnParkedAsync(CancellationToken cancellationToken = default)
    {
        if (_parked.Count == 0)
            return;
        var bag = Bag();
        var parked = _reader.ReadInventory().Items.Where(i => i.Location is ItemLocation.Stash or ItemLocation.SharedStash && _parked.Contains(i.Id))
            .OrderByDescending(Cells).ToList();
        _parked.IntersectWith(parked.Select(i => i.Id));
        var back = new List<Item>();
        foreach (var item in parked.Where(item => InventoryRoom.FitsAll(bag, [.. back, item])))
            back.Add(item);
        if (back.Count == 0)
        {
            if (parked.Count > 0)
                Log(_logger, $"No room in the bag yet for the parked {Named(parked)}: they wait in the stash.");
            return;
        }

        await TakeAsync(back, "parked for a while, carried again", cancellationToken).ConfigureAwait(false);
        _parked.ExceptWith(back.Select(i => i.Id));
    }

    /// <summary>
    /// What of <paramref name="bag"/> to park, the biggest first, for all of <paramref name="incoming"/> to fit; null when
    /// even all that <paramref name="mayGo"/> allows is not enough.
    /// </summary>
    /// <param name="bag">What she carries.</param>
    /// <param name="incoming">What is to come in, together.</param>
    /// <param name="mayGo">What may be parked.</param>
    public static IReadOnlyList<Item>? ToPark(IReadOnlyList<Item> bag, IReadOnlyList<Item> incoming, Func<Item, bool> mayGo)
    {
        ArgumentNullException.ThrowIfNull(bag);
        ArgumentNullException.ThrowIfNull(incoming);
        ArgumentNullException.ThrowIfNull(mayGo);
        var left = bag.ToList();
        var park = new List<Item>();
        foreach (var item in bag.Where(mayGo).OrderByDescending(Cells))
        {
            if (InventoryRoom.FitsAll(left, incoming))
                break;
            left.Remove(item);
            park.Add(item);
        }

        return InventoryRoom.FitsAll(left, incoming) ? park : null;
    }

    // Not her tomes, her cube or a quest item: she needs them out of town, and they are not hers to lose in the stash.
    private static bool MayPark(Item item) =>
        !item.IsQuestItem && item.Class is not (ItemId.TomeOfTownPortal or ItemId.TomeOfIdentify or ItemId.HoradricCube);

    private List<Item> Bag() => [.. _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory)];

    private static string Named(IEnumerable<Item> items) => string.Join(", ", items.Select(WantedGuard.NameOf));
}
