using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace D2Dotnet.Automation.Tests.World;

/// <summary>
/// The act's map and the grid of their level (stage 69 of the architecture's migration: Bot.Act and Bot.GridHere moved into
/// ActMapCache and WorldGrid): an act generated only on a new act, seed or difficulty; the game's live collision read at
/// most every 500 ms, and each room that differs from the map logged once.
/// </summary>
public sealed class WorldMapTests
{
    // The game as the act map and the grid read it: where the character is, and the rooms loaded round them.
    private sealed class MapWorld : IGameReadSource
    {
        public MapContext? Map { get; set; }

        public List<RoomCollision> Rooms { get; } = [];

        public List<GameObject> Objects { get; } = [];

        public int RoomReads { get; private set; }

        public GameReader Reader => new(new GameProcess(new NoMemory()), GoldenGame.Install!.Data, default(GameOffsets)) { Source = this };

        public T Read<T>(string read)
        {
            if (read == "RoomCollisions")
                RoomReads++;
            return (T)(read switch
            {
                "Map" => Map,
                "RoomCollisions" => (object)Rooms.ToList(),
                "Objects" => Objects.ToList(),
                _ => throw new InvalidOperationException($"A read of {read}, which this fake does not hold."),
            })!;
        }
    }

    private sealed class Lines : ILogger<WorldGrid>
    {
        public List<string> Logged { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Logged.Add(formatter(state, exception));
    }

    private static ActMapCache Maps(MapWorld world) => new(world.Reader, GoldenGame.Install!.Data, GoldenGame.Install.Maps);

    [GoldenFact]
    public void The_act_is_generated_again_only_on_a_new_act_seed_or_difficulty()
    {
        var world = new MapWorld { Map = new MapContext(0x1234, Difficulty.Normal, AreaId.RogueEncampment) };
        var maps = Maps(world);
        var generated = new List<GeneratedAct>();
        maps.Generated += generated.Add;

        var first = maps.Act;
        world.Map = new MapContext(0x1234, Difficulty.Normal, AreaId.BloodMoor);
        Assert.Same(first, maps.Act);
        Assert.Single(generated);
        Assert.Same(first, maps.KnownAct);

        world.Map = new MapContext(0x1234, Difficulty.Normal, AreaId.LutGholein);
        Assert.Equal(ActId.Act2, maps.Act.Act);
        world.Map = new MapContext(0x9999, Difficulty.Normal, AreaId.LutGholein);
        Assert.Equal(0x9999u, maps.Act.Seed);
        world.Map = new MapContext(0x9999, Difficulty.Nightmare, AreaId.LutGholein);
        Assert.Equal(Difficulty.Nightmare, maps.Act.Difficulty);
        _ = maps.Act;
        Assert.Equal(4, generated.Count);

        world.Map = null;
        // (Out of the game: the stop that a new game answers, not the bot's end.)
        Assert.Throws<NotInGameException>(() => maps.Act);
    }

    // (Placed by its row of superuniques.txt, not by its class: the Sewers were searched room by room, run4015, 24 December 2026.)
    [GoldenTheory]
    [InlineData(0x1437E69Eu)]
    [InlineData(0x3CF40E7Au)]
    public void A_super_unique_asked_for_by_its_class_is_found_where_the_level_places_it(uint seed)
    {
        var maps = Maps(new MapWorld { Map = new MapContext(seed, Difficulty.Nightmare, AreaId.LutGholein) });
        var radament = Assert.NotNull(maps.PresetMonster(AreaId.SewersLevel3Act2, MonsterId.Radament));
        var chest = Assert.NotNull(maps.PresetPosition(AreaId.SewersLevel3Act2, ObjectId.HoradricScrollChest));
        Assert.True(radament.DistanceTo(chest) < 15);
        Assert.Null(maps.PresetMonster(AreaId.SewersLevel3Act2, MonsterId.Diablo));
    }

    [GoldenFact]
    public void An_act_taken_in_is_not_generated_again()
    {
        var game = GoldenGame.Install!;
        var world = new MapWorld { Map = new MapContext(0x1234, Difficulty.Normal, AreaId.RogueEncampment) };
        var maps = Maps(world);
        var generated = 0;
        maps.Generated += _ => generated++;
        var act = game.Maps.Generate(0x1234, Difficulty.Normal, ActId.Act1);
        maps.Use(act);
        Assert.Same(act, maps.Act);
        Assert.Equal(0, generated);
        Assert.True(maps.HasRouteToTown(AreaId.BloodMoor, AreaId.RogueEncampment));
        Assert.Equal(1, maps.RouteLength(AreaId.RogueEncampment, AreaId.BloodMoor));
    }

    [GoldenFact]
    public void The_live_collision_is_read_at_most_every_500_ms_and_each_differing_room_logged_once()
    {
        var world = new MapWorld { Map = new MapContext(0x1234, Difficulty.Normal, AreaId.RogueEncampment) };
        var maps = Maps(world);
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var lines = new Lines();
        var grids = new WorldGrid(maps, world.Reader, time, lines);
        var level = maps.Act[AreaId.RogueEncampment];
        var open = new MapGrid(level).NearestWalkable(level.ToWorld(new Point(level.Bounds.Width * 5 / 2, level.Bounds.Height * 5 / 2)), 200)
                   ?? throw new InvalidOperationException("The town has no walkable subtile.");
        // A 3 by 3 room of walls round a subtile the map holds open: it differs.
        world.Rooms.Add(new RoomCollision(AreaId.RogueEncampment, new Rect(open.X - 1, open.Y - 1, 3, 3), Enumerable.Repeat(ushort.MaxValue, 9).ToArray()));

        var grid = grids.GridHere(AreaId.RogueEncampment);
        Assert.Same(grid, grids.KnownGrid);
        Assert.Equal(1, world.RoomReads);
        Assert.False(grid.IsWalkable(open));
        Assert.Single(lines.Logged);
        Assert.StartsWith("The game's collision differs from the map in ", lines.Logged[0]);
        Assert.Contains($"subtiles of RogueEncampment's room at {open.X - 1},{open.Y - 1} (3x3): ", lines.Logged[0]);

        time.Advance(TimeSpan.FromMilliseconds(499));
        Assert.Same(grid, grids.GridHere(AreaId.RogueEncampment));
        Assert.Equal(1, world.RoomReads);

        time.Advance(TimeSpan.FromMilliseconds(1));
        grids.GridHere(AreaId.RogueEncampment);
        Assert.Equal(2, world.RoomReads);
        // The same room again: not logged again.
        Assert.Single(lines.Logged);
        Assert.Null(grids.NearestWalkable(AreaId.RogueEncampment, open, 1));
    }

    // (No path through the Jail for a gate read shut from afar, twice in two minutes: run4124 00:07:12, 26 December 2026.)
    [GoldenFact]
    public void A_shut_door_is_no_wall_once_it_is_out_of_sight()
    {
        var world = new MapWorld { Map = new MapContext(0x1234, Difficulty.Normal, AreaId.RogueEncampment) };
        var maps = Maps(world);
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var grids = new WorldGrid(maps, world.Reader, time, new Lines());
        var level = maps.Act[AreaId.RogueEncampment];
        var at = new MapGrid(level).NearestWalkable(level.ToWorld(new Point(level.Bounds.Width * 5 / 2, level.Bounds.Height * 5 / 2)), 200)
                 ?? throw new InvalidOperationException("The town has no walkable subtile.");
        world.Rooms.Add(new RoomCollision(AreaId.RogueEncampment, new Rect(at.X - 1, at.Y - 1, 3, 3), Enumerable.Repeat(ushort.MaxValue, 9).ToArray()));
        world.Objects.Add(new GameObject { Id = new UnitId(1), Class = ObjectId.DoorGateLeft, Position = at });
        Assert.False(grids.GridHere(AreaId.RogueEncampment).IsWalkable(at)); // in sight: shut, as the game has it
        world.Rooms.Clear();
        world.Objects.Clear();
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(grids.GridHere(AreaId.RogueEncampment).IsWalkable(at));
    }

    private sealed class NoMemory : IProcessMemory
    {
        public uint ProcessId => 0;

        public nuint ModuleBaseAddress => 0;

        public uint ModuleSize => 0;

        public bool TryRead(nuint address, Span<byte> buffer) => throw new InvalidOperationException($"A read of the process at {address:X}.");

        public void Dispose()
        {
        }
    }
}
