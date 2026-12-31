using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Interaction;

// The blows at an object that takes more than one (the Compelling Orb two, the Hellforge three). In run 2662 the forge's took
// 3.7 to 3.9 s each: a wait of four seconds for what only the last one does, then a walk to another side.
public sealed partial class InteractionTests
{
    [Theory]
    [InlineData(ObjectId.CompellingOrb, 2)]
    [InlineData(ObjectId.HellForge, 3)]
    public async Task An_object_is_struck_blow_after_blow_from_the_same_spot(ObjectId struck, int blows)
    {
        var f = new Fixture();
        f.Scene.Objects.Add(new GameObject { Id = new UnitId(100), Class = struck, Position = new Point(102, 100), IsSelectable = true });
        // Each click: their blow (mode 7) for 300 ms, then the character stands again. A click during one is lost, as in the game.
        var (hits, over) = (0, DateTimeOffset.MinValue);
        f.Movement.Mode = 1;
        f.Navigation.OnClick = _ =>
        {
            if (f.Clock.Time.GetUtcNow() >= over)
                hits++;
            (f.Movement.Mode, over) = (7, f.Clock.Time.GetUtcNow().AddMilliseconds(300));
            return true;
        };
        f.Clock.OnWait = () => f.Movement.Mode = f.Clock.Time.GetUtcNow() >= over ? 1u : 7u;
        var began = f.Clock.Time.GetUtcNow();

        Assert.True(await f.Objects.StrikeObjectAsync(struck, () => hits == blows));

        Assert.Equal(Enumerable.Repeat($"click Object:{(int)struck} 100 at 102,100", blows), f.Navigation.Calls);
        Assert.True(f.Clock.Time.GetUtcNow() - began < TimeSpan.FromMilliseconds(blows * 350));
        Assert.Equal(blows, f.ObjectLines.Lines.Count(l => l.StartsWith("Blow ", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_blow_whose_click_does_not_land_is_tried_from_another_side()
    {
        var f = new Fixture();
        f.Scene.Objects.Add(new GameObject { Id = new UnitId(100), Class = ObjectId.HellForge, Position = new Point(102, 100), IsSelectable = true });
        f.Navigation.OnClick = _ => false;

        // (This fake's walk gets nowhere: it says where the character was going.)
        var walk = await Assert.ThrowsAsync<Automation.World.NavigationStuckException>(() => f.Objects.StrikeObjectAsync(ObjectId.HellForge, () => false));

        Assert.Contains($"on the way to {new Point(106, 100)}", walk.Message, StringComparison.Ordinal);
        Assert.Single(f.Navigation.Calls);
        Assert.Contains(f.ObjectLines.Lines, l => l.EndsWith("from another side.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_object_that_never_gives_way_is_given_up_after_the_most_blows()
    {
        var f = new Fixture();
        f.Movement.Mode = 1;
        f.Scene.Objects.Add(new GameObject { Id = new UnitId(100), Class = ObjectId.HellForge, Position = new Point(102, 100), IsSelectable = true });

        Assert.False(await f.Objects.StrikeObjectAsync(ObjectId.HellForge, () => false, maxStrikes: 4));

        Assert.Equal(4, f.Navigation.Calls.Count);
    }

    // Lut Gholein's waypoint: the first click lost, the character stood for the four seconds it was waited on.
    [Fact]
    public async Task A_use_that_never_begins_is_clicked_again_at_once_from_where_the_character_stands()
    {
        var f = new Fixture();
        f.Movement.Mode = 1;
        f.Scene.Objects.Add(new GameObject { Id = new UnitId(100), Class = ObjectId.Act2Waypoint, Position = new Point(102, 100), IsSelectable = true });
        var clicks = 0;
        f.Navigation.OnClick = _ => ++clicks > 0;
        var began = f.Clock.Time.GetUtcNow();

        Assert.True(await f.Objects.UseObjectAsync(ObjectId.Act2Waypoint, until: () => clicks == 2));

        Assert.Equal(2, f.Navigation.Calls.Count);
        Assert.True(f.Clock.Time.GetUtcNow() - began < TimeSpan.FromSeconds(1));
        Assert.Contains(f.ObjectLines.Lines, l => l.StartsWith("The click on the Act2Waypoint did nothing (the character never moved for it", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_object_is_clicked_once_the_character_stands_not_while_the_character_still_runs_up_to_it()
    {
        var f = new Fixture();
        f.Scene.Objects.Add(new GameObject { Id = new UnitId(100), Class = ObjectId.Act2Waypoint, Position = new Point(102, 100), IsSelectable = true });
        // Running for 100 ms more; a click meanwhile is only a run onto it.
        var stands = f.Clock.Time.GetUtcNow().AddMilliseconds(100);
        f.Movement.Mode = 3;
        f.Clock.OnWait = () => f.Movement.Mode = f.Clock.Time.GetUtcNow() >= stands ? 5u : 3u;
        var opened = false;
        f.Navigation.OnClick = _ =>
        {
            opened = f.Movement.Mode == 5;
            return true;
        };

        Assert.True(await f.Objects.UseObjectAsync(ObjectId.Act2Waypoint, until: () => opened));
        Assert.Single(f.Navigation.Calls);
    }

    // (Rat's nests run at for four seconds from 5 off, twice in a row: run4274 20:12:32-20:12:40, 27 December 2026.)
    [Fact]
    public async Task A_use_the_character_runs_for_and_comes_no_nearer_is_soon_over()
    {
        var f = new Fixture();
        f.Movement.Mode = 1;
        f.Scene.Objects.Add(new GameObject { Id = new UnitId(100), Class = ObjectId.FrozenAnya, Position = new Point(105, 100), IsSelectable = true });
        DateTimeOffset? clicked = null;
        TimeSpan? over = null;
        f.Navigation.OnClick = _ =>
        {
            if (clicked is { } first)
                over ??= f.Clock.Time.GetUtcNow() - first;
            clicked ??= f.Clock.Time.GetUtcNow();
            f.Movement.Mode = over is null ? 3u : 1u;
            return true;
        };
        f.Clock.OnWait = () => f.Movement.Mode = over is not null || clicked is null || f.Clock.Time.GetUtcNow() - clicked > TimeSpan.FromSeconds(1) ? 1u : 3u;

        await f.Objects.UseObjectAsync(ObjectId.FrozenAnya);
        Assert.Contains(f.ObjectLines.Lines, l => l.Contains("runs and comes no nearer", StringComparison.Ordinal));
        Assert.True(over < TimeSpan.FromSeconds(1.5));
    }

    // (A cellar door run at for four seconds from 7 off, bones between: run4570 05:09:52, 31 December 2026.)
    [Theory]
    [InlineData(0, true)] // on the spot
    [InlineData(1, false)] // on a way round
    public void From_farther_off_too_a_run_on_the_spot_is_in_vain(int step, bool inVain)
    {
        var door = new GameObject { Id = new UnitId(100), Class = ObjectId.WoodenGrateDoorRight, Position = new Point(108, 100) };
        var began = new DateTime(2026, 12, 31, 5, 9, 48, DateTimeKind.Utc);
        var nearing = new D2Dotnet.Automation.Interaction.ObjectInteractor.Nearing(door, 8, began);
        var ended = Enumerable.Range(0, 40).Any(i => nearing.InVain(Character() with { Mode = 3, Position = new Point(100, 100 + i * step) }, began.AddMilliseconds(25 * i)));
        Assert.Equal(inVain, ended);
    }

    // Frozen Anya: clicked from 8 away, and the town portal opened at once in place of the walk up to them (run4010 15:41:05).
    [Fact]
    public async Task A_use_with_nothing_to_look_for_lasts_until_the_character_has_come_up_to_the_object()
    {
        var f = new Fixture();
        f.Movement.Mode = 1;
        f.Scene.Objects.Add(new GameObject { Id = new UnitId(100), Class = ObjectId.FrozenAnya, Position = new Point(105, 100), IsSelectable = true });
        DateTimeOffset? there = null;
        f.Navigation.OnClick = _ =>
        {
            there = f.Clock.Time.GetUtcNow().AddMilliseconds(600);
            return true;
        };
        f.Clock.OnWait = () => f.Movement.Mode = there is { } at && f.Clock.Time.GetUtcNow() < at ? 3u : 1u;

        Assert.True(await f.Objects.UseObjectAsync(ObjectId.FrozenAnya));

        Assert.Single(f.Navigation.Calls);
        Assert.True(f.Clock.Time.GetUtcNow() >= there);
    }
}
