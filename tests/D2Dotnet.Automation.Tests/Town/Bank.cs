using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Town;

/// <summary>The town over a fake game: the stash opens at once, and the clicks on the two grids move the items.</summary>
internal sealed class Bank : IGameInput, IClientArea, IObjectUse, INpcDialogOpener, IUiCalibrationStore, IActMap
{
    private static readonly HdLayout Layout = HdLayout.Default;
    private readonly ServiceProvider _provider;
    private (int X, int Y) _aim;
    private (int Tab, int Page) _shown;

    public Bank(params Item[] items)
        : this(CharacterClass.Sorceress, items)
    {
    }

    public Bank(CharacterClass characterClass, Item[] items)
    {
        Game.Player = new MainPlayer
        {
            Class = characterClass, Area = AreaId.RogueEncampment, IsMainPlayer = true, Name = "Ayla",
            BaseStats = new StatList([new Stat(StatId.Level, 58), new Stat(StatId.Strength, 60), new Stat(StatId.Dexterity, 100)]),
        };
        Game.Inventory = new Inventory { Items = items };
        _provider = TestHost.Over(Game, services => services.AddSingleton(GoldenGame.Install!.Data).AddSingleton<IGameClock>(new FakeClock()).AddSingleton<IGameInput>(this)
            .AddSingleton<IClientArea>(this).AddSingleton<IObjectUse>(this).AddSingleton<INpcDialogOpener>(this).AddSingleton<IUiCalibrationStore>(this)
            .AddSingleton<IActMap>(this).AddSingleton(_ => new DataFolder(Files)).AddSingleton<TaskScheduler>(Beside));
    }

    // (What is kept of them across runs: each bank's own.)
    public string Files { get; init; } = Directory.CreateTempSubdirectory("bank").FullName;

    public void Level(int level) => Game.Player = Game.Player! with { BaseStats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, 60), new Stat(StatId.Dexterity, 100)]) };

    public FakeGame Game { get; } = new();

    /// <summary>What is worked out beside their play.</summary>
    public BesideOwnPlay Beside { get; } = new();

    public int DialogsAsked { get; private set; }

    public bool WithMercenary
    {
        init
        {
            if (value)
                Game.Monsters.Add(new Monster { Id = new UnitId(9), Class = MonsterId.Rogue2, Stats = new StatList([new Stat(StatId.Life, 100)]) });
        }
    }

    public T Get<T>()
        where T : notnull => _provider.GetRequiredService<T>();

    public ItemLocation Where(UnitId id) => Game.Inventory.Items.Single(i => i.Id == id).Location;

    // ---- The screen: 3840 by 2160, so a click lands on the layout's own pixels. ----

    public (int X, int Y, int Width, int Height) ClientArea() => (0, 0, 3840, 2160);

    public void AimAt((int X, int Y) screen) => _aim = screen;

    // (How often the panels were clicked.)
    public int Clicks { get; private set; }

    public void LeftClick()
    {
        Clicks++;
        var y = _aim.Y - (int)Math.Round(2160 * Layout.LeftAnchor.Y);
        if (_aim.X < 1920)
            LeftPanel((_aim.X - Layout.LeftPanel.X, y - Layout.LeftPanel.Y));
        else
            Cell(Layout.InventoryGrid, (_aim.X - 3840 - Layout.RightPanel.X, y - Layout.RightPanel.Y), ItemLocation.Inventory, 0);
    }

    /// <summary>What the cube's Transmute button makes of what is in it; null: nothing.</summary>
    public Func<IReadOnlyList<Item>, Item?>? Cube { get; set; }

    // (On the Horadric Cube it opens it.)
    public void RightClick()
    {
        var y = _aim.Y - (int)Math.Round(2160 * Layout.LeftAnchor.Y);
        var grid = Layout.InventoryGrid;
        var at = new Point((_aim.X - 3840 - Layout.RightPanel.X - grid.X) / grid.Cell, (y - Layout.RightPanel.Y - grid.Y) / grid.Cell);
        var cube = Game.Inventory.Items.Single(i => i.Class == ItemId.HoradricCube && i.Location == ItemLocation.Inventory).Position;
        if (at.X < cube.X || at.X >= cube.X + 2 || at.Y < cube.Y || at.Y >= cube.Y + 2)
            throw new InvalidOperationException("No right click is for anything but the cube.");
        Game.Menus = Game.Menus with { Cube = true, Inventory = true };
    }

    private void Transmute()
    {
        var items = Game.Inventory.Items;
        if (Cube?.Invoke([.. items.Where(i => i.Location == ItemLocation.Cube)]) is { } made)
            Game.Inventory = new Inventory { Items = [.. items.Where(i => i.Location != ItemLocation.Cube), made with { Location = ItemLocation.Cube }] };
    }

    public void ShiftLeftClick() => throw new InvalidOperationException("No Shift click is for these panels.");

    public void RightClickStandingStill() => throw new InvalidOperationException("No cast is for these panels.");

    // (Closed: the stash. The bag stays open for the clicks of a swap, whose key no test's game reads.)
    public bool BagStaysOpen { get; init; }

    // (The inventory's key opens it; any other, and that one again, closes what is open.)
    public void PressKey(int virtualKey) =>
        Game.Menus = virtualKey == Game.Keys.Inventory.VirtualKey() && !Game.Menus.Inventory ? Game.Menus with { Inventory = true } : new OpenMenus { Inventory = BagStaysOpen };

    public void ShiftPressKey(int virtualKey) => throw new InvalidOperationException("No Shift key is for these panels.");

    public void TypeText(string text) => throw new InvalidOperationException("Nothing is typed here.");

    public T Peek<T>((int X, int Y) screen, Func<T> read) => read();

    public Task<bool> UseObjectAsync(ObjectId objectClass, Func<bool>? until = null, UnitId? only = null, CancellationToken cancellationToken = default)
    {
        Assert.Equal(ObjectId.Bank, objectClass);
        Game.Menus = Game.Menus with { Stash = true, Inventory = true };
        return Task.FromResult(until?.Invoke() ?? true);
    }

    // (No NPC answers: what is asked is seen by the asking.)
    public Task<bool> OpenDialogAsync(MonsterId npc, CancellationToken cancellationToken = default)
    {
        DialogsAsked++;
        return Task.FromResult(false);
    }

    public Task CloseDialogAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public UiCalibration Load(int width, int height) => throw new IOException("Not calibrated.");

    public void Save(int width, int height, UiCalibration calibration)
    {
    }

    /// <summary>The difficulty the character is in.</summary>
    public Difficulty Difficulty { get; set; }

    public GeneratedAct Act => new() { Difficulty = Difficulty, Levels = [new MapLevel { Id = AreaId.RogueEncampment }] };

    public GeneratedAct? KnownAct => Act;

    private void LeftPanel((int X, int Y) at)
    {
        if (Game.Menus.Cube)
        {
            if (at == Layout.CubeTransmute)
                Transmute();
            else
                Cell(Layout.CubeGrid, at, ItemLocation.Cube, 0);
            return;
        }

        for (var tab = StashPanel.PersonalTab; tab <= StashPanel.RunesTab; tab++)
        {
            if (at == Layout.StashTabs.CentreOf(tab))
                _shown = (tab, _shown.Page);
        }

        if (at == Layout.SharedPageLeft)
            _shown.Page = Math.Max(0, _shown.Page - 1);
        else if (at == Layout.SharedPageRight)
            _shown.Page = Math.Min(Game.Inventory.SharedStashPages - 1, _shown.Page + 1);
        else if (_shown.Tab == StashPanel.PersonalTab)
            Cell(Layout.StashGrid, at, ItemLocation.Stash, 0);
        else if (_shown.Tab == StashPanel.SharedTab)
            Cell(Layout.StashGrid, at, ItemLocation.SharedStash, (byte)(_shown.Page + 1));
    }

    public int Refusals { get; private set; }

    /// <summary>True where an item laid on another trades places with it.</summary>
    public bool Trades { get; init; }

    // A weapon held, clicked on their hand: the one there comes onto the cursor, and their shield into the bag for a two-handed
    // one; with no room for it there the game does nothing.
    private void Wear(Item held)
    {
        var items = Game.Inventory.Items;
        var shield = held.Info!.IsTwoHanded ? items.FirstOrDefault(i => i.Location == ItemLocation.Equipped && i.Class == ItemId.LargeShield) : null;
        var place = shield is null ? null : InventoryPanel.FreePlace(items, 2, 3);
        if (shield is not null && place is null)
        {
            Refusals++;
            return;
        }

        Game.Inventory = new Inventory
        {
            Items = [.. items.Select(i => i.Id == held.Id ? i with { Location = ItemLocation.Equipped, Position = new Point(4, 0) }
                : i.Id == shield?.Id ? i with { Location = ItemLocation.Inventory, Position = new Point(place!.Value.X, place.Value.Y) }
                : i.Location == ItemLocation.Equipped && i.Class == ItemId.Dagger ? i with { Location = ItemLocation.Cursor } : i)],
        };
    }

    // A click on a grid: the item held put down with its middle there, else the one under the pointer picked up.
    private void Cell(PanelGrid grid, (int X, int Y) at, ItemLocation location, byte page)
    {
        var cells = (X: (double)(at.X - grid.X) / grid.Cell, Y: (double)(at.Y - grid.Y) / grid.Cell);
        var items = Game.Inventory.Items;
        if (cells.X < 0 || cells.Y < 0 || cells.X >= grid.Columns || cells.Y >= grid.Rows)
        {
            if (location == ItemLocation.Inventory && items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is { } worn)
                Wear(worn);
            return;
        }

        Item moved, now;
        if (items.FirstOrDefault(i => i.Location == ItemLocation.Cursor) is { } held)
        {
            moved = held;
            now = held with
            {
                Location = location, Page = page,
                Position = new Point((int)Math.Round(cells.X - held.Info!.InventoryWidth / 2.0), (int)Math.Round(cells.Y - held.Info.InventoryHeight / 2.0)),
            };
        }
        else if (items.FirstOrDefault(i => i.Location == location && i.Page == page && i.Position.X <= cells.X && cells.X < i.Position.X + i.Info!.InventoryWidth
                     && i.Position.Y <= cells.Y && cells.Y < i.Position.Y + i.Info.InventoryHeight) is { } under)
            (moved, now) = (under, under with { Location = ItemLocation.Cursor });
        else
            return;
        // (On one other item, it is swapped for it: only where a test means it, by no other click.)
        if (Trades && now.Location != ItemLocation.Cursor
            && new ItemGrid(grid.Columns, grid.Rows, items.Where(i => i.Location == location && i.Page == page)).Covering(now.Position.X, now.Position.Y, now.Info!.InventoryWidth,
                now.Info.InventoryHeight) is [var lying])
        {
            Game.Inventory = Game.Inventory with { Items = [.. items.Where(i => i.Id != moved.Id && i.Id != lying.Id), now, lying with { Location = ItemLocation.Cursor }] };
            return;
        }

        if (now.Location != ItemLocation.Cursor && new ItemGrid(grid.Columns, grid.Rows, items.Where(i => i.Location == location && i.Page == page))
                is var taken && !taken.FitsAt(now.Position.X, now.Position.Y, now.Info!.InventoryWidth, now.Info.InventoryHeight))
            throw new InvalidOperationException($"{now.Class} put on another item at {now.Position}.");
        Game.Inventory = Game.Inventory with { Items = [.. items.Where(i => i.Id != moved.Id), now] };
    }
}
