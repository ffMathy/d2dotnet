using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Steps.Panels;

// Moved verbatim from the SampleBot's InventoryPanel (TownChores.cs:1547-1597) at stage 21 of the architecture's migration: its
// geometry (the grid is HdLayout's), Open, Close and FreePlace, with the bot's reader, input, key bindings and clock
// given to it; the deadlines read the clock's time. Drinking a potion from it is Survival.PotionDrinker's (stage 25);
// refilling the belt is Survival.BeltRefiller's (stage 69).
// At stage 60 the members that wait became asynchronous (named ...Async, each wait awaited on the clock, a token
// passed to them); nothing else changed.

/// <summary>The inventory panel: where its cells are, opening it and closing it.</summary>
public sealed class InventoryPanel
{
    private readonly GameReader _reader;
    private readonly IGameInput _input;
    private readonly Func<KeyBindings> _keys;
    private readonly IGameClock _clock;
    private readonly HdLayout _layout;

    /// <summary>The inventory panel, opened and closed with its key through <paramref name="input"/>.</summary>
    /// <param name="reader">Reads whether it is open.</param>
    /// <param name="input">The key presses.</param>
    /// <param name="keys">The game's key bindings (the inventory's key).</param>
    /// <param name="clock">The waits.</param>
    /// <param name="layout">Where its grid is.</param>
    public InventoryPanel(GameReader reader, IGameInput input, Func<KeyBindings> keys, IGameClock clock, HdLayout layout)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(layout);
        (_reader, _input, _keys, _clock, _layout) = (reader, input, keys, clock, layout);
    }

    /// <summary>Where an inventory item's centre is, in the right panel's reference pixels.</summary>
    public (int X, int Y) CentreOf(Item item) => _layout.InventoryGrid.CentreOf(item);

    /// <summary>Where an item of the size spanning <paramref name="cell"/> (its top-left cell) is centred.</summary>
    public (int X, int Y) CentreOfCells((int X, int Y) cell, int width, int height) =>
        _layout.InventoryGrid.CentreOfCells(cell, width, height);

    /// <summary>The top-left cell of the place among the carried items where an item of the size leaves the most room for what she finds, or null.</summary>
    public static (int X, int Y)? FreePlace(IReadOnlyList<Item> items, int width, int height) =>
        Items.Packing.ItemPacking.PlaceInBag(items, width, height);

    /// <summary>Opens the inventory with its key (nothing when it is open), and waits for it.</summary>
    public async Task OpenAsync(CancellationToken cancellationToken = default)
    {
        if (_reader.ReadMenus().Inventory)
            return;
        await NpcMenu.ShutAsync(_reader, _input, _clock, cancellationToken).ConfigureAwait(false);
        _input.Press(_keys().Inventory);
        // (Until its flag is up, 2 s capping a key the game missed; then the frames before its grid takes a click.)
        if (await _clock.UntilAsync(() => _reader.ReadMenus().Inventory, TimeSpan.FromSeconds(2), "InventoryPanel.Open", cancellationToken).ConfigureAwait(false))
            await _clock.DelayAsync(GameFrames.ClickTaken, "InventoryPanel.Open", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Closes the inventory with its key (nothing when it is closed).</summary>
    public async Task CloseAsync(CancellationToken cancellationToken = default)
    {
        if (!_reader.ReadMenus().Inventory)
            return;
        _input.Press(_keys().Inventory);
        // (Until its flag is down; 1 s caps a key the game missed.)
        await _clock.UntilAsync(() => !_reader.ReadMenus().Inventory, TimeSpan.FromSeconds(1), "InventoryPanel.Close", cancellationToken).ConfigureAwait(false);
    }
}
