using System.Drawing;
using System.Drawing.Imaging;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Overlay;
using D2Dotnet.Overlay.Minimap;
using Microsoft.Extensions.Time.Testing;
using Point = D2Dotnet.Point;

namespace D2Dotnet.Automation.Tests.Overlays;

/// <summary>The minimap: what is marked on it, where the ground and a position come together, and which paths it draws.</summary>
public sealed class MinimapTests
{
    private const uint Seed = 77;
    private static readonly DateTime T0 = new(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc);

    // A level of 20 by 20 subtiles whose corner is at 100, 100: floor within, wall all round.
    private static MapLevel Room(IReadOnlyList<Shrine>? shrines = null) => new()
    {
        Id = AreaId.StonyField, IsPlaced = true, Bounds = new Rect(20, 20, 4, 4), Shrines = shrines ?? [],
        Exits = [new LevelExit(AreaId.DarkWood, new Point(18, 10), ExitKind.Warp)],
        Collision = new CollisionMap(20, 20, [.. Enumerable.Range(0, 400).Select(i => i % 20 is 0 or 19 || i / 20 is 0 or 19 ? CollisionMap.BlockPlayer : (ushort)0)]),
    };

    /// <summary>A map for the pictures of the whole overlay.</summary>
    internal static MinimapScene Sample => Over(Room(), routes: new RouteSnapshot([new(105, 105), new(110, 105), new(115, 105)], T0, null, [], T0))
        .Compose(Game(Foe(MonsterId.Zombie, 110, 110), Foe(MonsterId.Andariel, 112, 107, MonsterType.Unique)))!;

    private static MinimapComposer Over(MapLevel level, uint seed = Seed, RouteSnapshot? routes = null)
    {
        var act = new GeneratedAct { Act = ActId.Act1, Seed = Seed, Levels = [level] };
        return new(() => act, () => seed, routes is null ? null : new Routes(routes), null, new FakeTimeProvider(T0));
    }

    private static Monster Foe(MonsterId kind, int x, int y, MonsterType type = MonsterType.Normal, int life = 100) =>
        new() { Class = kind, Position = new Point(x, y), Type = type, Stats = new StatList([new Stat(StatId.Life, life)]) };

    private static OverlayTests.OverlayFakeState Game(params Monster[] monsters) => new()
    {
        Snapshot = new GameSnapshot { Player = new MainPlayer { Position = new Point(105, 105), Area = AreaId.StonyField }, Monsters = monsters },
    };

    [Fact]
    public void Every_living_monster_read_is_marked_however_far_off_and_a_dead_one_is_not()
    {
        var marks = Over(Room()).Compose(Game(Foe(MonsterId.Zombie, 110, 110), Foe(MonsterId.Zombie, 900, 900, MonsterType.Champion), Foe(MonsterId.Zombie, 111, 110, life: 0),
            Foe(MonsterId.Andariel, 112, 110, MonsterType.Unique)))!.Marks;
        Assert.Equal([(MinimapKind.Exit, new Point(118, 110)), (MinimapKind.Monster, new Point(110, 110)), (MinimapKind.Champion, new Point(900, 900)), (MinimapKind.Unique, new Point(112, 110))],
            marks.Select(m => (m.Kind, m.At)));
    }

    [Fact]
    public void A_shrine_of_the_map_is_marked_until_it_is_seen_used_and_stays_unmarked_once_out_of_sight()
    {
        var state = Game();
        var minimap = Over(Room([new Shrine(default, new Point(5, 5))]));
        Assert.Contains(minimap.Compose(state)!.Marks, m => m.Kind == MinimapKind.Shrine && m.At == new Point(105, 105));
        var seen = state.Snapshot;
        state.Snapshot = new GameSnapshot { Player = seen.Player, Objects = [new GameObject { Position = new Point(106, 105), Shrine = ShrineType.RefillShrine }] };
        Assert.DoesNotContain(minimap.Compose(state)!.Marks, m => m.Kind == MinimapKind.Shrine);
        state.Snapshot = seen;
        Assert.DoesNotContain(minimap.Compose(state)!.Marks, m => m.Kind == MinimapKind.Shrine);
    }

    [Fact]
    public void Another_games_map_is_not_drawn_and_without_a_game_there_is_nothing()
    {
        Assert.Null(Over(Room(), seed: Seed + 1).Compose(Game())!.Level);
        Assert.NotNull(Over(Room()).Compose(Game())!.Level);
        Assert.Null(Over(Room()).Compose(new OverlayTests.OverlayFakeState()));
    }

    [Fact]
    public async Task The_ground_lies_under_the_character_and_both_paths_are_drawn_over_it()
    {
        var routes = new RouteSnapshot([new(105, 105), new(110, 105), new(115, 105)], T0, null, [new(105, 105), new(105, 115)], T0);
        var scene = Over(Room(), routes: routes).Compose(Game())!;
        Assert.Equal(3, scene.Walk.Count);
        Assert.Equal([new Point(105, 105), new Point(105, 115)], scene.Teleports);

        using var ground = MinimapGround.Of(scene.Level!);
        var at = MinimapGround.Flat(110.5, 110.5);
        Assert.Equal(200, ground.Picture.GetPixel((int)(at.X - ground.Corner.X), (int)(at.Y - ground.Corner.Y)).A);
        Assert.Equal(0, ground.Picture.GetPixel(0, 0).A);

        using var picture = new Bitmap(480, 480);
        using var g = Graphics.FromImage(picture);
        using var renderer = new MinimapRenderer();
        await DrawWholeAsync(renderer, g, picture.Size, scene);
        // The two ways in the middle, the character above it; the walk goes down to the right of them, the teleport down to the left, ten subtiles.
        Assert.True(picture.GetPixel(240, 240 - 24).B > 200);
        var landing = picture.GetPixel(240 - 96, 240 + 24);
        Assert.True(landing.B > landing.G, $"{landing}");
    }

    // Names as wide as they are long, on a map of 400 by 290 whose positions are world positions.
    private static List<MinimapName> Names(params MinimapMark[] marks) =>
        [.. MinimapNames.Of(marks, p => new PointF(p.X, p.Y), t => new SizeF(6 * t.Length, 12), new Size(400, 290), 1, [new RectangleF(0, 0, 400, 20)])];

    [Fact]
    public void Monsters_of_one_name_standing_together_share_it_and_a_group_apart_has_its_own()
    {
        var names = Names(new(MinimapKind.Monster, new(100, 100), "Zombie"), new(MinimapKind.Monster, new(130, 110), "Zombie"), new(MinimapKind.Monster, new(160, 120), "Zombie"),
            new(MinimapKind.Monster, new(300, 250), "Zombie"), new(MinimapKind.Unique, new(130, 105), "Fallen"), new(MinimapKind.Monster, new(500, 100), "Ghost"));
        Assert.Equal(["Fallen", "Zombie", "Zombie"], names.Select(n => n.Text).Order());
        Assert.Contains(names, n => n.Text == "Zombie" && n.Of == new PointF(130, 110));
        Assert.Contains(names, n => n.Text == "Zombie" && n.Of == new PointF(300, 250));
    }

    [Fact]
    public void Every_name_in_sight_is_written_once_at_least_none_over_another_or_the_levels()
    {
        // (Ten kinds on one spot, in the corner.)
        var names = Names([.. Enumerable.Range(0, 10).Select(i => new MinimapMark(MinimapKind.Monster, new(390 + i, 25), $"Monster {i}"))]);
        Assert.Equal(10, names.Count);
        Assert.All(names, n => Assert.True(new RectangleF(0, 20, 400, 270).Contains(n.Box), $"{n}"));
        Assert.All(names, n => Assert.DoesNotContain(names, o => o != n && o.Box.IntersectsWith(n.Box)));
        Assert.Contains(names, n => n.IsAway);
    }

    // Where a spot is on the map, 0 to 1 from its left and its top.
    private static PointF On(MinimapFrame frame, Point at)
    {
        var (right, down) = (at.X - at.Y - (frame.Middle.X - frame.Middle.Y), at.X + at.Y - (frame.Middle.X + frame.Middle.Y));
        return new PointF(0.5f + 2 * right / (frame.Shown * 400 / 290f), 0.5f + down / frame.Shown);
    }

    // "It should also be nearer to the edge zoom wise, so that it zooms as much as it can without hiding the player and the destination." (29 December 2026)
    [Theory]
    [InlineData(300, 0)]
    [InlineData(0, 300)]
    [InlineData(-150, -150)]
    [InlineData(150, -150)]
    [InlineData(-40, 200)]
    public void A_way_is_shown_as_large_as_it_goes_with_the_character_and_its_end_in_sight_across_from_each_other(int x, int y)
    {
        Point me = new(500, 500), end = new(500 + x, 500 + y);
        var frame = MinimapZoom.Of(me, [me, end], 400 / 290f);
        var (from, to) = (On(frame, me), On(frame, end));
        Assert.All(new[] { from, to }, p => Assert.True(p.X is > 0.03f and < 0.97f && p.Y is > 0.09f and < 0.91f, $"{p}"));
        Assert.True(Math.Abs(from.X - to.X) > 0.9f || Math.Abs(from.Y - to.Y) > 0.78f, $"{from} to {to}");
        Assert.Equal((1f, 1f), (MathF.Round(from.X + to.X, 2), MathF.Round(from.Y + to.Y, 2)));
    }

    [Fact]
    public void With_no_way_the_character_is_in_the_middle_and_on_one_too_long_they_stay_in_sight()
    {
        Assert.Equal(new MinimapFrame(new PointF(500, 500), MinimapZoom.Nearest), MinimapZoom.Of(new(500, 500), [], 400 / 290f));
        var wide = MinimapZoom.Of(new(500, 500), [new(4500, 500)], 400 / 290f);
        Assert.Equal(MinimapZoom.Farthest, wide.Shown);
        var at = On(wide, new(500, 500));
        Assert.True(at.X is > 0.03f and < 0.97f && at.Y is > 0.09f and < 0.91f, $"{at}");
    }

    [Fact]
    public void The_map_glides_out_as_a_way_is_set_and_in_as_the_character_comes_nearer_and_starts_anew_in_a_level()
    {
        var zoom = new MinimapZoom();
        MinimapFrame At(double seconds, int left, AreaId area = AreaId.StonyField) => zoom.Next(area, new(0, 0), [new(left, 0)], 400 / 290f, T0.AddSeconds(seconds));
        static MinimapFrame There(int left) => MinimapZoom.Of(new(0, 0), [new(left, 0)], 400 / 290f);
        Assert.Equal(There(10), At(0, 10));
        var gliding = At(0.1, 300);
        Assert.InRange(gliding.Shown, MinimapZoom.Nearest + 20, There(300).Shown - 50);
        Assert.InRange(At(0.3, 300).Shown, gliding.Shown + 50, There(300).Shown - 1);
        var there = At(5, 300);
        Assert.Equal(There(300).Shown, there.Shown, 5f);
        Assert.Equal(There(300).Middle.X, there.Middle.X, 1f);
        Assert.InRange(At(5.5, 150).Shown, There(150).Shown, there.Shown - 50);
        Assert.Equal(There(10), At(5.6, 10, AreaId.DarkWood));
    }

    [Fact]
    public void The_character_stays_in_sight_while_the_map_glides_after_them()
    {
        var zoom = new MinimapZoom();
        for (var i = 0; i < 40; i++)
        {
            Point me = new(25 * i, 10 * i);
            var at = On(zoom.Next(AreaId.StonyField, me, i % 7 < 4 ? [me, new(1200, 300)] : [], 400 / 290f, T0.AddSeconds(i * 0.1)), me);
            Assert.True(at.X is > 0.03f and < 0.97f && at.Y is > 0.09f and < 0.91f, $"{i}: {at}");
        }
    }

    /// <summary>A real level, drawn as a player would see it: the picture for the docs is written with <c>D2DOTNET_PICTURES</c> set to a folder.</summary>
    [GoldenFact]
    public async Task A_real_level_is_drawn_with_its_walls_and_marks()
    {
        var act = GoldenGame.Install!.Maps.Generate(0x3607656c, Difficulty.Hell, ActId.Act1);
        var level = act[AreaId.JailLevel1];
        var start = level.ToWorld(level.Waypoints[0].Position);
        var state = new OverlayTests.OverlayFakeState { Snapshot = new GameSnapshot { Player = new MainPlayer { Position = start, Area = level.Id } } };
        var scene = new MinimapComposer(() => act, () => act.Seed, null, GoldenGame.Install!.Data.Localization, new FakeTimeProvider(T0)).Compose(state)!;
        Assert.Contains(scene.Marks, m => m.Kind == MinimapKind.Waypoint);
        Assert.Contains(scene.Marks, m => m.Kind == MinimapKind.Exit && m.Name is { Length: > 0 });
        using var picture = new Bitmap(1200, 900);
        using var g = Graphics.FromImage(picture);
        using var renderer = new MinimapRenderer();
        await DrawWholeAsync(renderer, g, picture.Size, scene);
        if (Environment.GetEnvironmentVariable("D2DOTNET_PICTURES") is { Length: > 0 } folder)
            picture.Save(Path.Combine(folder, "minimap.png"), ImageFormat.Png);
        // The floor and the walls take up a good part of it.
        Assert.True(Enumerable.Range(0, 1200 * 900 / 50).Count(i => picture.GetPixel(i * 50 % 1200, i * 50 / 1200) is var c && c.R > c.B + 15) > 1000);
    }

    // The ground is made beside the drawing: the frame after it is made has it.
    private static async Task DrawWholeAsync(MinimapRenderer renderer, Graphics g, Size size, MinimapScene scene)
    {
        renderer.Draw(g, size, scene, 1);
        await renderer.GroundsMade;
        renderer.Draw(g, size, scene, 1);
    }

    private sealed class Routes(RouteSnapshot routes) : IRouteSource
    {
        public RouteSnapshot Read() => routes;
    }
}
