using D2Dotnet;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Tests;

/// <summary>
/// The game state as a recording of the SampleBot (<c>--record</c>, <see cref="SnapshotRecorder"/>) replays it: each
/// part read puts its value into <see cref="Snapshot"/> (the main player, the monsters, the inventory...), so the
/// snapshot is the game as the bot last saw it at that moment; each input sent is kept in <see cref="Inputs"/>.
/// </summary>
internal sealed class FakeGameState
{
    /// <summary>The game as last read.</summary>
    public GameSnapshot Snapshot { get; private set; } = new();

    /// <summary>The missiles as last read (they are not part of a <see cref="GameSnapshot"/>).</summary>
    public IReadOnlyList<Missile> Missiles { get; private set; } = [];

    /// <summary>The level warps as last read (they are not part of a <see cref="GameSnapshot"/>).</summary>
    public IReadOnlyList<LevelWarp> Warps { get; private set; } = [];

    /// <summary>When the last entry applied was written, in seconds from the recording's start.</summary>
    public double Seconds { get; private set; }

    /// <summary>The inputs sent so far, in order.</summary>
    public List<RecordedInput> Inputs { get; } = [];

    /// <summary>How many entries were dropped by the recorder so far (its channel was full).</summary>
    public long Dropped { get; private set; }

    /// <summary>The state after every entry of the recording at <paramref name="path"/>.</summary>
    public static FakeGameState Load(string path) => Replay(SnapshotRecording.Read(path));

    /// <summary>The state after every one of <paramref name="entries"/>.</summary>
    public static FakeGameState Replay(IEnumerable<RecordedEntry> entries)
    {
        var state = new FakeGameState();
        foreach (var entry in entries)
            state.Apply(entry);
        return state;
    }

    /// <summary>
    /// The snapshot after each read of <paramref name="entries"/>, with when it was read: the moments a decision of the
    /// bot could have been taken on.
    /// </summary>
    public static IEnumerable<(double Seconds, GameSnapshot Snapshot)> Moments(IEnumerable<RecordedEntry> entries)
    {
        var state = new FakeGameState();
        foreach (var entry in entries)
        {
            state.Apply(entry);
            if (entry is RecordedRead)
                yield return (state.Seconds, state.Snapshot);
        }
    }

    /// <summary>Applies one entry of a recording.</summary>
    public void Apply(RecordedEntry entry)
    {
        Seconds = entry.Seconds;
        switch (entry)
        {
            case RecordedSend send:
                Inputs.Add(send.Input);
                break;
            case RecordedDrop drop:
                Dropped += drop.Count;
                break;
            case RecordedRead read:
                Apply(read.Read, read.Value);
                break;
        }
    }

    private void Apply(string read, object? value)
    {
        var s = Snapshot;
        switch (read)
        {
            case "Snapshot":
                Snapshot = (GameSnapshot)value!;
                break;
            case "MainPlayer":
                Snapshot = s with { Player = (MainPlayer?)value, IsInGame = value is not null };
                break;
            case "Players":
                var players = (IReadOnlyList<PlayerUnit>)value!;
                var corpse = players.FirstOrDefault(p => p.IsCorpse);
                Snapshot = s with
                {
                    Players = players,
                    Corpse = corpse is null ? null : new PlayerCorpse(corpse.Position, corpse.IsHovered),
                    IsInGame = players.Any(p => p.IsMainPlayer),
                };
                break;
            case "Monsters":
                Snapshot = s with { Monsters = (IReadOnlyList<Monster>)value! };
                break;
            case "Corpses":
                Snapshot = s with { Corpses = (IReadOnlyList<Monster>)value! };
                break;
            case "Objects":
                Snapshot = s with { Objects = (IReadOnlyList<GameObject>)value! };
                break;
            case "Inventory":
                Snapshot = s with { Inventory = (Inventory)value! };
                break;
            case "Party":
                Snapshot = s with { Party = (IReadOnlyList<PartyMember>)value! };
                break;
            case "Hover":
                Snapshot = s with { Hover = (HoveredUnit?)value };
                break;
            case "Menus":
                Snapshot = s with { Menus = (OpenMenus)value! };
                break;
            case "Widgets":
                Snapshot = s with { Widgets = (IReadOnlyDictionary<string, Widget>)value! };
                break;
            case "Quests":
                Snapshot = s with { Quests = (IReadOnlyDictionary<QuestId, QuestStatus>)value! };
                break;
            case "KeyBindings":
                Snapshot = s with { KeyBindings = (KeyBindings)value! };
                break;
            case "Map":
                Snapshot = s with { Map = (MapContext?)value };
                break;
            case "Missiles":
                Missiles = (IReadOnlyList<Missile>)value!;
                break;
            case "Warps":
                Warps = (IReadOnlyList<LevelWarp>)value!;
                break;
            default:
                throw new InvalidDataException($"A read of {read}, which the replay does not know.");
        }
    }
}
