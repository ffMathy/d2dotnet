using System.IO.Compression;
using D2Dotnet;
using D2Dotnet.Automation.Diagnostics.Recording;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// One moment of a live run the golden tests decide on: the game as the bot had last read it then (see
/// <see cref="FakeGameState"/>), and what kind of moment it was picked as (a fight, loot on the ground, town, the field).
/// </summary>
internal sealed record Moment(
    int Index,
    string Kind,
    GameSnapshot Snapshot,
    IReadOnlyList<Missile> Missiles,
    IReadOnlyList<LevelWarp> Warps,
    IReadOnlyList<RoomCollision> RoomCollisions,
    IReadOnlyList<LevelRoom> LevelRooms)
{
    /// <summary>The main player (every moment is in a game).</summary>
    public MainPlayer Player => Snapshot.Player!;

    /// <summary>How the golden files name the moment: its number, kind, area and the player's level.</summary>
    public override string ToString() => $"#{Index} {Kind} in {Player.Area} (level {Player.Level})";
}

/// <summary>
/// The moments of the golden tests: <c>Golden/moments.jsonl.gz</c>, picked from live recordings of the SampleBot
/// (<c>--record</c>) by <see cref="GoldenMomentsExtraction"/>, its names replaced. It is a recording itself: each part of
/// the game state written when it changed, and after the parts of a moment an input <c>Moment</c> whose text is its kind.
/// </summary>
internal static class GoldenMoments
{
    /// <summary>The fixture, in the source tree.</summary>
    public static string FixturePath { get; } = Path.Combine(GoldenFile.Folder, "moments.jsonl.gz");

    private static readonly Lazy<IReadOnlyList<Moment>> _all = new(() => Load(FixturePath));

    /// <summary>Every moment of the fixture, in order.</summary>
    public static IReadOnlyList<Moment> All => _all.Value;

    /// <summary>The moments of the gzipped recording at <paramref name="path"/>.</summary>
    public static IReadOnlyList<Moment> Load(string path)
    {
        var plain = Path.Combine(Path.GetTempPath(), $"golden-moments-{Guid.NewGuid():N}.jsonl");
        try
        {
            using (var gz = new GZipStream(File.OpenRead(path), CompressionMode.Decompress))
            using (var file = File.Create(plain))
                gz.CopyTo(file);
            var state = new FakeGameState();
            var moments = new List<Moment>();
            foreach (var entry in SnapshotRecording.Read(plain))
            {
                state.Apply(entry);
                if (entry is RecordedSend { Input: { Input: "Moment", Text: { } kind } })
                    moments.Add(new Moment(moments.Count, kind, state.Snapshot, state.Missiles, state.Warps, state.RoomCollisions, state.LevelRooms));
            }

            return moments;
        }
        finally
        {
            File.Delete(plain);
        }
    }
}
