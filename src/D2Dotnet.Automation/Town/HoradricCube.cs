using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Town;

// Stage 38 of the architecture's migration: the SampleBot's HoradricCube (QuestsAct3.cs: Transmute and EmptyCube, used by
// Khalim's Will, the rune upgrades, the rejuvenations and Program's tools), moved verbatim with its comments. The cube's
// clicks are the CubePanel's (stage 22), the inventory's the InventoryPanel's; the room made for the output, the pickups
// and the cursor were the bot's (ILegacyTownServices), the TownServiceRoles' since stage 69 (step 14). A failure throws NavigationStuckException (the bot's Stuck),
// as before.

/// <summary>The Horadric Cube: a recipe transmuted, and the cube emptied of what was left in it.</summary>
public sealed partial class HoradricCube : ITransmuter, IItemTransmuter
{
    private readonly GameReader _reader;
    private readonly GameDatabase _data;
    private readonly CubePanel _panel;
    private readonly InventoryPanel _inventory;
    private readonly TownServiceRoles _roles;
    private readonly ILogger _logger;

    /// <summary>The cube clicked through <paramref name="panel"/>.</summary>
    /// <param name="reader">The inventory and the cube's contents, the menus.</param>
    /// <param name="data">The items' sizes.</param>
    /// <param name="panel">The cube's panel.</param>
    /// <param name="inventory">The inventory panel, opened for the cube.</param>
    /// <param name="roles">The roles that were the SampleBot's (them, the town, what the character carries, the cursor, the panels, the clicks, the pictures).</param>
    /// <param name="logger">The log lines.</param>
    public HoradricCube(GameReader reader, GameDatabase data, CubePanel panel, InventoryPanel inventory, TownServiceRoles roles,
        ILogger<HoradricCube>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(panel);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(roles);
        (_reader, _data, _panel, _inventory, _roles) = (reader, data, panel, inventory, roles);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>What the character is looking for: such an item left in the cube is never put down for want of room; null: none is known.</summary>
    public IWishList? Wishes { get; init; }

    /// <summary>The bag laid out so that an item of the width and height fits, when it can (<see cref="ItemMover.RoomInBagAsync"/>); null: things stay where they lie.</summary>
    public Func<int, int, CancellationToken, Task>? LayOutBag { get; init; }

    /// <summary>Transmutes the items (taken from the inventory) into <paramref name="output"/>, which ends in the inventory.</summary>
    /// <exception cref="NavigationStuckException">The cube did not open, an input was missing or not picked up, or nothing came out.</exception>
    public async Task TransmuteAsync(IReadOnlyList<ItemId> inputs, ItemId output, bool makeRoom = true, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        _roles.Panels.ClosePanels();
        var outputInfo = _data.Items.Find(output);
        int outWidth = outputInfo?.InventoryWidth ?? 2, outHeight = outputInfo?.InventoryHeight ?? 3;
        // (Not for one rune out of three: the inputs leave the room it takes. Nor for a rejuvenation out of six potions: a
        // full inventory had one of the recipe's own potions dropped for it, and the recipe failed for want of it.)
        if (makeRoom && !inputs.Any(i => _data.Items.Find(i) is { } info && info.InventoryWidth >= outWidth && info.InventoryHeight >= outHeight))
            await _roles.Bus.InvokeAsync(new Items.MakeRoom(outWidth, outHeight, DropKept: output is not (ItemId.RejuvenationPotion or ItemId.FullRejuvenationPotion)), cancellationToken).ConfigureAwait(false);
        await TransmuteAsync([.. inputs.Select(i => new Input(i.ToString(), item => item.Class == i, Size(i)))], output.ToString(), i => i.Class == output, (outWidth, outHeight),
            cancellationToken).ConfigureAwait(false);
        if (!_roles.Carried.HasItem(output))
            throw new NavigationStuckException($"No {output} after the transmute.");
    }

    /// <inheritdoc/>
    // (No room to make: what comes out is as big as the base that went in.)
    public async Task<Item> TransmuteItemsAsync(IReadOnlyList<Item> inputs, string output, Func<Item, bool> isOutput, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(isOutput);
        _roles.Panels.ClosePanels();
        var made = await TransmuteAsync([.. inputs.Select(i => new Input(i.Info?.Name ?? i.Class.ToString(), item => item.Id == i.Id, Size(i.Class)))], output, isOutput, null,
            cancellationToken).ConfigureAwait(false);
        return Carried().FirstOrDefault(i => i.Id == made.Id) ?? throw new NavigationStuckException($"No {output} carried after the transmute.");
    }

    // One of a recipe's inputs: its name, which carried item it is, and its size in cells.
    private sealed record Input(string Name, Func<Item, bool> Is, int Size);

    private async Task<Item> TransmuteAsync(IReadOnlyList<Input> inputs, string output, Func<Item, bool> isOutput, (int Width, int Height)? size, CancellationToken cancellationToken)
    {
        var panel = _panel;
        await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        var cube = Carried().FirstOrDefault(i => i.Class == ItemId.HoradricCube) ?? throw new NavigationStuckException("No Horadric Cube in the inventory.");
        if (!await panel.OpenAsync(cube, "HoradricCube.Transmute", cancellationToken: cancellationToken).ConfigureAwait(false))
            throw new NavigationStuckException("The Horadric Cube did not open.");

        // Whatever is in it already (an axe) would spoil the recipe: out first. Not what the recipe wants (a failed try's
        // potions, 5 s each to take out and put back).
        IReadOnlyList<Item> InCube() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Cube).ToList();
        var missing = Missing(inputs, InCube(), (input, item) => input.Is(item));
        if (missing is null && await EmptyAsync(Carried().Where(i => inputs.Any(input => input.Is(i))).Select(i => i.Id).ToHashSet(), cancellationToken).ConfigureAwait(false))
        {
            await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            cube = Carried().FirstOrDefault(i => i.Class == ItemId.HoradricCube) ?? throw new NavigationStuckException("No Horadric Cube in the inventory.");
            if (!await panel.OpenAsync(cube, "HoradricCube.Transmute", cancellationToken: cancellationToken).ConfigureAwait(false))
                throw new NavigationStuckException("The Horadric Cube did not open again after emptying it.");
        }

        // All of them there before the first goes in: a Leather Armor went into the cube before the rune that was missing, and stayed in it, out of the bag, as the
        // bot went on without it (run4344 12:36:36, 28 December 2026).
        var there = Carried();
        foreach (var input in missing ?? inputs)
            if (there.FindIndex(i => input.Is(i)) is var at && at >= 0)
                there.RemoveAt(at);
            else
            {
                _roles.Panels.ClosePanels();
                throw new NavigationStuckException($"No {input.Name} in the inventory.");
            }

        // Packed column by column, the biggest first.
        var cubeGrid = panel.EmptyGrid();
        foreach (var left in missing is null ? [] : InCube())
            cubeGrid = cubeGrid.Occupy(left.Position.X, left.Position.Y, left.Info?.InventoryWidth ?? 1, left.Info?.InventoryHeight ?? 1);
        foreach (var input in (missing ?? inputs).OrderByDescending(i => i.Size))
        {
            var item = Carried().FirstOrDefault(input.Is) ?? throw new NavigationStuckException($"No {input.Name} in the inventory.");
            int width = item.Info?.InventoryWidth ?? 1, height = item.Info?.InventoryHeight ?? 1;
            var cell = cubeGrid.FreePlace(width, height) ?? throw new NavigationStuckException($"No room in the cube for {input.Name}.");
            cubeGrid = cubeGrid.Occupy(cell.X, cell.Y, width, height);
            await panel.PickUpFromInventoryAsync(item, "HoradricCube.Transmute", cancellationToken: cancellationToken).ConfigureAwait(false);
            // Only that item into the cube: something else on the cursor (a click that missed) is put back instead.
            if (_reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is not { } held || held.Id != item.Id)
            {
                _roles.Panels.ClosePanels();
                await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                throw new NavigationStuckException($"The {input.Name} for the cube was not picked up.");
            }

            await panel.ClickCellsAsync(cell, width, height, "HoradricCube.Transmute", cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        await panel.TransmuteAsync("HoradricCube.Transmute", cancellationToken: cancellationToken).ConfigureAwait(false);

        // What came out (where the game put it: a rejuvenation lands in the bottom right cell), into the first free
        // place of the inventory.
        var made = _reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cube && isOutput(i));
        if (made is null)
        {
            var left = _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Cube).Select(i => i.Class);
            _roles.Panels.ClosePanels();
            throw new NavigationStuckException($"No {output} in the cube after the transmute (in it: {string.Join(", ", left)}).");
        }

        Log(_logger, $"The cube made a {output} (at {made.Position.X},{made.Position.Y} in it).");
        var (outWidth, outHeight) = size ?? (made.Info?.InventoryWidth ?? 1, made.Info?.InventoryHeight ?? 1);
        await panel.ClickCellsAsync((made.Position.X, made.Position.Y), outWidth, outHeight, "HoradricCube.Transmute", cancellationToken: cancellationToken).ConfigureAwait(false);
        if (InventoryPanel.FreePlace(Carried(), outWidth, outHeight) is { } place)
            await panel.PutInInventoryAsync(place, outWidth, outHeight, "HoradricCube.Transmute", cancellationToken: cancellationToken).ConfigureAwait(false);

        _roles.Panels.ClosePanels();
        await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        await _roles.Bus.InvokeAsync(new Interaction.PickUpNearby(10), cancellationToken).ConfigureAwait(false);
        return made;
    }

    /// <summary>
    /// What of <paramref name="inputs"/> is still to go into a cube holding <paramref name="inCube"/>; null when something
    /// in it is not the recipe's.
    /// </summary>
    /// <param name="inputs">The recipe's items.</param>
    /// <param name="inCube">What is in the cube.</param>
    public static IReadOnlyList<ItemId>? Missing(IEnumerable<ItemId> inputs, IEnumerable<ItemId> inCube)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(inCube);
        return Missing([.. inputs], inCube, (input, item) => input == item);
    }

    private static List<TInput>? Missing<TInput, TItem>(IReadOnlyList<TInput> inputs, IEnumerable<TItem> inCube, Func<TInput, TItem, bool> isInput)
    {
        var missing = inputs.ToList();
        foreach (var item in inCube)
        {
            var at = missing.FindIndex(input => isInput(input, item));
            if (at < 0)
                return null;
            missing.RemoveAt(at);
        }

        return missing;
    }

    /// <summary>
    /// Takes everything out of the open cube, one item at a time: picked up from its cell, then into the inventory where
    /// it fits; without room for it, something else is parked in the stash first (in town), and only what nobody wants is dropped at their
    /// feet (ClearCursor) and left there. True when something was taken out (the panels are closed then).
    /// </summary>
    /// <exception cref="NavigationStuckException">Something wanted is in it, and there is no room for it anywhere: it stays there.</exception>
    public Task<bool> EmptyCubeAsync(CancellationToken cancellationToken = default) => EmptyAsync(new HashSet<UnitId>(), cancellationToken);

    // (As above, with what of the bag stays in it: the parts of the recipe the cube is emptied for.)
    private async Task<bool> EmptyAsync(IReadOnlySet<UnitId> keep, CancellationToken cancellationToken)
    {
        var panel = _panel;
        var emptied = false;
        for (var n = 0; n < 12; n++)
        {
            if (_reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cube) is not { } stray)
                break;
            // (Kessra's Spirit sword, got into the cube with the bag full: taken out for a rejuvenation, put down in the Pandemonium Fortress, marked as left there, passed over by
            // the visit's end, and lost with the game; run4481 02:06:47, 30 December 2026.)
            bool HasRoom() => InventoryPanel.FreePlace(Carried(), stray.Info?.InventoryWidth ?? 1, stray.Info?.InventoryHeight ?? 1) is not null;
            var wanted = Wishes?.For(stray) is not null;
            // (Room enough in cells and none in one piece: what is in the bag moved together first, and again once some of it is parked. Kessra's sword stayed in the cube at
            // three visits with eight cells free; run4542 20:28-20:32, 30 December 2026.)
            async Task LayOutAsync()
            {
                if (!HasRoom() && LayOutBag is { } layOut)
                    await layOut(stray.Info?.InventoryWidth ?? 1, stray.Info?.InventoryHeight ?? 1, cancellationToken).ConfigureAwait(false);
            }

            await LayOutAsync().ConfigureAwait(false);
            if (!HasRoom() && _roles.Player.Player().Area.IsTown())
            {
                _roles.Panels.ClosePanels();
                await _roles.Bus.InvokeAsync<bool>(new ParkInStash([stray], keep), cancellationToken).ConfigureAwait(false);
                await LayOutAsync().ConfigureAwait(false);
            }

            if (wanted && !HasRoom())
            {
                _roles.Panels.ClosePanels();
                throw new NavigationStuckException($"The {WantedGuard.NameOf(stray)} in the cube is wanted, and there is no room for it: it stays there.");
            }

            if (!_reader.ReadMenus().Cube)
            {
                await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                var cube = Carried().FirstOrDefault(i => i.Class == ItemId.HoradricCube);
                if (cube is null)
                    break;
                await panel.OpenAndSettleAsync(cube, "HoradricCube.EmptyCube", cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            int width = stray.Info?.InventoryWidth ?? 1, height = stray.Info?.InventoryHeight ?? 1;
            Log(_logger, $"Taking {stray.Class} out of the Horadric Cube (it was left in it).");
            await panel.ClickCellsAsync((stray.Position.X, stray.Position.Y), width, height, "HoradricCube.EmptyCube", cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!_reader.ReadInventory().Items.Any(i => i.Id == stray.Id && i.Location == ItemLocation.Cursor))
            {
                Log(_logger, $"The {stray.Class} in the cube was not picked up.");
                break;
            }

            _roles.Panels.ClosePanels();
            await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            // Dropped for want of room: left there (picking it up again would only want a trip to town to sell). Not what is wanted: the visit's end fetches it.
            if (!wanted && _reader.ReadInventory().Items.Any(i => i.Id == stray.Id && i.Location == ItemLocation.Ground))
                _roles.Loot.Value.Ignore(stray.Id);
            emptied = true;
        }

        if (emptied)
            _roles.Panels.ClosePanels();
        return emptied;
    }

    private int Size(ItemId item) => _data.Items.Find(item) is { } info ? info.InventoryWidth * info.InventoryHeight : 1;

    private List<Item> Carried() =>
        _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
