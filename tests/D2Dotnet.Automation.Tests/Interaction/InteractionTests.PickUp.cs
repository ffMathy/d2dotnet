using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Interaction;

// A click on an item that did nothing: 14 times in runs 2658 to 2665, nearly all straight after the teleport onto the item,
// and each left her standing 2 s.
public sealed partial class InteractionTests
{
    [Fact]
    public async Task An_item_is_clicked_only_once_her_teleport_s_cast_is_over()
    {
        var f = PickUp(out var over, casting: 300);
        f.Navigation.OnClick = _ =>
        {
            // (As the game: a click while she casts is lost.)
            if (f.Clock.Time.GetUtcNow() >= over)
                f.Scene.Inventory = new Inventory();
            return true;
        };
        await f.Loot.PickUpNearbyAsync();
        Assert.Single(f.Navigation.Calls);
        Assert.True(f.Clock.Time.GetUtcNow() <= over.AddMilliseconds(50));
    }

    [Fact]
    public async Task A_click_that_did_nothing_is_made_again_at_once_as_she_stands_idle()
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

    [Fact]
    public async Task No_second_click_while_she_walks_up_to_it()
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
