using System.IO.Compression;
using D2Dotnet;
using D2Dotnet.Automation.Diagnostics.Recording;
using D2Dotnet.Game;
using Xunit.Abstractions;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// Makes <c>Golden/moments.jsonl.gz</c> from live recordings (<c>D2DOTNET_EXTRACT_GOLDEN</c>: their paths, separated by
/// <c>;</c>): moments of each kind, spread over the run (a fight, loot on the ground, town, the field), each written as
/// the parts of the game state then, the names in them replaced. Without the variable it does nothing; it is a tool,
/// run once when the fixture is made again (the golden files then too).
/// </summary>
public sealed class GoldenMomentsExtraction(ITestOutputHelper output)
{
    // The most moments of each kind, and how far apart (recorded seconds) two of a kind are at least.
    private static readonly Dictionary<string, (int Most, double Apart)> Kinds = new()
    {
        ["fight"] = (40, 15),
        ["loot"] = (25, 20),
        ["town"] = (12, 60),
        ["field"] = (15, 60),
    };

    // The parts written for a moment (the names, the online game and the diagnostic reads left out).
    private static readonly string[] Parts =
    [
        "MainPlayer", "Players", "Monsters", "Corpses", "Objects", "Inventory", "Party", "Hover", "Menus", "Widgets", "Quests",
        "KeyBindings", "Map", "Missiles", "Warps", "RoomCollisions", "LevelRooms", "IsOnline", "LegacyGraphics", "TerrorZones",
    ];

    private const string Name = "Golden";

    [Fact]
    public void Extract()
    {
        if (Environment.GetEnvironmentVariable("D2DOTNET_EXTRACT_GOLDEN") is not { Length: > 0 } paths)
        {
            output.WriteLine("D2DOTNET_EXTRACT_GOLDEN is not set: no moments extracted.");
            return;
        }

        var plain = Path.Combine(Path.GetTempPath(), $"golden-moments-{Guid.NewGuid():N}.jsonl");
        var counts = Kinds.Keys.ToDictionary(k => k, _ => 0);
        var offset = 0.0;
        using (var recorder = new SnapshotRecorder(plain))
        {
            foreach (var path in paths.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var state = new FakeGameState();
                var last = Kinds.Keys.ToDictionary(k => k, _ => double.MinValue);
                var seconds = 0.0;
                foreach (var entry in SnapshotRecording.Read(path))
                {
                    state.Apply(entry);
                    seconds = entry.Seconds;
                    // (In the world and alive, with what the bot reads once a game read: not a moment of a game loading.)
                    if (entry is not RecordedRead { Read: "MainPlayer" } || state.Snapshot is not { Player: { } player, Map: { } map } s
                        || player.Area == AreaId.None || map.Area != player.Area || player.Position.X == 0 || (player.GetStat(StatId.Life) ?? 0) == 0
                        || s.Inventory.Items.Count == 0 || s.KeyBindings is null || s.KeyBindings.Inventory.VirtualKey() is null || s.Quests.Count == 0)
                        continue;
                    var kind = KindOf(s, player);
                    var (most, apart) = Kinds[kind];
                    if (counts[kind] >= most || seconds - last[kind] < apart)
                        continue;
                    last[kind] = seconds;
                    counts[kind]++;
                    Write(recorder, state, kind);
                }

                offset += seconds;
                output.WriteLine($"{path}: {seconds:F0} s.");
            }
        }

        // (The recorder's thread has written it all once disposed.)
        using (var file = File.Create(GoldenMoments.FixturePath))
        using (var gz = new GZipStream(file, CompressionLevel.SmallestSize))
        using (var source = File.OpenRead(plain))
            source.CopyTo(gz);
        File.Delete(plain);
        output.WriteLine($"{string.Join(", ", counts.Select(c => $"{c.Value} {c.Key}"))} over {offset:F0} s: {new FileInfo(GoldenMoments.FixturePath).Length / 1024} KB.");
    }

    private static string KindOf(GameSnapshot s, MainPlayer player)
    {
        if (player.Area.IsTown())
            return "town";
        if (s.Monsters.Any(m => !m.IsMercenary && !m.IsPet && (m.LifePercent ?? 0) > 0 && m.Position.DistanceTo(player.Position) <= 25))
            return "fight";
        if (s.Inventory.Items.Any(i => i.Location == ItemLocation.Ground && i.Position.DistanceTo(player.Position) <= 20))
            return "loot";
        return "field";
    }

    private static void Write(SnapshotRecorder recorder, FakeGameState state, string kind)
    {
        var s = state.Snapshot;
        foreach (var part in Parts)
        {
            object? value = part switch
            {
                "Save" => null,
                "MainPlayer" => s.Player! with { Name = Name },
                "Players" => s.Players.Select(p => p with { Name = p.IsMainPlayer ? Name : "Player" }).ToList(),
                "Monsters" => s.Monsters,
                "Corpses" => s.Corpses,
                "Objects" => s.Objects.Select(o => o.Owner.Length > 0 ? o with { Owner = Name } : o).ToList(),
                "Inventory" => s.Inventory,
                "Party" => s.Party.Select(p => p with { Name = Name }).ToList(),
                "Hover" => s.Hover,
                "Menus" => s.Menus,
                "Widgets" => s.Widgets,
                "Quests" => s.Quests,
                "KeyBindings" => s.KeyBindings,
                "Map" => s.Map,
                "Missiles" => state.Missiles,
                "Warps" => state.Warps,
                "RoomCollisions" => state.RoomCollisions,
                "LevelRooms" => state.LevelRooms,
                "IsOnline" => s.IsOnline,
                "LegacyGraphics" => s.LegacyGraphics,
                "TerrorZones" => s.TerrorZones,
                _ => throw new InvalidOperationException(part),
            };
            recorder.Observed(part, value);
        }

        recorder.Sent(new RecordedInput("Moment", Text: kind));
    }
}
