using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Interaction;

// A click on an item that did nothing: 14 times in runs 2658 to 2665, nearly all straight after the teleport onto the item,
// and each left them standing 2 s.
public sealed partial class InteractionTests
{
    // (Clicked only once their cast is over: the click through memory waits it out now, MemoryUnitTargeter.CastUnderWay,
    // tested in UnitTargetingTests.)

    [Fact]
    public async Task A_click_that_did_nothing_is_made_again_at_once_as_the_character_stands_idle()
    {
        var f = PickUp(out var start, casting: 0);
        var clicks = 0;
        f.Navigation.OnClick = _ =>
        {
            if (++clicks == 2)
                f.Scene.Inventory = new Inventory();
            return true;
        };
        await f.Loot.PickUpNearbyAsync();
        Assert.Equal(2, clicks);
        Assert.True(f.Clock.Time.GetUtcNow() - start < TimeSpan.FromMilliseconds(250));
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(14, false)] // too far: walked to first
    public async Task What_lies_near_in_the_open_is_clicked_from_where_the_character_stands(int off, bool atOnce)
    {
        var f = new Fixture();
        f.Scene.Inventory = new Inventory { Items = [Ground(ItemId.Gold, ItemTypeCode.Gold, 1, 1) with { Id = new UnitId(70), Position = new Point(100 + off, 100) }] };
        f.Navigation.OnClick = _ =>
        {
            f.Scene.Inventory = new Inventory();
            return true;
        };
        // (The walk there nothing moves them on here: over after the four seconds without coming nearer.)
        var start = f.Clock.Time.GetUtcNow();
        await Record.ExceptionAsync(() => f.Loot.PickUpNearbyAsync());
        Assert.Equal(atOnce, f.Navigation.Calls.Count == 1 && f.Clock.Time.GetUtcNow() - start < TimeSpan.FromSeconds(1));
    }

    // (Gold among the bodies before Nihlathak, gone for and stepped back from ten times; run4526 17:23, 30 December 2026.)
    [Fact]
    public async Task What_lies_among_corpses_that_may_be_blown_up_is_left_for_now()
    {
        var f = PickUp(out _, casting: 0);
        f.WaitsAt = _ => true;
        var clicks = 0;
        f.Navigation.OnClick = _ => ++clicks > 0;
        await f.Loot.PickUpNearbyAsync();
        Assert.Equal(0, clicks);
    }

    [Theory]
    [InlineData(30, true)] // behind them
    [InlineData(8, false)] // this side of them
    public void The_way_to_what_lies_behind_corpses_leads_among_them(int off, bool among) =>
        Assert.Equal(among, D2Dotnet.Automation.Combat.HazardService.LeadsAmongCorpses(new Point(0, 0), new Point(off, 0),
            [new("a corpse", new Point(22, 0), 12, new("reach of a corpse", "A corpse")) { IsCorpse = true }]));

    [Fact]
    public async Task No_second_click_while_the_character_walks_up_to_it()
    {
        var f = PickUp(out var start, casting: 0);
        var clicks = 0;
        f.Navigation.OnClick = _ =>
        {
            clicks++;
            f.Movement.Mode = 2;
            return true;
        };
        f.Clock.OnWait = () =>
        {
            if (f.Clock.Time.GetUtcNow() - start > TimeSpan.FromSeconds(1))
                f.Scene.Inventory = new Inventory();
        };
        await f.Loot.PickUpNearbyAsync();
        Assert.Equal(1, clicks);
    }

    // (Each look at the ground weighed every item lying there anew: 100 to 736 ms, Durance of Hate 2, 14 December 2026, 18:27.)
    [Fact]
    public async Task What_is_left_lying_is_not_weighed_again_until_what_the_character_has_changes()
    {
        var f = new Fixture();
        var weighed = 0;
        f.Rules.Worth = (_, _, _, _, _, _) =>
        {
            weighed++;
            return false;
        };
        var axe = Ground(ItemId.Axe, "axe", 2, 3) with { Id = new UnitId(93), Position = new Point(101, 100) };
        f.Scene.Inventory = new Inventory { Items = [axe] };
        await f.Loot.PickUpNearbyAsync();
        await f.Loot.PickUpNearbyAsync();
        Assert.Equal(1, weighed);
        f.Scene.Inventory = new Inventory { Items = [axe, new Item { Id = new UnitId(94), Class = ItemId.Cap, Location = ItemLocation.Inventory }] };
        await f.Loot.PickUpNearbyAsync();
        Assert.Equal(2, weighed);
    }

    // (All that lay at the council's drops was weighed again after each of nine pick-ups, 150 to 370 ms each time.)
    [Fact]
    public async Task What_lies_farther_off_is_not_weighed_before_the_nearest_wanted_is_picked_up()
    {
        var f = new Fixture();
        var weighed = new List<ItemId>();
        f.Rules.Worth = (item, _, _, _, _, _) =>
        {
            weighed.Add(item.Class);
            return true;
        };
        Item Lying(ItemId id, string code, uint unit, int x) => Ground(id, code, 1, 1) with { Id = new UnitId(unit), Position = new Point(x, 100) };
        f.Scene.Inventory = new Inventory { Items = [Lying(ItemId.Axe, "axe", 93, 110), Lying(ItemId.Cap, "cap", 94, 102)] };
        using var once = new CancellationTokenSource();
        f.Clock.OnWait = once.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Loot.PickUpNearbyAsync(cancellationToken: once.Token));
        Assert.Equal([ItemId.Cap], weighed);
    }

    private static Fixture PickUp(out DateTimeOffset castOver, int casting)
    {
        var f = new Fixture();
        var over = castOver = f.Clock.Time.GetUtcNow().AddMilliseconds(casting);
        f.Movement.Mode = casting > 0 ? 10u : 1u;
        f.Clock.OnWait = () => f.Movement.Mode = f.Clock.Time.GetUtcNow() >= over ? 1u : 10u;
        f.Scene.Inventory = new Inventory { Items = [Ground(ItemId.Gold, ItemTypeCode.Gold, 1, 1) with { Position = new Point(101, 100) }] };
        return f;
    }
}
