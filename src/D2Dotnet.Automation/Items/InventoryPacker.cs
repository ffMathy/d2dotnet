using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Items;

// Moved verbatim at stage 69 (step 19) of the architecture's migration from the SampleBot's TownChores: what the character carries logged, the
// inventory packed, the key stacks merged, the free block for a big item made again. What they asked of the bot is given to
// it: the reader, the inventory panel and the town's roles (the panels closed, the cursor's item put back or stowed, room
// made, the failures pictured). The visit's panels' clicks are passed in (the GameUi the town chores clicked through). The
// log lines go through ILogger in the same words; the wait is the town's (TownChores.Wait's loop, under the same name).

/// <summary>Their inventory put in order in town: packed, the key stacks merged, a block kept free for a really big item.</summary>
public sealed partial class InventoryPacker
{
    /// <summary>Moves the items; null: the inventory is left as it lies.</summary>
    public ItemMover? Mover { get; init; }

    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly InventoryPanel _inventory;
    private readonly TownServiceRoles _roles;
    private readonly ILogger _logger;

    /// <summary>The inventory put in order by clicks in <paramref name="inventory"/>.</summary>
    /// <param name="reader">The inventory and the belt read.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="inventory">The inventory panel (opened, and where its items and cells are).</param>
    /// <param name="roles">The panels closed, the cursor's item put back or stowed, room made, the failures pictured.</param>
    /// <param name="logger">The log lines.</param>
    public InventoryPacker(GameReader reader, IGameClock clock, InventoryPanel inventory, TownServiceRoles roles,
        ILogger<InventoryPacker>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(roles);
        (_reader, _clock, _inventory, _roles) = (reader, clock, inventory, roles);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>What the character carries, for seeing why a shop sells their nothing (no room, a full belt...).</summary>
    public void LogCarried()
    {
        var carried = Carried();
        var belt = _reader.ReadInventory().Belt;
        Log(_logger, $"Carrying ({InventoryRoom.FreeCellsOf(Carried())} cells free, a 2x4 block {(InventoryRoom.HasReserve(carried) ? "free" : "not free")}): "
                + string.Join(", ", carried.GroupBy(i => $"{i.Quality} {i.Class}").Select(g => g.Count() > 1 ? $"{g.Count()} {g.Key}" : g.Key))
                + $"; belt {belt.Items.Count}/{belt.Rows * 4}: {string.Join(", ", belt.Items.GroupBy(i => i.Class).Select(g => $"{g.Count()} {g.Key}"))}.");
    }

    /// <summary>
    /// The inventory laid out for the most of what the character finds: the cube and the tomes in their place at the right edge, and
    /// what else is worth a move (<see cref="Packing.ItemPacking"/>). Nothing is moved when nothing is won.
    /// </summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal async Task PackInventoryAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        var moves = Packing.ItemPacking.TidyBag(Carried());
        if (moves.Count == 0 || Mover is not { } mover)
            return;
        try
        {
            _roles.Panels.ClosePanels();
            await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            await mover.InBagAsync(ui, moves, cancellationToken).ConfigureAwait(false);
            Log(_logger, $"Inventory packed in {moves.Count} moves: {InventoryRoom.FreeCellsOf(Carried())} cells free, a 2x4 block {(InventoryRoom.HasReserve(Carried()) ? "free" : "not free")}.");
        }
        finally
        {
            await _roles.Stower.StowCursorAndClosePanelsAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Key stacks put together (three stacks of a few keys took three cells): the smallest stack dropped on another,
    /// which the game merges up to 12, while that saves a cell.
    /// </summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal async Task MergeKeysAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        static int Count(Item i) => i.GetStat(StatId.Quantity) ?? 1;
        var opened = false;
        try
        {
            for (var round = 0; round < 6; round++)
            {
                var keys = Carried().Where(i => i.Class == ItemId.Key).OrderBy(Count).ToList();
                if (round == 0 && keys.Count >= 2)
                    Log(_logger, $"Keys: {keys.Count} stacks ({string.Join(", ", keys.Select(Count))}).");
                // Fewer stacks possible only while the keys fit in one stack fewer (12 a stack).
                if (keys.Count < 2 || keys.Sum(Count) > 12 * (keys.Count - 1))
                    break;
                var from = keys[0];
                var onto = keys.Skip(1).First(k => Count(k) < 12);
                if (!opened)
                {
                    _roles.Panels.ClosePanels();
                    await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                    opened = true;
                }

                ui.ClickRightPanel(_inventory.CentreOf(from));
                if (!await WaitAsync(() => OnCursor()?.Id == from.Id, 1.5, cancellationToken).ConfigureAwait(false))
                {
                    _roles.Proof.Failure($"Keys: could not pick up the stack at {from.Position} (on the cursor: {OnCursor()?.Class.ToString() ?? "nothing"}).");
                    await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;
                }

                ui.ClickRightPanel(_inventory.CentreOf(onto));
                await WaitAsync(() => OnCursor() is null, 1.5, cancellationToken).ConfigureAwait(false);
                if (OnCursor() is not null)
                {
                    // (The other stack full after all: the rest back where it was.)
                    ui.ClickRightPanel(_inventory.CentreOf(from));
                    await WaitAsync(() => OnCursor() is null, 1.5, cancellationToken).ConfigureAwait(false);
                    await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                    break;
                }

                Log(_logger, $"Keys: {Count(from)} put onto a stack of {Count(onto)}.");
            }
        }
        finally
        {
            if (opened)
                await _roles.Stower.StowCursorAndClosePanelsAsync(ui, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The free block for a really big item made again before leaving town (a big item picked up into it, potions bought
    /// round it): the cheapest carried items given up (see <see cref="MakeRoom"/>).
    /// </summary>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal async Task KeepReserveAsync(CancellationToken cancellationToken = default)
    {
        if (InventoryRoom.HasReserve(Carried()))
            return;
        Log(_logger, $"No free {InventoryRoom.ReserveWidth}x{InventoryRoom.ReserveHeight} block for a big item: making room.");
        _roles.Panels.ClosePanels();
        // (Not the potions just bought: two greater mana potions were bought and dropped again at once, and the character ran
        // dry in the desert.)
        await _roles.Bus.InvokeAsync(new MakeRoom(InventoryRoom.ReserveWidth, InventoryRoom.ReserveHeight, KeepPotions: true), cancellationToken).ConfigureAwait(false);
        if (!InventoryRoom.HasReserve(Carried()))
            Log(_logger, $"Still no free {InventoryRoom.ReserveWidth}x{InventoryRoom.ReserveHeight} block (only kept items left).");
    }

    private IReadOnlyList<Item> Carried() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();

    private Item? OnCursor() => _reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor);

    private Task<bool> WaitAsync(Func<bool> condition, double seconds, CancellationToken cancellationToken) =>
        TownWaits.WaitAsync(_clock, condition, seconds, "TownChores.Wait", cancellationToken);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
