using System.Collections.Frozen;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Diagnostics.Recording;

// Stage 69 (step 22) of the architecture's migration: what a recording holds and how it is read back, moved verbatim from the
// SampleBot's SnapshotRecorder.cs.

/// <summary>An input sent to the game, as a recording holds it: what (the <c>IGameInput</c> member), where it aimed, the key, the text, and the unit made the hovered one.</summary>
public sealed record RecordedInput(string Input, (int X, int Y)? At = null, int? Key = null, string? Text = null, HoveredUnit? Unit = null);

/// <summary>A line of a recording: a part of the game state read, an input sent, or a count of entries dropped.</summary>
/// <param name="Seconds">When, in seconds from the recording's start.</param>
/// <param name="Thread">The managed thread that read or sent (0 for a count of dropped entries).</param>
public abstract record RecordedEntry(double Seconds, int Thread);

/// <summary>A part of the game state read (see <see cref="IGameReadObserver.Observed"/> for the names), as it was read.</summary>
public sealed record RecordedRead(double Seconds, int Thread, string Read, object? Value) : RecordedEntry(Seconds, Thread);

/// <summary>An input sent.</summary>
public sealed record RecordedSend(double Seconds, int Thread, RecordedInput Input) : RecordedEntry(Seconds, Thread);

/// <summary>Entries dropped because the queue was full.</summary>
public sealed record RecordedDrop(double Seconds, long Count) : RecordedEntry(Seconds, 0);

/// <summary>Reads the recordings <see cref="SnapshotRecorder"/> writes.</summary>
public static class SnapshotRecording
{
    /// <summary>The type each part read is written as, by the name the reader gives it.</summary>
    public static IReadOnlyDictionary<string, JsonTypeInfo> Types { get; } = new Dictionary<string, JsonTypeInfo>(StringComparer.Ordinal)
    {
        ["Snapshot"] = RecordingJson.Default.GameSnapshot,
        ["MainPlayer"] = RecordingJson.Default.MainPlayer,
        ["Players"] = RecordingJson.Default.IReadOnlyListPlayerUnit,
        ["Monsters"] = RecordingJson.Default.IReadOnlyListMonster,
        ["Corpses"] = RecordingJson.Default.IReadOnlyListMonster,
        ["Objects"] = RecordingJson.Default.IReadOnlyListGameObject,
        ["Missiles"] = RecordingJson.Default.IReadOnlyListMissile,
        ["Warps"] = RecordingJson.Default.IReadOnlyListLevelWarp,
        ["Inventory"] = RecordingJson.Default.Inventory,
        ["Party"] = RecordingJson.Default.IReadOnlyListPartyMember,
        ["Hover"] = RecordingJson.Default.NullableHoveredUnit,
        ["Menus"] = RecordingJson.Default.OpenMenus,
        ["Widgets"] = RecordingJson.Default.IReadOnlyDictionaryStringWidget,
        ["Quests"] = RecordingJson.Default.IReadOnlyDictionaryQuestIdQuestStatus,
        ["Save"] = RecordingJson.Default.CharacterSave,
        ["KeyBindings"] = RecordingJson.Default.KeyBindings,
        ["Map"] = RecordingJson.Default.NullableMapContext,
        ["IsInGame"] = RecordingJson.Default.Boolean,
        ["PlayerInWorld"] = RecordingJson.Default.Boolean,
        ["IsOnline"] = RecordingJson.Default.Boolean,
        ["LegacyGraphics"] = RecordingJson.Default.Boolean,
        ["SelectedCharacterName"] = RecordingJson.Default.String,
        ["CharacterSelectionName"] = RecordingJson.Default.String,
        ["OnlineGame"] = RecordingJson.Default.OnlineGameInfo,
        ["TerrorZones"] = RecordingJson.Default.IReadOnlyListAreaId,
        ["RoomCollisions"] = RecordingJson.Default.IReadOnlyListRoomCollision,
        ["LevelRooms"] = RecordingJson.Default.IReadOnlyListLevelRoom,
        ["ItemUnits"] = RecordingJson.Default.IReadOnlyListValueTupleItemIdUnitIdUInt32UInt32ByteUInt32Point,
        ["MonsterUnits"] = RecordingJson.Default.IReadOnlyListValueTupleInt32UInt32Point,
        ["UnitTables"] = RecordingJson.Default.IReadOnlyListValueTupleInt32Int32UInt32Int32UInt32,
        ["ItemBytes"] = RecordingJson.Default.NullableValueTupleByteArrayByteArrayByteArray,
        ["ActMiscBytes"] = RecordingJson.Default.ByteArray,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>
    /// The entries of the recording at <paramref name="path"/>, in order. A last line cut short (the bot stopped while
    /// it was written) is left out; reads of parts not known here are skipped.
    /// </summary>
    public static IEnumerable<RecordedEntry> Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var lines = new StreamReader(stream, Encoding.UTF8);
        while (lines.ReadLine() is { } line)
        {
            if (line.Length == 0)
                continue;
            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(line);
            }
            catch (JsonException) when (lines.EndOfStream)
            {
                yield break;
            }

            using (document)
            {
                if (Parse(document.RootElement) is { } entry)
                    yield return entry;
            }
        }
    }

    private static RecordedEntry? Parse(JsonElement line)
    {
        var seconds = line.TryGetProperty("t", out var t) ? t.GetDouble() : 0;
        var thread = line.TryGetProperty("th", out var th) ? th.GetInt32() : 0;
        if (line.TryGetProperty("read", out var read))
        {
            var name = read.GetString()!;
            return Types.TryGetValue(name, out var type)
                ? new RecordedRead(seconds, thread, name, line.GetProperty("value").Deserialize(type))
                : null;
        }

        if (line.TryGetProperty("input", out var input))
        {
            (int, int)? at = line.TryGetProperty("at", out var a) ? (a[0].GetInt32(), a[1].GetInt32()) : null;
            int? key = line.TryGetProperty("key", out var k) ? k.GetInt32() : null;
            var text = line.TryGetProperty("text", out var x) ? x.GetString() : null;
            HoveredUnit? unit = line.TryGetProperty("unit", out var u)
                ? new HoveredUnit((UnitType)line.GetProperty("unitType").GetUInt32(), new UnitId(u.GetUInt32()))
                : null;
            return new RecordedSend(seconds, thread, new RecordedInput(input.GetString()!, at, key, text, unit));
        }

        if (line.TryGetProperty("dropped", out var dropped))
            return new RecordedDrop(seconds, dropped.GetInt64());
        return null; // the header
    }
}

/// <summary>
/// The JSON of the recordings, generated at build time (no reflection). Properties computed from others are not
/// written (they are computed again when read back). Fields are included for the tuples of the diagnostic reads (as
/// Item1, Item2...); a room's collision words are written as the base64 of their bytes.
/// </summary>
[JsonSourceGenerationOptions(IgnoreReadOnlyProperties = true, IncludeFields = true,
    Converters = [typeof(StatListConverter), typeof(NuintConverter), typeof(WordsConverter)])]
[JsonSerializable(typeof(GameSnapshot))]
[JsonSerializable(typeof(MainPlayer))]
[JsonSerializable(typeof(IReadOnlyList<PlayerUnit>))]
[JsonSerializable(typeof(IReadOnlyList<Monster>))]
[JsonSerializable(typeof(IReadOnlyList<GameObject>))]
[JsonSerializable(typeof(IReadOnlyList<Missile>))]
[JsonSerializable(typeof(IReadOnlyList<LevelWarp>))]
[JsonSerializable(typeof(Inventory))]
[JsonSerializable(typeof(IReadOnlyList<PartyMember>))]
[JsonSerializable(typeof(HoveredUnit?))]
[JsonSerializable(typeof(OpenMenus))]
[JsonSerializable(typeof(IReadOnlyDictionary<string, Widget>))]
[JsonSerializable(typeof(IReadOnlyDictionary<QuestId, QuestStatus>))]
[JsonSerializable(typeof(CharacterSave))]
[JsonSerializable(typeof(KeyBindings))]
[JsonSerializable(typeof(MapContext?))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(OnlineGameInfo))]
[JsonSerializable(typeof(IReadOnlyList<AreaId>))]
[JsonSerializable(typeof(IReadOnlyList<RoomCollision>))]
[JsonSerializable(typeof(IReadOnlyList<LevelRoom>))]
[JsonSerializable(typeof(IReadOnlyList<(ItemId Class, UnitId Id, uint Where, uint Owner, byte Page, uint Flags, Point Position)>))]
[JsonSerializable(typeof(IReadOnlyList<(int Class, uint Mode, Point Position)>))]
[JsonSerializable(typeof(IReadOnlyList<(int Table, int Bucket, uint Type, int Class, uint Id)>))]
[JsonSerializable(typeof((byte[] Unit, byte[] Data, byte[] StatsEx)?))]
[JsonSerializable(typeof(byte[]))]
internal sealed partial class RecordingJson : JsonSerializerContext;

/// <summary>A <see cref="StatList"/> as an array of <c>[stat, value]</c>, or <c>[stat, value, layer]</c> for a layer other than 0.</summary>
internal sealed class StatListConverter : JsonConverter<StatList>
{
    public override StatList Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
            throw new JsonException("A stat list is an array.");
        var stats = new List<Stat>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartArray)
                throw new JsonException("A stat is an array.");
            reader.Read();
            var id = (StatId)reader.GetInt32();
            reader.Read();
            var value = reader.GetInt32();
            reader.Read();
            ushort layer = 0;
            if (reader.TokenType == JsonTokenType.Number)
            {
                layer = reader.GetUInt16();
                reader.Read();
            }

            if (reader.TokenType != JsonTokenType.EndArray)
                throw new JsonException("A stat has two or three numbers.");
            stats.Add(new Stat(id, value, layer));
        }

        return stats.Count == 0 ? StatList.Empty : new StatList(stats);
    }

    public override void Write(Utf8JsonWriter writer, StatList value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var stat in value)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue((int)stat.Id);
            writer.WriteNumberValue(stat.Value);
            if (stat.Layer != 0)
                writer.WriteNumberValue(stat.Layer);
            writer.WriteEndArray();
        }

        writer.WriteEndArray();
    }
}

/// <summary>16-bit words (a room's collision flags) as the base64 of their bytes: a fifth of the size of a number array.</summary>
internal sealed class WordsConverter : JsonConverter<ushort[]>
{
    public override ushort[] Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var bytes = reader.GetBytesFromBase64();
        var words = new ushort[bytes.Length / 2];
        Buffer.BlockCopy(bytes, 0, words, 0, words.Length * 2);
        return words;
    }

    public override void Write(Utf8JsonWriter writer, ushort[] value, JsonSerializerOptions options) =>
        writer.WriteBase64StringValue(System.Runtime.InteropServices.MemoryMarshal.AsBytes(value.AsSpan()));
}

/// <summary>An address (a player unit's) as a number.</summary>
internal sealed class NuintConverter : JsonConverter<nuint>
{
    public override nuint Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => (nuint)reader.GetUInt64();

    public override void Write(Utf8JsonWriter writer, nuint value, JsonSerializerOptions options) => writer.WriteNumberValue((ulong)value);
}
