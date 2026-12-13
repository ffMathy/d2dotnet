using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using D2Dotnet;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;

/// <summary>
/// Writes down what the bot read of the game and every input it sent, as JSON lines under
/// %LOCALAPPDATA%\D2Dotnet\recordings (one file a run), so the decisions it took can be replayed in tests
/// (<see cref="SnapshotRecording"/>). Turned on by <c>--record</c>.
/// </summary>
/// <remarks>
/// The bot's threads only hand the values over: they go into a bounded queue, and a background thread of its own
/// serializes and writes them, so the bot never waits for the disk. A full queue drops what comes (counted, and the
/// count written down) rather than hold the bot up. A part read again unchanged is not written again (the overlay reads
/// her life ten times a second). Recordings older than two days are deleted, and all of them stay within
/// <see cref="Budget"/> (the oldest go first); a recording that reaches it stops.
/// </remarks>
internal sealed class SnapshotRecorder : IGameReadObserver, IDisposable
{
    /// <summary>The most the recordings may take on disk: 1 GB, a rolling window (as the screenshots).</summary>
    public const long Budget = 1L << 30;

    /// <summary>Where the recordings go, in the bot's folder.</summary>
    public static string FolderIn(DataFolder data) => System.IO.Path.Combine(data.Path, "recordings");

    // A read or an input handed over, with when and on which thread.
    private readonly record struct Entry(long Timestamp, int Thread, string? Read, object? Value, RecordedInput? Input);

    // The hand-over: a queue of at most _capacity entries, and the signal the drain waits on. Not a Channel: its
    // reader is woken by a work item queued to the thread pool, so on a busy pool the drain slept for seconds with
    // entries waiting (and past Dispose's end). Here the writer wakes the drain itself.
    private readonly ConcurrentQueue<Entry> _queue = new();
    private readonly ManualResetEventSlim _signal = new(false);
    private readonly int _capacity;
    private int _queued;
    private volatile bool _completed;
    private readonly Stream _file;
    private readonly Thread _drain;
    private readonly long _started = Stopwatch.GetTimestamp();
    private readonly Dictionary<string, byte[]> _last = new(StringComparer.Ordinal);
    private readonly ArrayBufferWriter<byte> _buffer = new(64 * 1024);
    private readonly Utf8JsonWriter _json;
    private readonly long _budget;
    private readonly ActivityLog? _log;
    private long _dropped, _droppedWritten, _written, _lines, _unchanged;
    private bool _full;

    /// <summary>The file written.</summary>
    public string Path { get; }

    /// <summary>
    /// A recorder writing to <paramref name="path"/>, at most <paramref name="budget"/> bytes (<paramref name="log"/> told
    /// when they are reached).
    /// </summary>
    public SnapshotRecorder(string path, long budget = Budget, int capacity = 16384, ActivityLog? log = null)
    {
        _log = log;
        Path = path;
        _budget = budget;
        _capacity = capacity;
        _file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16);
        _json = new Utf8JsonWriter(_buffer);
        WriteLine(w =>
        {
            w.WriteNumber("recording", 1);
            w.WriteString("started", DateTime.UtcNow);
        });
        _drain = new Thread(Drain) { IsBackground = true, Name = "SnapshotRecorder", Priority = ThreadPriority.BelowNormal };
        D2Dotnet.Automation.World.DetachedStart.Run(_drain.Start);
    }

    /// <summary>
    /// Starts recording what <paramref name="reader"/> reads, in a new file of <see cref="FolderIn"/> (old recordings
    /// deleted first, see the remarks).
    /// </summary>
    public static SnapshotRecorder Start(GameReader reader, DataFolder data, ActivityLog log)
    {
        var folder = FolderIn(data);
        Directory.CreateDirectory(folder);
        var kept = Tidy(folder);
        var recorder = new SnapshotRecorder(System.IO.Path.Combine(folder, $"{DateTime.Now:yyyyMMdd-HHmmss}.jsonl"), Budget - kept, log: log);
        reader.Observer = recorder;
        return recorder;
    }

    // Recordings older than two days go, then the oldest until the rest are within half the budget; returns what the
    // rest take (the new one gets what is left of the budget, at least half).
    private static long Tidy(string folder)
    {
        var files = new DirectoryInfo(folder).GetFiles("*.jsonl").OrderBy(f => f.LastWriteTimeUtc).ToList();
        var total = files.Sum(f => f.Length);
        foreach (var file in files)
        {
            if (file.LastWriteTimeUtc >= DateTime.UtcNow.AddDays(-2) && total <= Budget / 2)
                break;
            total -= file.Length;
            try
            {
                file.Delete();
            }
            catch (IOException)
            {
                total += file.Length; // still open (by a bot still running): kept
            }
        }

        return total;
    }

    /// <summary>How many lines were written, how many reads were left out as unchanged, and how many were dropped.</summary>
    public (long Lines, long Unchanged, long Dropped) Counts => (Interlocked.Read(ref _lines), Interlocked.Read(ref _unchanged), Interlocked.Read(ref _dropped));

    /// <inheritdoc/>
    public void Observed(string read, object? value) =>
        Hand(new Entry(Stopwatch.GetTimestamp(), Environment.CurrentManagedThreadId, read, value, null));

    /// <summary>An input sent to the game.</summary>
    public void Sent(RecordedInput input) =>
        Hand(new Entry(Stopwatch.GetTimestamp(), Environment.CurrentManagedThreadId, null, null, input));

    // Queues the entry (dropped and counted when the queue is full, nothing once disposed) and wakes the drain.
    private void Hand(Entry entry)
    {
        if (_completed)
            return;
        if (Interlocked.Increment(ref _queued) > _capacity)
        {
            Interlocked.Decrement(ref _queued);
            Interlocked.Increment(ref _dropped);
            return;
        }

        _queue.Enqueue(entry);
        if (!_signal.IsSet)
            _signal.Set();
    }

    private void Drain()
    {
        try
        {
            DrainAll();
        }
        finally
        {
            // Closed here, by the thread that writes it, once all is written: never under a write still going.
            _file.Dispose();
            _json.Dispose();
        }
    }

    private void DrainAll()
    {
        while (true)
        {
            // Blocks this thread alone (no thread pool). Reset before the queue is read: an entry queued after the
            // read sets the signal again, so none is left waiting.
            _signal.Wait();
            _signal.Reset();
            var last = _completed; // read before the queue: all queued before Dispose is written below
            while (_queue.TryDequeue(out var entry))
            {
                Interlocked.Decrement(ref _queued);
                Write(entry);
            }
            var dropped = Interlocked.Read(ref _dropped);
            if (dropped != _droppedWritten)
            {
                var more = dropped - _droppedWritten;
                _droppedWritten = dropped;
                WriteLine(w =>
                {
                    w.WriteNumber("t", Seconds(Stopwatch.GetTimestamp()));
                    w.WriteNumber("dropped", more);
                });
            }

            _file.Flush();
            if (last)
                return;
        }
    }

    private double Seconds(long timestamp) => Math.Round(Stopwatch.GetElapsedTime(_started, timestamp).TotalSeconds, 3);

    private void Write(Entry entry)
    {
        if (entry.Read is { } read)
        {
            if (!SnapshotRecording.Types.TryGetValue(read, out var type))
                return;
            _buffer.ResetWrittenCount();
            _json.Reset(_buffer);
            JsonSerializer.Serialize(_json, entry.Value, type);
            _json.Flush();
            var value = _buffer.WrittenSpan;
            if (_last.TryGetValue(read, out var last) && value.SequenceEqual(last))
            {
                Interlocked.Increment(ref _unchanged);
                return;
            }

            var bytes = value.ToArray();
            _last[read] = bytes;
            WriteLine(w =>
            {
                w.WriteNumber("t", Seconds(entry.Timestamp));
                w.WriteNumber("th", entry.Thread);
                w.WriteString("read", read);
                w.WritePropertyName("value");
                w.WriteRawValue(bytes, skipInputValidation: true);
            });
        }
        else if (entry.Input is { } input)
        {
            WriteLine(w =>
            {
                w.WriteNumber("t", Seconds(entry.Timestamp));
                w.WriteNumber("th", entry.Thread);
                w.WriteString("input", input.Input);
                if (input.At is { } at)
                {
                    w.WriteStartArray("at");
                    w.WriteNumberValue(at.X);
                    w.WriteNumberValue(at.Y);
                    w.WriteEndArray();
                }

                if (input.Key is { } key)
                    w.WriteNumber("key", key);
                if (input.Text is { } text)
                    w.WriteString("text", text);
                if (input.Unit is { } unit)
                {
                    w.WriteNumber("unitType", (uint)unit.Type);
                    w.WriteNumber("unit", unit.Id.Value);
                }
            });
        }
    }

    // One JSON object on a line of its own; nothing more once the budget is reached.
    private void WriteLine(Action<Utf8JsonWriter> write)
    {
        if (_full)
            return;
        var line = new ArrayBufferWriter<byte>(256);
        using (var w = new Utf8JsonWriter(line))
        {
            w.WriteStartObject();
            write(w);
            w.WriteEndObject();
        }

        if (_written + line.WrittenCount + 1 > _budget)
        {
            _full = true;
            _log?.Write($"The recording {Path} reached {_budget / (1 << 20)} MB: nothing more is written to it.");
            return;
        }

        _file.Write(line.WrittenSpan);
        _file.WriteByte((byte)'\n');
        _written += line.WrittenCount + 1;
        Interlocked.Increment(ref _lines);
    }

    /// <summary>Writes what is still queued, closes the file, and returns once it is closed.</summary>
    /// <remarks>
    /// The drain runs below normal priority so as never to hold the bot up; at the end it is raised to normal, since
    /// below it busy threads can starve it for seconds (Windows boosts a starved thread only after about four). It
    /// waits on nothing but its own signal and the disk, so it is waited for to the end: a recording read after
    /// Dispose holds everything handed over before it.
    /// </remarks>
    public void Dispose()
    {
        _completed = true;
        _signal.Set();
        try
        {
            _drain.Priority = ThreadPriority.Normal;
        }
        catch (ThreadStateException)
        {
            // already done
        }

        _drain.Join();
    }
}

/// <summary>An input sent to the game, as a recording holds it: what (the <see cref="IGameInput"/> member), where it aimed, the key, the text, and the unit made the hovered one.</summary>
internal sealed record RecordedInput(string Input, (int X, int Y)? At = null, int? Key = null, string? Text = null, HoveredUnit? Unit = null);

/// <summary>A line of a recording: a part of the game state read, an input sent, or a count of entries dropped.</summary>
/// <param name="Seconds">When, in seconds from the recording's start.</param>
/// <param name="Thread">The managed thread that read or sent (0 for a count of dropped entries).</param>
internal abstract record RecordedEntry(double Seconds, int Thread);

/// <summary>A part of the game state read (see <see cref="IGameReadObserver.Observed"/> for the names), as it was read.</summary>
internal sealed record RecordedRead(double Seconds, int Thread, string Read, object? Value) : RecordedEntry(Seconds, Thread);

/// <summary>An input sent.</summary>
internal sealed record RecordedSend(double Seconds, int Thread, RecordedInput Input) : RecordedEntry(Seconds, Thread);

/// <summary>Entries dropped because the queue was full.</summary>
internal sealed record RecordedDrop(double Seconds, long Count) : RecordedEntry(Seconds, 0);

/// <summary>Reads the recordings <see cref="SnapshotRecorder"/> writes.</summary>
internal static class SnapshotRecording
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
    };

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
