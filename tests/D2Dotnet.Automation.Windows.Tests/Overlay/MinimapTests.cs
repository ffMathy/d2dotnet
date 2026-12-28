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
        // The character in the middle; the walk goes down to the right of them, the teleport down to the left.
        Assert.True(picture.GetPixel(240, 240).B > 200);
        var landing = picture.GetPixel(240 - 24, 240 + 12);
        Assert.True(landing.B > landing.G, $"{landing}");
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
