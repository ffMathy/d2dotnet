using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Items;

// Moved verbatim at stage 69 (step 14) of the architecture's migration from the SampleBot's TownChores (StowCursorItemAsync, and
// its ClosePanelsAsync, which the town services asked through ILegacyTownServices.StowCursorAndClosePanelsAsync and the
// mercenary through ILegacyMercenary.StowCursorItemAsync). What they asked of the bot is given to it: the reader, the
// inventory panel, them (Bot.Player, which beats the heartbeat), the aim at their feet and the click that drops, the panels'
// close and the failures pictured. The visit's panels' clicks are passed in (the GameUi the town chores clicked through).
// The log line goes through ILogger in the same words; the wait is the town's (TownChores.Wait's loop, on the game's
// clock, under the same name).

/// <summary>The item on the cursor put into the inventory (dropped where none is free), and the panels closed after it.</summary>
public sealed partial class CursorStower
{
    // The inventory's grid (playerinventory*layouthd, a right panel): a 10 by 4 grid from (93, 897) with 98-pixel cells.
    private const int GridX = 93, GridY = 897, Cell = 98;

    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly InventoryPanel _inventory;
    private readonly ICursorClearer _cursor;
    private readonly PanelCloser _panels;
    private readonly ProofTrail _proof;
    private readonly ILogger _logger;

    /// <summary>The cursor's item stowed in <paramref name="inventory"/>.</summary>
    /// <param name="reader">The inventory read.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="inventory">The inventory panel, opened before the item is put in.</param>
    /// <param name="cursor">With no room: the item swapped in for one that may go, else put down.</param>
    /// <param name="panels">The panels closed with Escape.</param>
    /// <param name="proof">The failure pictured.</param>
    /// <param name="logger">The log lines.</param>
    public CursorStower(GameReader reader, IGameClock clock, InventoryPanel inventory, ICursorClearer cursor,
        PanelCloser panels, ProofTrail proof, ILogger<CursorStower>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(cursor);
        ArgumentNullException.ThrowIfNull(panels);
        ArgumentNullException.ThrowIfNull(proof);
        (_reader, _clock, _inventory, _cursor, _panels, _proof) = (reader, clock, inventory, cursor, panels, proof);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    // Never closed with an item on the cursor (a Crown the mercenary would not wear stayed on it when its cell had
    // been taken): it goes into the inventory first.
    /// <summary>The panels closed, the cursor's item stowed first (the town services' close, stage 38), clicking through <paramref name="ui"/>.</summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task StowCursorAndClosePanelsAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        await StowCursorItemAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
        _panels.ClosePanels();
    }

    /// <summary>
    /// Puts the item on the cursor (if any) into the inventory: into the first free place it fits, with the inventory
    /// open; where none is free, dropped on the ground rather than left on the cursor. True when the cursor is empty.
    /// </summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<bool> StowCursorItemAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        if (OnCursor() is not { } held)
            return true;
        await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        int width = held.Info?.InventoryWidth ?? 1, height = held.Info?.InventoryHeight ?? 1;
        if (FreeSpot(Carried(), width, height) is { } spot)
        {
            ui.ClickRightPanel((GridX + Cell * spot.X + Cell * width / 2, GridY + Cell * spot.Y + Cell * height / 2));
            if (await WaitAsync(() => OnCursor() is null, 2, cancellationToken).ConfigureAwait(false))
            {
                Log(_logger, $"Put {held.Quality} {held.Class} from the cursor into the inventory.");
                return true;
            }
        }

        // No room: swapped in for something of less use, else on the ground, not left on the cursor.
        _proof.Failure($"No room for {held.Quality} {held.Class} on the cursor.");
        await _cursor.ClearCursorAsync(cancellationToken).ConfigureAwait(false);
        return await WaitAsync(() => OnCursor() is null, 2, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Puts what came off for <paramref name="wornNow"/> (on the cursor) into the bag: where that lay, else wherever it fits. With room nowhere it is
    /// laid where that lay all the same, and what the game gives for it is stowed (<see cref="StowCursorItemAsync"/>).
    /// </summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="wornNow">What was put on, as it lay in the bag.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    // (A long spear laid where a shorter javelin had lain gave the potion below it, and the wait for an empty cursor ran its two seconds out, a pack
    // about; run4179 16:05:10-16:05:13, 26 December 2026.)
    internal async Task StowInItsPlaceAsync(GameUi ui, Item wornNow, CancellationToken cancellationToken = default)
    {
        if (OnCursor() is not { } off)
            return;
        var (width, height) = ItemGrid.SizeOf(off);
        var carried = Carried();
        var bag = ItemGrid.Inventory(carried);
        // (Its corner there, moved in where the item is too long or too wide for the rows and columns left.)
        var there = (X: Math.Min(wornNow.Position.X, bag.Columns - width), Y: Math.Min(wornNow.Position.Y, bag.Rows - height));
        ui.ClickRightPanel(_inventory.CentreOfCells(bag.FitsAt(there.X, there.Y, width, height) ? there : FreeSpot(carried, width, height) ?? there, width, height));
        await CursorItem.ChangedAsync(_clock, _reader, off.Id, TimeSpan.FromSeconds(2), "TownChores.Wait", cancellationToken).ConfigureAwait(false);
        await StowCursorItemAsync(ui, cancellationToken).ConfigureAwait(false);
    }

    // The top-left cell of the first free place of the size in the inventory, or null.
    private static (int X, int Y)? FreeSpot(IReadOnlyList<Item> carried, int width, int height) => Packing.ItemPacking.PlaceInBag(carried, width, height);

    private IReadOnlyList<Item> Carried() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();

    private Item? OnCursor() => _reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor);

    private Task<bool> WaitAsync(Func<bool> condition, double seconds, CancellationToken cancellationToken) =>
        TownWaits.WaitAsync(_clock, condition, seconds, "TownChores.Wait", cancellationToken);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
