using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Diagnostics;
using D2Dotnet.Automation.Tests.Steps;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Automation.Steps.Panels;

namespace D2Dotnet.Automation.Tests.Town;

public sealed class LootSaleTests
{
    // The shop did not take the second sale of a visit at its first click, and a bow of 11,386 gold went home unsold.
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(5, false)]
    public async Task An_item_the_shop_does_not_take_at_once_is_clicked_on_it_again(int takenAt, bool sold)
    {
        var scene = new PanelScene();
        var bow = new Item { Id = new UnitId(7), Class = ItemId.ReflexBow, Location = ItemLocation.Inventory, Position = new Point(0, 0) };
        scene.Game.Inventory = new Inventory { Items = [bow], Gold = 100 };
        var drops = 0;
        scene.OnClick = (_, at) =>
        {
            if (!at.Left)
                scene.Change(bow.Id, i => i with { Location = i.Location == ItemLocation.Cursor ? ItemLocation.Inventory : ItemLocation.Cursor });
            else if (++drops == takenAt)
                scene.Game.Inventory = scene.Game.Inventory with { Items = [], Gold = 11_486 };
        };
        await Sale(scene).SellInOpenShopAsync(scene.Ui, [bow]);
        Assert.Equal(sold ? takenAt : 4, drops);
        Assert.Equal(!sold, scene.Game.Inventory.Items.Any(i => i.Location == ItemLocation.Inventory));
    }

    // The shop takes nothing within half a second of the last sale's click: the second item is held until then, not clicked twice.
    [Fact]
    public async Task The_second_sale_waits_out_the_shop_s_half_second()
    {
        var scene = new PanelScene();
        Item Bow(uint id, int x) => new() { Id = new UnitId(id), Class = ItemId.ReflexBow, Location = ItemLocation.Inventory, Position = new Point(x, 0) };
        scene.Game.Inventory = new Inventory { Items = [Bow(7, 0), Bow(8, 4)], Gold = 100 };
        var (drops, refused, last) = (0, 0, DateTimeOffset.MinValue);
        scene.OnClick = (_, at) =>
        {
            if (!at.Left)
            {
                var next = scene.Game.Inventory.Items.First().Id;
                scene.Change(next, i => i with { Location = ItemLocation.Cursor });
                return;
            }

            drops++;
            if (scene.Now - last < TimeSpan.FromMilliseconds(500))
            {
                refused++;
                return;
            }

            last = scene.Now;
            scene.Game.Inventory = scene.Game.Inventory with { Items = [.. scene.Game.Inventory.Items.Where(i => i.Location != ItemLocation.Cursor)], Gold = scene.Game.Inventory.Gold + 1000 };
        };
        await Sale(scene).SellInOpenShopAsync(scene.Ui, scene.Game.Inventory.Items);
        Assert.Empty(scene.Game.Inventory.Items);
        Assert.Equal((2, 0), (drops, refused));
    }

    private static LootSale Sale(PanelScene scene)
    {
        var events = new AutomationEventBus();
        return new LootSale(scene.Game.Reader, scene.Clock, Unused<HeartbeatPlayer>(), Unused<SellPolicy>(), Unused<GearEvaluator>(), Unused<ShopService>(),
            new InventoryPanel(scene.Game.Reader, scene.Input, () => new KeyBindings(), scene.Clock, HdLayout.Default), new NoCursor(), new ProofTrail(new ProofTrailTests.RecordingScreenshots("unused"), events, new AreaArrivalGuard(events)),
            new WantedGuard(new NoWishes(), new Movement.MoveWorld(), scene.Input));
    }

    // (Tal Rasha's belt, put down in Harrogath for want of room, lay there through the next town visit: run4118 22:43:50, 25 December 2026.)
    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(true, true, 0)] // a new game: other units
    [InlineData(false, false, 0)] // not wanted
    public void A_wanted_item_put_down_for_want_of_room_is_told_once_to_the_next_town_visit(bool wanted, bool newGame, int told)
    {
        var scene = new PanelScene();
        var guard = new WantedGuard(new NoWishes { Wanted = wanted }, new Movement.MoveWorld(), scene.Input);
        guard.DropHeld(new Item { Id = new UnitId(7), Class = ItemId.HandAxe }, new Point(1, 1));
        if (newGame)
            guard.ForgetGame();
        Assert.Equal(told, guard.TakePutDown().Count);
        Assert.Empty(guard.TakePutDown());
    }

    private sealed class NoWishes : IWishList
    {
        public bool Wanted { get; init; }

        public Wish? For(Item item) => Wanted ? new Wish(default, "a test's") : null;

        public IReadOnlyDictionary<UnitId, Wish> Reasons => new Dictionary<UnitId, Wish>();

        public IReadOnlyList<OpenWish> Open => [];

        public int Needed(ItemId rune) => 0;

        public void Refresh()
        {
        }
    }

    private sealed class NoCursor : ICursorClearer
    {
        public Task ClearCursorAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    // Not asked for anything by the sale of given items.
    private static T Unused<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
}
