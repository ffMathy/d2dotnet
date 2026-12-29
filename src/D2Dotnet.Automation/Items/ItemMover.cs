using D2Dotnet.Automation.Items.Packing;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Items;

/// <summary>
/// Items moved about in the bag, or on the stash page shown, for room: each picked up and put down on cells free at that
/// moment, so that nothing is ever dropped, and one that will not go down goes back to where it lay.
/// </summary>
public sealed partial class ItemMover
{
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly InventoryPanel _inventory;
    private readonly StashPanel _stash;
    private readonly TownServiceRoles _roles;
    private readonly ILogger _logger;

    /// <summary>The moves clicked in the two panels.</summary>
    /// <param name="reader">The items read.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="inventory">The bag's cells.</param>
    /// <param name="stash">The stash's cells.</param>
    /// <param name="roles">The cursor cleared, the panels closed, the failures pictured.</param>
    /// <param name="logger">The log lines.</param>
    public ItemMover(GameReader reader, IGameClock clock, InventoryPanel inventory, StashPanel stash, TownServiceRoles roles, ILogger<ItemMover>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(stash);
        ArgumentNullException.ThrowIfNull(roles);
        (_reader, _clock, _inventory, _stash, _roles) = (reader, clock, inventory, stash, roles);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    // How often the bag is laid out before the room is given up.
    private const int LaidOutAnew = 3;

    /// <summary>
    /// The bag laid out so that an item of the size fits, the inventory opened for it when something has to move; where the
    /// item goes then, or null when it fits in no layout.
    /// </summary>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="width">The item's width, in cells.</param>
    /// <param name="height">The item's height, in cells.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<(int X, int Y)?> RoomInBagAsync(GameUi ui, int width, int height, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        // (Begun anew from how the bag lies when a click was lost on the way: one of twelve charms not coming up left the base of the mercenary's best weapon
        // lying in the Countess's cellar; run4392 00:39:33-00:39:37, 29 December 2026.)
        for (var tries = 0; tries < LaidOutAnew; tries++)
        {
            if (ItemPacking.RoomInBag(Carried(), width, height) is not { } room)
                return null;
            if (room.Moves.Count == 0)
                return room.Place;
            Log(_logger, $"{room.Moves.Count} of the things in their bag moved, for room.");
            await _inventory.OpenAsync(cancellationToken).ConfigureAwait(false);
            if (await InBagAsync(ui, room.Moves, cancellationToken).ConfigureAwait(false))
                return room.Place;
        }

        return null;
    }

    /// <summary>
    /// The bag laid out so that the block for a big item (<see cref="InventoryRoom.HasReserve"/>) is free, or the biggest one moving things can make: before
    /// a shop's goods are weighed, each of which is passed over when it fits nowhere.
    /// </summary>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    // (With 17 cells free, no hole of two by three among them, a Chain Mail with two sockets for the Stealth the character was after was
    // passed over at Hratli's and at Asheara's without a word; Ysmira, run3991 10:30:14 and 10:30:33, 24 December 2026.)
    public async Task ReserveInBagAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        if (InventoryRoom.BiggestBlock(Carried()) is { } block)
            await RoomInBagAsync(ui, block.Width, block.Height, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The moves made in the open bag; false when one did not go as it should (nothing is held then).</summary>
    internal async Task<bool> InBagAsync(GameUi ui, IReadOnlyList<ItemMove> moves, CancellationToken cancellationToken)
    {
        foreach (var move in moves)
        {
            if (!await MoveAsync(move, _inventory.CentreOf, _inventory.CentreOfCells, at => ui.ClickRightPanel(at), cancellationToken).ConfigureAwait(false))
                return false;
        }

        return true;
    }

    /// <summary>The moves made on the stash page shown; false when one did not go as it should (nothing is held then).</summary>
    internal async Task<bool> OnPageAsync(GameUi ui, IReadOnlyList<ItemMove> moves, CancellationToken cancellationToken)
    {
        foreach (var move in moves)
        {
            if (!await MoveAsync(move, _stash.CentreOf, _stash.CentreOfCells, at => ui.ClickLeftPanel(at), cancellationToken).ConfigureAwait(false))
                return false;
        }

        return true;
    }

    private async Task<bool> MoveAsync(ItemMove move, Func<Item, (int X, int Y)> centre, Func<(int X, int Y), int, int, (int X, int Y)> cells,
        Action<(int X, int Y)> click, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (item, to) = move;
        var (width, height) = ItemGrid.SizeOf(item);
        click(centre(item));
        // (Once it may be in their hand the move is finished, whoever wants them elsewhere: at most two seconds, and never left there.)
        if (!await WaitAsync(() => OnCursor()?.Id == item.Id).ConfigureAwait(false))
        {
            _roles.Proof.Failure($"The {WantedGuard.NameOf(item)} did not come up to be moved for room.");
            await _roles.Cursor.ClearCursorAsync(CancellationToken.None).ConfigureAwait(false);
            return false;
        }

        click(cells(to, width, height));
        if (await WaitAsync(() => OnCursor() is null).ConfigureAwait(false))
            return true;
        _roles.Proof.Failure($"The {WantedGuard.NameOf(item)} did not go to its new place: put back where it was.");
        click(centre(item));
        await WaitAsync(() => OnCursor() is null).ConfigureAwait(false);
        await _roles.Cursor.ClearCursorAsync(CancellationToken.None).ConfigureAwait(false);
        return false;
    }

    private List<Item> Carried() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();

    private Item? OnCursor() => _reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor);

    private Task<bool> WaitAsync(Func<bool> condition) => TownWaits.WaitAsync(_clock, condition, 1, "ItemMover.Wait", CancellationToken.None);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
