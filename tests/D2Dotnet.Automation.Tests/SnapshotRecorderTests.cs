using System.Collections.Frozen;
using System.Text.Json;
using D2Dotnet;
using D2Dotnet.Automation.Diagnostics.Recording;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Xunit.Abstractions;

namespace D2Dotnet.Automation.Tests;

/// <summary>
/// The SampleBot's <c>--record</c> (stage 2 of the architecture's migration): what it writes replays into a
/// <see cref="FakeGameState"/> equal to what was read, inputs included.
/// </summary>
// (On their own, never beside another test: one of them holds every thread of the pool, and a test beside it whose timer
// or continuation needs the pool would wait seconds for it.)
[CollectionDefinition(nameof(SnapshotRecorderTests), DisableParallelization = true)]
public sealed class SnapshotRecorderCollection;

[Collection(nameof(SnapshotRecorderTests))]
public sealed class SnapshotRecorderTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"recording-{Guid.NewGuid():N}.jsonl");

    public void Dispose() => File.Delete(_path);

    private static readonly MainPlayer Player = new()
    {
        Address = unchecked((nuint)0x7FF6_1234_5678),
        Id = new UnitId(1),
        Name = "Tester",
        Area = AreaId.RogueEncampment,
        Position = new Point(5000, 6000),
        Mode = 1,
        IsMainPlayer = true,
        Stats = new StatList([new Stat(StatId.Life, 300 << 8), new Stat(StatId.MaxLife, 400 << 8), new Stat((StatId)97, 3, 54)]),
        BaseStats = new StatList([new Stat(StatId.Strength, 35)]),
        States = [(StateId)1, (StateId)2],
        Class = CharacterClass.Sorceress,
        // 999 is no skill the enum names: it must come back as a number.
        Skills = new Dictionary<SkillId, SkillPoints> { [SkillId.FireBall] = new(20, 0, 0), [(SkillId)999] = new(1, 2, 3) }.ToFrozenDictionary(),
        LeftSkill = SkillId.FireBall,
        RightSkill = SkillId.Teleport,
        AvailableWaypoints = [AreaId.RogueEncampment],
    };

    private static readonly Item Sword = new()
    {
        Id = new UnitId(77),
        Class = (ItemId)3,
        Info = new ItemInfo((ItemId)3, ItemKind.Weapon, "Sword", "ssd", "ssd", "ssd", "scm", "sbs", "swor", 1, 3, 0, 0)
        {
            RequiredLevel = 5, IsTwoHanded = true, MaxSockets = 2,
        },
        Quality = (ItemQuality)4,
        Position = new Point(2, 1),
        Location = (ItemLocation)1,
        IsIdentified = true,
        Stats = new StatList([new Stat((StatId)21, 5)]),
    };

    private static readonly Inventory Inventory = new()
    {
        Items = [Sword],
        Belt = new Belt { Items = [Sword with { Id = new UnitId(78) }], Equipped = (ItemId)300 },
        Gold = 1234,
        StashGold = [1, 2, 3, 4],
    };

    private static readonly IReadOnlyList<Monster> Monsters =
    [
        new Monster
        {
            Id = new UnitId(9), Class = (MonsterId)5, Type = (MonsterType)1, Mods = [5, 17], SuperUniqueId = 3,
            Position = new Point(5010, 6010), Mode = 2, IsHovered = true,
            Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
        },
    ];

    private static readonly IReadOnlyList<GameObject> Objects =
    [
        new GameObject
        {
            Id = new UnitId(11), Class = (ObjectId)119, Position = new Point(5020, 6020), IsSelectable = true, Mode = 0,
            InteractType = (InteractType)2, Shrine = (ShrineType)3, Owner = "",
        },
    ];

    private static readonly IReadOnlyDictionary<QuestId, QuestStatus> Quests =
        new Dictionary<QuestId, QuestStatus> { [QuestId.Act1DenOfEvil] = (QuestStatus)0x1001 }.ToFrozenDictionary();

    private static readonly IReadOnlyDictionary<string, Widget> Widgets =
        new Dictionary<string, Widget> { ["MainMenuPanel"] = new("MainMenuPanel", true, false) }.ToFrozenDictionary();

    private static readonly KeyBindings Keys = new()
    {
        Inventory = new KeyBinding(new Key(73, 0), default),
        Skills = [.. Enumerable.Range(0, KeyBindings.SkillSlots).Select(i => new SkillBinding((SkillId)i, new KeyBinding(new Key((byte)(112 + i), 0), default)))],
        UseBelt = [.. Enumerable.Range(0, KeyBindings.BeltSlots).Select(i => new KeyBinding(new Key((byte)(49 + i), 0), default))],
    };

    private static void RecordAll(SnapshotRecorder recorder)
    {
        recorder.Observed("MainPlayer", Player);
        recorder.Observed("Players", new PlayerUnit[] { Player, new() { Id = new UnitId(2), IsCorpse = true, Position = new Point(1, 2) } });
        recorder.Observed("Monsters", Monsters);
        recorder.Observed("Corpses", Array.Empty<Monster>());
        recorder.Observed("Objects", Objects);
        recorder.Observed("Missiles", new[] { new Missile { Id = new UnitId(4), Class = 7, Name = "firewall", Position = new Point(3, 4), IsGroundFire = true, Element = "fire" } });
        recorder.Observed("Warps", new[] { new LevelWarp(new UnitId(5), 12, new Point(7, 8)) });
        recorder.Observed("Inventory", Inventory);
        recorder.Observed("Party", new[] { new PartyMember("Tester", AreaId.RogueEncampment, new Point(5000, 6000)) });
        recorder.Observed("Hover", new HoveredUnit(UnitType.Monster, new UnitId(9)));
        recorder.Observed("Menus", new OpenMenus { Inventory = true, Stash = true });
        recorder.Observed("Widgets", Widgets);
        recorder.Observed("Quests", Quests);
        recorder.Observed("KeyBindings", Keys);
        recorder.Observed("Map", new MapContext(123456, Difficulty.Nightmare, AreaId.RogueEncampment));
        recorder.Sent(new RecordedInput("LeftClick", (640, 360)));
        recorder.Sent(new RecordedInput("PressKey", (1, 2), Key: 0x74));
        recorder.Sent(new RecordedInput("TypeText", Text: "5000"));
        recorder.Sent(new RecordedInput("Target", Unit: new HoveredUnit(UnitType.Object, new UnitId(11))));
    }

    // Two values are the same when they write the same JSON (the records hold lists, which compare by reference).
    private static string Json(string read, object? value) => JsonSerializer.Serialize(value, SnapshotRecording.Types[read]);

    [Fact]
    public void A_recording_replays_into_FakeGameState_as_it_was_read()
    {
        using (var recorder = new SnapshotRecorder(_path))
            RecordAll(recorder);

        var state = FakeGameState.Load(_path);
        var s = state.Snapshot;

        Assert.Equal(Json("MainPlayer", Player), Json("MainPlayer", s.Player));
        Assert.Equal(300, (s.Player!.GetStat(StatId.Life) ?? 0) >> 8);
        Assert.Equal(3, s.Player.Stats.GetValue((StatId)97, 54));
        Assert.Equal(Player.Address, s.Player.Address);
        Assert.Equal(new SkillPoints(1, 2, 3), s.Player.Skills[(SkillId)999]);
        Assert.Equal(75, s.Player.LifePercent);
        Assert.True(s.IsInGame);
        Assert.Equal(new PlayerCorpse(new Point(1, 2), false), s.Corpse);
        Assert.Equal(Json("Monsters", Monsters), Json("Monsters", s.Monsters));
        Assert.True(s.Monsters[0].IsHovered);
        Assert.Equal([5, 17], s.Monsters[0].Mods);
        Assert.Equal(Json("Objects", Objects), Json("Objects", s.Objects));
        Assert.Equal(Json("Inventory", Inventory), Json("Inventory", s.Inventory));
        Assert.Equal(Sword, s.Inventory.Items[0] with { }); // a record of values and stats only: equal outright
        Assert.Equal("Sword", s.Inventory.Items[0].Info!.Name);
        Assert.True(s.Inventory.Items[0].Info!.IsTwoHanded);
        Assert.Equal(new HoveredUnit(UnitType.Monster, new UnitId(9)), s.Hover);
        Assert.Equal(new OpenMenus { Inventory = true, Stash = true }, s.Menus);
        Assert.Equal(Widgets["MainMenuPanel"], s.Widgets["MainMenuPanel"]);
        Assert.Equal((QuestStatus)0x1001, s.GetQuestStatus(QuestId.Act1DenOfEvil));
        Assert.Equal(Keys, s.KeyBindings);
        Assert.Equal(new MapContext(123456, Difficulty.Nightmare, AreaId.RogueEncampment), s.Map);
        Assert.Single(s.Party);
        Assert.True(Assert.Single(state.Missiles).IsGroundFire);
        Assert.Equal(new LevelWarp(new UnitId(5), 12, new Point(7, 8)), Assert.Single(state.Warps));
        Assert.Equal(
            [
                new RecordedInput("LeftClick", (640, 360)), new RecordedInput("PressKey", (1, 2), Key: 0x74),
                new RecordedInput("TypeText", Text: "5000"),
                new RecordedInput("Target", Unit: new HoveredUnit(UnitType.Object, new UnitId(11))),
            ],
            state.Inputs);
        Assert.Equal(0, state.Dropped);
    }

    [Fact]
    public void The_reads_outside_a_snapshot_replay_too()
    {
        var room = new RoomCollision(AreaId.KurastDocks, new Rect(100, 200, 3, 2), [0, 1, 4, 0x8000, 0xFFFF, 0x0101]);
        using (var recorder = new SnapshotRecorder(_path))
        {
            recorder.Observed("IsInGame", true);
            recorder.Observed("IsOnline", false);
            recorder.Observed("LegacyGraphics", true);
            recorder.Observed("OnlineGame", new OnlineGameInfo("game", "pass", 60));
            recorder.Observed("TerrorZones", new[] { AreaId.BloodMoor });
            recorder.Observed("RoomCollisions", new[] { room });
            recorder.Observed("LevelRooms", new[] { new LevelRoom(new Rect(1, 2, 3, 4), 2, 17, 1) });
            recorder.Observed("CharacterSelectionName", "Tester");
            recorder.Observed("PlayerInWorld", true);
            recorder.Observed("MonsterUnits", new List<(int Class, uint Mode, Point Position)> { (5, 1, new Point(7, 8)) });
            recorder.Observed("ItemBytes", ((byte[] Unit, byte[] Data, byte[] StatsEx)?)([1, 2], [3], []));
            recorder.Observed("ActMiscBytes", new byte[] { 9, 8 });
        }

        var state = FakeGameState.Load(_path);
        var s = state.Snapshot;
        Assert.True(s.IsInGame);
        Assert.False(s.IsOnline);
        Assert.True(s.LegacyGraphics);
        Assert.Equal(new OnlineGameInfo("game", "pass", 60), s.Game);
        Assert.Equal([AreaId.BloodMoor], s.TerrorZones);
        var read = Assert.Single(state.RoomCollisions);
        Assert.Equal((room.Area, room.Bounds), (read.Area, read.Bounds));
        Assert.Equal(room.Cells, read.Cells);
        Assert.Equal(0x8000, read[new Point(100, 201)]);
        Assert.Equal(new LevelRoom(new Rect(1, 2, 3, 4), 2, 17, 1), Assert.Single(state.LevelRooms));
        Assert.Equal("Tester", state.Last["CharacterSelectionName"]);
        Assert.Equal(true, state.Last["PlayerInWorld"]);
        Assert.Equal((5, 1u, new Point(7, 8)), Assert.Single((IReadOnlyList<(int, uint, Point)>)state.Last["MonsterUnits"]!));
        var bytes = ((byte[] Unit, byte[] Data, byte[] StatsEx)?)state.Last["ItemBytes"];
        Assert.Equal([1, 2], bytes!.Value.Unit);
        Assert.Equal([9, 8], (byte[])state.Last["ActMiscBytes"]!);
    }

    [Fact]
    public void A_whole_snapshot_replays_as_it_was_read()
    {
        var snapshot = new GameSnapshot
        {
            Player = Player, Monsters = Monsters, Objects = Objects, Inventory = Inventory, Quests = Quests, Widgets = Widgets,
            KeyBindings = Keys, IsInGame = true, Menus = new OpenMenus { Waypoint = true },
        };
        using (var recorder = new SnapshotRecorder(_path))
            recorder.Observed("Snapshot", snapshot);

        Assert.Equal(Json("Snapshot", snapshot), Json("Snapshot", FakeGameState.Load(_path).Snapshot));
    }

    [Fact]
    public void A_part_read_again_unchanged_is_written_once()
    {
        using (var recorder = new SnapshotRecorder(_path))
        {
            recorder.Observed("Inventory", Inventory);
            recorder.Observed("Inventory", Inventory with { });
            recorder.Observed("Inventory", Inventory with { Gold = 5 });
            recorder.Dispose();
            Assert.Equal(1, recorder.Counts.Unchanged);
        }

        var reads = SnapshotRecording.Read(_path).OfType<RecordedRead>().ToList();
        Assert.Equal([1234, 5], reads.Select(r => ((Inventory)r.Value!).Gold));
        Assert.Equal(2, FakeGameState.Moments(SnapshotRecording.Read(_path)).Count());
    }

    [Fact]
    public void A_last_line_cut_short_is_left_out()
    {
        using (var recorder = new SnapshotRecorder(_path))
        {
            recorder.Observed("Menus", new OpenMenus { Inventory = true });
            recorder.Observed("Inventory", Inventory);
        }

        var text = File.ReadAllText(_path);
        File.WriteAllText(_path, text[..(text.Length - 20)]);

        var reads = SnapshotRecording.Read(_path).OfType<RecordedRead>().ToList();
        Assert.Equal("Menus", Assert.Single(reads).Read);
    }

    /// <summary>
    /// The drain is woken by the writer, not by the thread pool: with every pool thread busy (tests in parallel, CI)
    /// a recording still holds all that was handed over once disposed. It once waited for a pool work item and was
    /// woken seconds late, past Dispose's end, and the file read back held only its header.
    /// </summary>
    [Fact]
    public void A_recording_is_whole_when_the_thread_pool_is_busy()
    {
        // Not disposed: the blockers still queued when the test ends start after it, and must find the gate open, not
        // disposed (a disposed gate throws on the pool thread and crashes the test host).
        var release = new ManualResetEventSlim();
        ThreadPool.GetMinThreads(out var threads, out _);
        for (var i = 0; i < threads * 4; i++)
            ThreadPool.UnsafeQueueUserWorkItem(_ => release.Wait(), null);
        try
        {
            using (var recorder = new SnapshotRecorder(_path))
            {
                Thread.Sleep(100); // the drain is waiting for an entry
                recorder.Observed("MainPlayer", Player);
            }
        }
        finally
        {
            release.Set();
        }

        Assert.Equal(Json("MainPlayer", Player), Json("MainPlayer", FakeGameState.Load(_path).Snapshot.Player));
    }

    [Fact]
    public void A_full_queue_drops_rather_than_waits_and_says_how_many()
    {
        // A recorder whose queue holds one entry: the reads handed over faster than it writes are dropped and counted.
        using (var recorder = new SnapshotRecorder(_path, capacity: 1))
        {
            for (var i = 0; i < 5000; i++)
                recorder.Observed("Inventory", Inventory with { Gold = i });
        }

        var state = FakeGameState.Load(_path);
        var reads = SnapshotRecording.Read(_path).OfType<RecordedRead>().Count();
        Assert.Equal(5000, reads + state.Dropped);
        Assert.True(state.Dropped > 0);
    }

    /// <summary>
    /// A live recording replays (the stage's proof): the file named by <c>D2DOTNET_RECORDING</c>, when set. Without it
    /// there is no recording to replay here (none is committed: it holds the character and the game's own names).
    /// </summary>
    [Fact]
    public void A_live_recording_replays()
    {
        if (Environment.GetEnvironmentVariable("D2DOTNET_RECORDING") is not { Length: > 0 } path)
        {
            output.WriteLine("D2DOTNET_RECORDING is not set: no live recording replayed.");
            return;
        }

        var entries = SnapshotRecording.Read(path).ToList();
        var state = FakeGameState.Replay(entries);
        var reads = entries.OfType<RecordedRead>().ToList();
        output.WriteLine($"{path}: {entries.Count} entries over {state.Seconds:F0} s, {reads.Count} reads "
                         + $"({string.Join(", ", reads.GroupBy(r => r.Read).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}"))}), "
                         + $"{state.Inputs.Count} inputs ({string.Join(", ", state.Inputs.GroupBy(i => i.Input).Select(g => $"{g.Key} {g.Count()}"))}), {state.Dropped} dropped.");
        output.WriteLine($"Last: level {state.Snapshot.Player?.Level} {state.Snapshot.Player?.Class} in {state.Snapshot.Player?.Area} at "
                         + $"{state.Snapshot.Player?.Position}, life {state.Snapshot.Player?.LifePercent}%, {state.Snapshot.Monsters.Count} monsters, "
                         + $"{state.Snapshot.Inventory.Items.Count} items, {state.Snapshot.Inventory.Gold} gold.");
        Assert.NotEmpty(reads);
        Assert.NotNull(state.Snapshot.Player);
        Assert.NotEmpty(state.Inputs);
        // Every read comes back as it was written.
        foreach (var read in reads)
            Assert.Equal(read.Value is null, Json(read.Read, read.Value) == "null");
    }
}
