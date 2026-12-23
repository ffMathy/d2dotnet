using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Steps;

/// <summary>
/// The panels' waits end when the game shows what they wait for (here 60 ms after each click), not after a fixed time: a
/// rejuvenation potion from the cube took 4 s of standing, a shop 0.4 s before its first click.
/// </summary>
public sealed class PanelWaitTests
{
    private readonly PanelScene _scene = new();

    [Fact]
    public async Task An_item_goes_through_the_cube_as_fast_as_the_game_takes_it()
    {
        var eye = new Item { Id = new UnitId(1), Class = ItemId.KhalimsEye, Position = new Point(9, 3), Location = ItemLocation.Inventory };
        var will = new Item { Id = new UnitId(2), Class = ItemId.KhalimsWill, Position = new Point(0, 0), Location = ItemLocation.Cube };
        _scene.Game.Inventory = new Inventory { Items = [eye] };
        var cube = new CubePanel(_scene.Ui, _scene.Game.Reader, _scene.Clock, HdLayout.Default);
        var began = _scene.Now;

        After(new Inventory { Items = [eye with { Location = ItemLocation.Cursor }] });
        await cube.PickUpFromInventoryAsync(eye, "test");
        After(new Inventory { Items = [eye with { Location = ItemLocation.Cube }] });
        await cube.ClickCellsAsync((0, 0), 1, 1, "test");
        Assert.Equal(ItemLocation.Cube, Assert.Single(_scene.Game.Inventory.Items).Location);
        After(new Inventory { Items = [will] });
        await cube.TransmuteAsync("test");
        Assert.Equal(ItemId.KhalimsWill, Assert.Single(_scene.Game.Inventory.Items).Class);
        After(new Inventory { Items = [will with { Location = ItemLocation.Cursor }] });
        await cube.ClickCellsAsync((0, 0), 1, 1, "test");
        After(new Inventory { Items = [will with { Location = ItemLocation.Inventory }] });
        await cube.PutInInventoryAsync((0, 0), 1, 1, "test");

        Assert.True(_scene.Now - began <= TimeSpan.FromMilliseconds(5 * 80), $"{(_scene.Now - began).TotalMilliseconds} ms");
    }

    [Fact]
    public async Task The_cube_is_not_read_while_its_inputs_still_lie_beside_what_it_makes()
    {
        Item In(uint id, ItemId item) => new() { Id = new UnitId(id), Class = item, Location = ItemLocation.Cube };
        _scene.Game.Inventory = new Inventory { Items = [In(1, ItemId.KhalimsEye)] };
        After(new Inventory { Items = [In(1, ItemId.KhalimsEye), In(2, ItemId.KhalimsWill)] }, then: new Inventory { Items = [In(2, ItemId.KhalimsWill)] });
        await new CubePanel(_scene.Ui, _scene.Game.Reader, _scene.Clock, HdLayout.Default).TransmuteAsync("test");
        Assert.Equal(ItemId.KhalimsWill, Assert.Single(_scene.Game.Inventory.Items).Class);
    }

    [Fact]
    public async Task A_shop_is_used_once_its_goods_stand()
    {
        var began = _scene.Now;
        var good = new Item { Id = new UnitId(1), Class = ItemId.Key, Location = ItemLocation.Vendor };
        _scene.Clock.OnWait = () =>
        {
            if (_scene.Now - began < TimeSpan.FromMilliseconds(60))
                return;
            _scene.Game.Menus = new OpenMenus { NpcShop = true, NpcInteract = true };
            _scene.Game.Inventory = new Inventory { Items = [good] };
        };
        await Shop().ShownAsync("test");
        Assert.True(_scene.Game.Menus.NpcShop);
        Assert.InRange((_scene.Now - began).TotalMilliseconds, 60, 130);
    }

    [Fact]
    public async Task A_dialog_is_closed_as_soon_as_the_game_has_closed_it()
    {
        var scene = new PanelScene();
        scene.Game.Menus = new OpenMenus { NpcInteract = true };
        var began = scene.Now;
        scene.Clock.OnWait = () =>
        {
            if (scene.Now - began >= TimeSpan.FromMilliseconds(60))
                scene.Game.Menus = default;
        };
        await using var host = TestHost.Over(scene.Game, services => services.AddSingleton<D2Dotnet.Automation.World.IGameClock>(scene.Clock));
        await host.GetRequiredService<NpcInteractor>().CloseDialogAsync();
        Assert.InRange((scene.Now - began).TotalMilliseconds, 60, 130);
    }

    [Theory]
    [InlineData(1, true)] // (Meshif's speech kept the menu shut once: "Sail East" is picked at the next opening, never Talk above it.)
    [InlineData(int.MaxValue, false)] // (Never open: no row of it is tried.)
    public async Task A_menu_that_did_not_open_is_opened_again_for_the_same_row(int shut, bool picked)
    {
        var opener = new ShutAtFirst(_scene, shut);
        var menu = new NpcDialog(_scene.Game.Reader, _scene.Input, () => _scene.Game.Player!, _scene.Clock, TestHost.Stand<ILearnedClickStore>(),
            new Lazy<INpcDialogOpener>(opener), TestHost.Stand<IScreenAim>());
        Assert.Equal(picked, await menu.ChooseOptionAsync(MonsterId.Meshif, () => _scene.Input.Keys.Contains(VirtualKeys.Return), settle: 1, option: 1));
        Assert.Equal(picked ? [VirtualKeys.Home, VirtualKeys.Down, VirtualKeys.Return] : [], _scene.Input.Keys);
        Assert.Equal(2, opener.Tries);
    }

    private sealed class ShutAtFirst(PanelScene scene, int shut) : INpcDialogOpener
    {
        public int Tries { get; private set; }

        public Task<bool> OpenDialogAsync(MonsterId npc, CancellationToken cancellationToken = default)
        {
            var open = ++Tries > shut;
            scene.Game.Menus = new OpenMenus { NpcInteract = open };
            return Task.FromResult(open);
        }

        public Task CloseDialogAsync(CancellationToken cancellationToken = default)
        {
            scene.Game.Menus = default;
            return Task.CompletedTask;
        }
    }

    // What the inventory is 60 ms after the next click (and 60 ms after that).
    private void After(Inventory next, Inventory? then = null)
    {
        DateTimeOffset? clicked = null;
        _scene.OnClick = (_, _) => clicked = _scene.Now;
        _scene.Clock.OnWait = () =>
        {
            if (clicked is not { } at || _scene.Now - at < TimeSpan.FromMilliseconds(60))
                return;
            _scene.Game.Inventory = then is not null && _scene.Now - at >= TimeSpan.FromMilliseconds(120) ? then : next;
        };
    }

    private VendorPanel Shop() => new(_scene.Game.Reader, _scene.Ui,
        new NpcDialog(_scene.Game.Reader, _scene.Input, () => _scene.Game.Player!, _scene.Clock, TestHost.Stand<ILearnedClickStore>(),
            new Lazy<INpcDialogOpener>(TestHost.Stand<INpcDialogOpener>), TestHost.Stand<IScreenAim>()), _scene.Clock, HdLayout.Default);
}
