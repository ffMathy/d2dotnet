using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Interaction;

// The chests opened for what they hold (2026-12-14: "the character doesn't wait long enough to detect what dropped. The character regularly
// ignores gold that was dropped out of such chests").
public sealed partial class InteractionTests
{
    // A click on an object has the game open it, from the given click on.
    private static void Opens(Fixture f, int fromClick = 1)
    {
        var clicks = 0;
        f.Navigation.OnClick = id =>
        {
            if (++clicks >= fromClick && f.Scene.Objects.FindIndex(o => o.Id == id) is >= 0 and var at)
                f.Scene.Objects[at] = f.Scene.Objects[at] with { IsSelectable = false, Mode = 1 };
            return true;
        };
    }

    // (While some monsters alone are come for, for their experience.)
    [Fact]
    public async Task Only_a_sparkling_chest_is_opened_where_the_plain_ones_are_left()
    {
        var f = new Fixture();
        f.Rules.Field.LeavesPlainChests = true;
        Opens(f);
        f.Scene.Objects.Add(Chest());
        await f.Shrines.UseNearbyObjectsAsync();
        Assert.Empty(f.Navigation.Calls);
        f.Scene.Objects[0] = Chest() with { Class = ObjectId.SparklyChest };
        await f.Shrines.UseNearbyObjectsAsync();
        Assert.Single(f.Navigation.Calls);
    }

    private static GameObject Chest() => new() { Id = new UnitId(130), Class = ObjectId.LargeChestRight, Position = new Point(102, 100), IsSelectable = true };

    [Fact]
    public async Task A_chest_whose_first_click_is_lost_is_clicked_again_until_it_is_open()
    {
        var f = new Fixture();
        Opens(f, fromClick: 2);
        f.Scene.Objects.Add(Chest());
        await f.Shrines.UseNearbyObjectsAsync();
        Assert.Equal(2, f.Navigation.Calls.Count(c => c.StartsWith("click Object", StringComparison.Ordinal)));
        Assert.Equal("The LargeChestRight held nothing.", f.ShrineLines.Lines[^1]);
    }

    [Fact]
    public async Task An_open_chests_drop_lies_there_whole_and_is_not_waited_for_longer_than_a_frame_more()
    {
        var f = new Fixture();
        Opens(f);
        f.Scene.Objects.Add(Chest());
        var opened = (DateTimeOffset?)null;
        var looked = DateTimeOffset.MinValue;
        f.Clock.OnWait = () =>
        {
            if (f.Scene.Objects[0].IsSelectable)
                return;
            opened ??= f.Clock.Time.GetUtcNow();
            if (!f.ShrineLines.Lines.Any(l => l.Contains(" dropped ", StringComparison.Ordinal)))
                looked = f.Clock.Time.GetUtcNow();
            f.Scene.Inventory = new Inventory { Items = [Ground(ItemId.Gold, "gold", 1, 1), Ground(ItemId.ChippedRuby, "gold", 1, 1)] };
        };
        await f.Shrines.UseNearbyObjectsAsync();
        Assert.Contains(f.ShrineLines.Lines, l => l.StartsWith("The LargeChestRight dropped Gold, ChippedRuby, all there ", StringComparison.Ordinal));
        Assert.InRange((looked - opened!.Value).TotalMilliseconds, 0, 100);
    }

    [Fact]
    public async Task What_falls_out_one_after_the_other_is_waited_for_until_no_more_comes()
    {
        var f = new Fixture();
        Opens(f);
        f.Scene.Objects.Add(Chest() with { Class = ObjectId.JungleStashObject1 });
        var opened = (DateTimeOffset?)null;
        f.Clock.OnWait = () =>
        {
            if (f.Scene.Objects[0].IsSelectable)
                return;
            var since = f.Clock.Time.GetUtcNow() - (opened ??= f.Clock.Time.GetUtcNow());
            f.Scene.Inventory = new Inventory
            {
                Items = [.. new[] { (At: 270, Id: ItemId.Gold), (At: 390, Id: ItemId.ChippedRuby) }.Where(d => since.TotalMilliseconds >= d.At)
                    .Select(d => Ground(d.Id, "gold", 1, 1))],
            };
        };
        await f.Shrines.UseNearbyObjectsAsync();
        Assert.Contains(f.ShrineLines.Lines, l => l.StartsWith("The JungleStashObject1 dropped Gold, ChippedRuby, all there ", StringComparison.Ordinal));
    }
}
