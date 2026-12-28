using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Game;
using D2Dotnet.Extensions.DependencyInjection;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Persistence;

/// <summary>
/// The stores of D2Dotnet.Automation.Persistence (stage 13 of the architecture's migration) read and write the files the
/// SampleBot kept before, at the same paths and in the same formats, so no learned data is lost. Each test works on a
/// copy of <c>Persistence/data</c>: files in today's formats (the waypoints, click points, Trade heights, socket counts,
/// the corpse marker and gear, the chosen difficulty, the interface's calibration, the Cairn Stones and respec markers,
/// the areas too hard to level in and a build's offsets). What a store reads is checked against the old code's reading,
/// kept here verbatim, and what it writes against the bytes the old code wrote for the same values.
/// </summary>
public sealed class PersistentStoresTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "D2Dotnet-stores", Guid.NewGuid().ToString("N"));
    private readonly string _old = Path.Combine(Path.GetTempPath(), "D2Dotnet-stores", Guid.NewGuid().ToString("N"));
    private readonly DataFolder _data;

    public PersistentStoresTests()
    {
        var source = Path.Combine(SourceFolder(), "data");
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(_folder, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }

        Directory.CreateDirectory(_old);
        _data = new DataFolder(_folder);
    }

    public void Dispose()
    {
        foreach (var folder in new[] { _folder, _old })
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public void A_place_is_known_after_ten_packs_that_took_no_more_than_said_across_restarts()
    {
        FoughtPlaces Places() => new(_data, () => ("Testing", Difficulty.Nightmare));
        var places = Places();
        for (var pack = 0; pack < FoughtPlaces.Enough - 1; pack++)
        {
            places.Note(AreaId.RiverOfFlame, 100, 20);
            places.Note(AreaId.CityOfTheDamned, 10, 200);
        }

        Assert.False(places.Known(AreaId.RiverOfFlame));
        places = Places();
        places.Note(AreaId.RiverOfFlame, 100, 20);
        places.Note(AreaId.CityOfTheDamned, 10, 200);
        Assert.True(places.Known(AreaId.RiverOfFlame));
        Assert.False(places.Known(AreaId.CityOfTheDamned));
        Assert.False(new FoughtPlaces(_data, () => ("Testing", Difficulty.Hell)).Known(AreaId.RiverOfFlame));
        Assert.False(new FoughtPlaces(_data, () => null).Known(AreaId.RiverOfFlame));
    }

    [Fact]
    public void A_kind_is_measured_after_three_packs_with_it_by_what_it_took_whatever_the_others_did()
    {
        FoughtKinds Kinds() => new(_data, () => ("Testing", Difficulty.Hell));
        var kinds = Kinds();
        for (var pack = 0; pack < FoughtPlaces.Tries; pack++)
        {
            Assert.Null(kinds.Measured(MonsterId.BoneMage4));
            kinds.Note(MonsterId.BoneMage4, 200, 220);
            kinds.Note(MonsterId.Zombie, 200, 0);
        }

        Assert.Equal(1.1, Kinds().Measured(MonsterId.BoneMage4)!.Value, 3);
        Assert.Equal(FoughtPlaces.LeastMeasured, Kinds().Measured(MonsterId.Zombie));
        Assert.Null(Kinds().Measured(MonsterId.Fallen));
        Assert.Null(new FoughtKinds(_data, () => ("Testing", Difficulty.Nightmare)).Measured(MonsterId.Zombie));
        Assert.Null(new FoughtKinds(_data, () => null).Measured(MonsterId.Zombie));

        // Expected of those standing somewhere: a pack of a kind as much as it took, one of the kind a quarter of it, one not known nothing.
        static IEnumerable<Monster> Of(MonsterId kind, int many) => Enumerable.Range(1, many).Select(i => new Monster { Class = kind, Id = new UnitId((uint)i) });
        Assert.Equal(220, Kinds().Expected(Of(MonsterId.BoneMage4, 9)), 3);
        Assert.Equal(55, Kinds().Expected([.. Of(MonsterId.BoneMage4, 1), .. Of(MonsterId.Zombie, 9), .. Of(MonsterId.Fallen, 9)]), 3);
    }

    [Fact]
    public void A_kind_strikes_its_high_share_never_under_a_fight_the_character_died_in_and_one_not_met_takes_its_way_of_fighting_s()
    {
        StrikeShares Shares() => new(_data, () => ("Testing", Difficulty.Nightmare), kind => kind == MonsterId.FallenShaman);
        var shares = Shares();
        Assert.Equal(1, shares.Of(MonsterId.Zombie));
        // Ten fights of 0.0 to 0.9 of the time striking: the 90th percentile.
        for (var fight = 0; fight < 10; fight++)
            shares.Note(MonsterId.Zombie, 10, fight, died: false);
        shares.Note(MonsterId.Zombie, 0.5, 0.5, died: false); // (too short to tell)
        Assert.Equal(0.8, Shares().Of(MonsterId.Zombie), 3);
        // A kind not met: that of its way of fighting; one that shoots, with nobody of its way met: all the time.
        Assert.Equal(0.8, shares.Of(MonsterId.Fallen), 3);
        Assert.Equal(1, shares.Of(MonsterId.FallenShaman));
        // The character died where it struck all the time.
        shares.Note(MonsterId.Zombie, 10, 10, died: true);
        Assert.Equal(1, shares.Of(MonsterId.Zombie), 3);
    }

    private static string SourceFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    private string In(string name) => Path.Combine(_folder, name);

    private string Old(string name) => Path.Combine(_old, name);

    // The bytes the store wrote are the old code's for the same values.
    private void SameBytes(string name) => Assert.Equal(File.ReadAllBytes(Old(name)), File.ReadAllBytes(In(name)));

    [Fact]
    public void Store_keys_name_the_files_as_before()
    {
        Assert.Equal("click-points", StoreKey.ForProcess("click-points").FileStem);
        Assert.Equal("respec-used", StoreKey.ForDifficulty("respec-used", Difficulty.Normal).FileStem);
        Assert.Equal("respec-used-Nightmare", StoreKey.ForDifficulty("respec-used", Difficulty.Nightmare).FileStem);
        Assert.Equal("gear-Tester", StoreKey.ForCharacter("gear", "Tester").FileStem);
        Assert.Equal("waypoints-Tester", StoreKey.ForCharacterDifficulty("waypoints", "Tester", Difficulty.Normal).FileStem);
        Assert.Equal("waypoints-Tester-Hell", StoreKey.ForCharacterDifficulty("waypoints", "Tester", Difficulty.Hell).FileStem);
        Assert.Equal(StoreKey.ForProcess("a"), StoreKey.ForProcess("a"));
        Assert.NotEqual(StoreKey.ForDifficulty("a", Difficulty.Hell), StoreKey.ForDifficulty("a", Difficulty.Normal));
        Assert.Throws<ArgumentException>(() => StoreKey.ForCharacter("gear", ""));
        Assert.Equal(Path.Combine(_folder, "waypoints-Tester-Hell.txt"),
            _data.PathOf(StoreKey.ForCharacterDifficulty("waypoints", "Tester", Difficulty.Hell), ".txt"));
    }

    [Fact]
    public void Waypoints_are_read_and_written_as_before()
    {
        var store = new WaypointFileStore(_data);
        Assert.Equal(OldWaypoints(In("waypoints-Tester.txt")), store.Load("Tester", Difficulty.Normal));
        Assert.Equal(OldWaypoints(In("waypoints-Tester-Nightmare.txt")), store.Load("Tester", Difficulty.Nightmare));
        Assert.Equal([AreaId.RogueEncampment, AreaId.LutGholein], store.Load("Tester", Difficulty.Nightmare));
        Assert.Empty(store.Load("Tester", Difficulty.Hell));
        Assert.Empty(store.Load("Nobody", Difficulty.Normal));

        AreaId[] areas = [AreaId.RogueEncampment, AreaId.ColdPlains, AreaId.LutGholein];
        store.Save("Tester", Difficulty.Hell, areas);
        File.WriteAllLines(Old("waypoints-Tester-Hell.txt"), areas.Select(a => a.ToString()));
        SameBytes("waypoints-Tester-Hell.txt");
        Assert.Equal(areas, store.Load("Tester", Difficulty.Hell));
    }

    [Fact]
    public void Click_points_and_trade_heights_are_read_and_written_as_before()
    {
        var store = new LearnedClickFileStore(_data, new Dictionary<MonsterId, int> { [MonsterId.Akara] = 166 });
        var points = OldClickPoints(In("click-points.txt"));
        Assert.Equal(3, points.Count);
        foreach (var (kind, point) in points)
        {
            Assert.True(store.TryGetClickPoint(kind, out var read));
            Assert.Equal(point, read);
        }

        Assert.False(store.TryGetClickPoint("Corpse", out _));
        var heights = OldTradeHeights(In("trade-heights.txt"));
        Assert.Equal(142, heights[MonsterId.Asheara]);
        foreach (var (npc, height) in heights)
        {
            Assert.True(store.TryGetTradeHeight(npc, out var read));
            Assert.Equal(height, read);
        }

        store.SetClickPoint("Corpse", (5, -30));
        points["Corpse"] = (5, -30);
        File.WriteAllLines(Old("click-points.txt"), points.Select(p => $"{p.Key}={p.Value.X},{p.Value.Y}"));
        SameBytes("click-points.txt");

        store.SetTradeHeight(MonsterId.Asheara, 154);
        heights[MonsterId.Asheara] = 154;
        File.WriteAllLines(Old("trade-heights.txt"), heights.Select(h => $"{h.Key}={h.Value}"));
        SameBytes("trade-heights.txt");

        // Without a file, the seeds answer; a learned height replaces its NPC's seed.
        var fresh = new LearnedClickFileStore(new DataFolder(_old + "-none"), new Dictionary<MonsterId, int> { [MonsterId.Akara] = 166 });
        Assert.True(fresh.TryGetTradeHeight(MonsterId.Akara, out var seeded));
        Assert.Equal(166, seeded);
        Assert.False(fresh.TryGetTradeHeight(MonsterId.Asheara, out _));
        Assert.False(fresh.TryGetClickPoint("Item", out _));
    }

    [Fact]
    public void Socket_counts_are_read_and_written_as_before()
    {
        var store = new SocketCountFileStore(_data);
        var known = OldSockets(In("known-sockets.txt"));
        Assert.Equal(4, known.Count);
        foreach (var (fingerprint, sockets) in known)
        {
            Assert.True(store.TryGet(fingerprint, out var read));
            Assert.Equal(sockets, read);
        }

        Assert.False(store.TryGet("broken line", out _));
        store.Set("Spetum|Normal||21.0=15=3", 3);
        known["Spetum|Normal||21.0=15=3"] = 3;
        File.WriteAllLines(Old("known-sockets.txt"), known.Select(k => $"{k.Key}={k.Value}"));
        SameBytes("known-sockets.txt");
    }

    [Fact]
    public void The_corpse_marker_and_gear_are_read_and_written_as_before()
    {
        var store = new CorpseFileStore(_data);
        Assert.True(store.Pending);
        Assert.Equal("2026-12-01 10:00:00 in ColdPlains", store.PendingLines().First());
        Assert.Equal(["Magic Amulet", "Rare Ring"], store.PendingLines().Skip(1).Where(l => l.Length > 0));
        Assert.Equal(File.ReadAllText(In("gear.txt")), store.RememberedGear());

        store.ClearPending();
        Assert.False(store.Pending);
        Assert.False(File.Exists(In("corpse-pending.txt")));

        var gear = string.Join('\n', new[] { "Magic Belt", "Unique Shako" });
        store.RememberGear(gear);
        File.WriteAllText(Old("gear.txt"), gear);
        SameBytes("gear.txt");

        var marker = $"2026-12-02 11:00:00 in BlackMarsh\n{store.RememberedGear()}";
        store.MarkPending(marker);
        File.WriteAllText(Old("corpse-pending.txt"), marker);
        SameBytes("corpse-pending.txt");
        Assert.True(store.Pending);

        Assert.Equal("", new CorpseFileStore(new DataFolder(_old + "-none")).RememberedGear());
    }

    [Fact]
    public void The_chosen_difficulty_is_read_and_written_as_before()
    {
        var store = new ChosenDifficultyFileStore(_data);
        Assert.Equal(Difficulty.Nightmare, store.Load());
        store.Save(Difficulty.Hell);
        File.WriteAllText(Old("difficulty.txt"), Difficulty.Hell.ToString());
        SameBytes("difficulty.txt");
        Assert.Equal(Difficulty.Hell, store.Load());

        File.WriteAllText(In("difficulty.txt"), "not a difficulty");
        Assert.Equal(Difficulty.Normal, store.Load());
        Assert.Equal(Difficulty.Normal, new ChosenDifficultyFileStore(new DataFolder(_old + "-none")).Load());
    }

    [Fact]
    public void The_interface_calibration_is_read_and_written_as_before()
    {
        var store = new UiCalibrationFileStore(_data);
        var parts = File.ReadAllText(In("ui-1459x924.txt")).Split(';').Select(int.Parse).ToArray();
        Assert.Equal(new UiCalibration(parts[0], parts[1], parts[2]), store.Load(1459, 924));
        Assert.ThrowsAny<IOException>(() => store.Load(800, 600)); // not calibrated for that size: the caller's catch

        store.Save(1920, 1080, new UiCalibration(2, 20, 20));
        File.WriteAllText(Old("ui-1920x1080.txt"), $"{2};{20};{20}");
        SameBytes("ui-1920x1080.txt");

        File.WriteAllText(In("ui-640x480.txt"), "1;x;2");
        Assert.Throws<FormatException>(() => store.Load(640, 480));
        File.WriteAllText(In("ui-640x480.txt"), "1;2");
        Assert.Throws<IndexOutOfRangeException>(() => store.Load(640, 480));
    }

    [Fact]
    public void The_quest_markers_are_read_and_written_as_before()
    {
        var store = new QuestProgressFileStore(_data);
        Assert.True(store.CairnStonesOpened("Tester", Difficulty.Normal));
        Assert.False(store.CairnStonesOpened("Tester", Difficulty.Nightmare));
        Assert.False(store.CairnStonesOpened("Other", Difficulty.Normal));
        Assert.True(store.RespecUsed(Difficulty.Normal));
        Assert.False(store.RespecUsed(Difficulty.Nightmare));

        store.MarkCairnStonesOpened("Tester", Difficulty.Nightmare, "QuestInitiated");
        File.WriteAllText(Old("cairn-stones-Tester-Nightmare.txt"), "QuestInitiated");
        SameBytes("cairn-stones-Tester-Nightmare.txt");
        Assert.True(store.CairnStonesOpened("Tester", Difficulty.Nightmare));

        store.MarkRespecUsed(Difficulty.Nightmare, "2026-12-02 12:00:00 reset");
        File.WriteAllText(Old("respec-used-Nightmare.txt"), "2026-12-02 12:00:00 reset");
        SameBytes("respec-used-Nightmare.txt");
        Assert.True(store.RespecUsed(Difficulty.Nightmare));
        Assert.False(store.RespecUsed(Difficulty.Hell));
    }

    // (One character's respec is not another's: a Sorceress's in Nightmare put a new Warlock on the plan after it in Normal.)
    [Fact]
    public void A_respec_is_kept_per_character()
    {
        ICharacterRespecs store = new QuestProgressFileStore(_data);
        Assert.False(store.RespecUsed("Velmora", Difficulty.Nightmare));
        store.MarkRespecUsed("Testing", Difficulty.Nightmare, "2026-12-10 21:15:11 reset");
        Assert.True(store.RespecUsed("Testing", Difficulty.Nightmare));
        Assert.False(store.RespecUsed("Velmora", Difficulty.Nightmare));
        Assert.False(store.RespecUsed("Testing", Difficulty.Normal));
        Assert.True(File.Exists(In("respec-used-Testing-Nightmare.txt")));
    }

    [Fact]
    public void The_areas_too_hard_to_level_in_are_read_and_written_as_before()
    {
        var store = new AreaDifficultyFileStore(_data);
        var old = OldTooHard(In("too-hard-to-level.txt"));
        Assert.Equal(3, old.Count);
        Assert.Equal(old, store.Load().ToHashSet());

        var tooHard = new HashSet<(AreaId Area, int Level)>(store.Load()) { (AreaId.DarkWood, 12) };
        store.Save(tooHard);
        File.WriteAllLines(Old("too-hard-to-level.txt"), tooHard.Select(t => $"{t.Area} {t.Level}"));
        SameBytes("too-hard-to-level.txt");
        Assert.Empty(new AreaDifficultyFileStore(new DataFolder(_old + "-none")).Load());
    }

    [Fact]
    public void A_builds_offsets_are_read_and_written_as_before()
    {
        var store = new GameOffsetsFileStore(_data);
        var kept = store.Load(0x6AD81202);
        Assert.Equal(GameOffsets.Parse(File.ReadAllText(Path.Combine(_folder, "offsets", "6AD81202.txt"))), kept);
        Assert.Equal((nuint)0x1EBE5F0, kept!.Value.UnitTable);
        Assert.Null(store.Load(0x12345678));

        store.Save(0x00ABCDEF, kept.Value);
        Directory.CreateDirectory(Path.Combine(_old, "offsets"));
        File.WriteAllText(Path.Combine(_old, "offsets", $"{0x00ABCDEFu:X8}.txt"), kept.Value.ToText());
        SameBytes(Path.Combine("offsets", "00ABCDEF.txt"));
        Assert.Equal(kept, store.Load(0x00ABCDEF));
    }

    [Fact]
    public void A_json_store_keeps_values_by_key()
    {
        var store = new JsonFileStore(_data, StoreTestJson.Default);
        var key = StoreKey.ForCharacterDifficulty("learned", "Tester", Difficulty.Nightmare);
        Assert.Null(store.Get<Dictionary<string, int>>(key));
        store.Set(key, new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 });
        Assert.True(File.Exists(In("learned-Tester-Nightmare.json")));
        Assert.False(File.Exists(In("learned-Tester-Nightmare.json.tmp")));
        Assert.Equal(2, store.Get<Dictionary<string, int>>(key)!["b"]);
        Assert.Equal(0, store.Get<int>(StoreKey.ForProcess("nothing")));
        store.Set(StoreKey.ForProcess("count"), 7);
        Assert.Equal(7, store.Get<int>(StoreKey.ForProcess("count")));
        Assert.True(store.Remove(key));
        Assert.False(store.Remove(key));
        Assert.Null(store.Get<Dictionary<string, int>>(key));
    }

    [Fact]
    public async Task The_bots_stores_are_in_its_folder()
    {
        // (The test run's folder: BotDataFolder points D2DOTNET_DATA at it before any test.)
        await using var provider = new ServiceCollection().AddD2Automation().BuildServiceProvider();
        Assert.Equal(BotDataFolder.Folder, provider.GetRequiredService<DataFolder>().Path);
        Assert.Equal(BotDataFolder.Folder, DataFolder.DefaultPath());
    }

    // ---- The old code's reading, verbatim (Bot.Waypoints, ClickTargets, Shop, Runewords, QuestRunner) ----

    private static List<AreaId> OldWaypoints(string file)
    {
        var known = new List<AreaId>();
        foreach (var line in File.Exists(file) ? File.ReadAllLines(file) : [])
        {
            if (Enum.TryParse<AreaId>(line, out var area))
                known.Add(area);
        }

        return known;
    }

    private static Dictionary<string, (int X, int Y)> OldClickPoints(string file)
    {
        var points = new Dictionary<string, (int X, int Y)>();
        foreach (var line in File.Exists(file) ? File.ReadAllLines(file) : [])
        {
            var parts = line.Split('=', ',');
            if (parts.Length == 3 && int.TryParse(parts[1], out var x) && int.TryParse(parts[2], out var y))
                points[parts[0]] = (x, y);
        }

        return points;
    }

    private static Dictionary<MonsterId, int> OldTradeHeights(string file)
    {
        var heights = new Dictionary<MonsterId, int> { [MonsterId.Akara] = 166 };
        foreach (var line in File.Exists(file) ? File.ReadAllLines(file) : [])
        {
            var parts = line.Split('=');
            if (parts.Length == 2 && Enum.TryParse<MonsterId>(parts[0], out var npc) && int.TryParse(parts[1], out var height))
                heights[npc] = height;
        }

        return heights;
    }

    private static Dictionary<string, int> OldSockets(string file)
    {
        var known = new Dictionary<string, int>();
        foreach (var line in File.Exists(file) ? File.ReadAllLines(file) : [])
        {
            var at = line.LastIndexOf('=');
            if (at > 0 && int.TryParse(line[(at + 1)..], out var sockets))
                known[line[..at]] = sockets;
        }

        return known;
    }

    private static HashSet<(AreaId, int)> OldTooHard(string file) =>
        File.Exists(file)
            ? File.ReadAllLines(file).Select(l => l.Split(' ')).Where(p => p.Length == 2 && Enum.TryParse<AreaId>(p[0], out _) && int.TryParse(p[1], out _))
                .Select(p => (Enum.Parse<AreaId>(p[0]), int.Parse(p[1]))).ToHashSet()
            : [];
}

/// <summary>The types the JSON store test keeps (source-generated, as a bot's own context would be).</summary>
[JsonSerializable(typeof(Dictionary<string, int>))]
[JsonSerializable(typeof(int))]
internal sealed partial class StoreTestJson : JsonSerializerContext;
