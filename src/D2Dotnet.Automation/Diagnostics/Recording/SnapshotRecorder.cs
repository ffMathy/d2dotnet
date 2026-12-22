using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.World;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Diagnostics.Recording;

// Stage 69 (step 22) of the architecture's migration: moved verbatim from the SampleBot (its --record), now the library's: the
// host attaches it to the game's reader (GameAttachment, with GameAttachmentOptions.Record).

/// <summary>
/// Writes down what the bot read of the game and every input it sent, as JSON lines under
/// %LOCALAPPDATA%\D2Dotnet\recordings (one file a run), so the decisions it took can be replayed in tests
/// (<see cref="SnapshotRecording"/>). Turned on by <c>--record</c>.
/// </summary>
/// <remarks>
/// The bot's threads only hand the values over: they go into a bounded queue, and a background thread of its own
/// serializes and writes them, so the bot never waits for the disk. A full queue drops what comes (counted, and the
/// count written down) rather than hold the bot up. A part read again unchanged is not written again (the overlay reads
/// their life ten times a second). Recordings older than two days are deleted, and all of them stay within
/// <see cref="Budget"/> (the oldest go first); a recording that reaches it stops.
/// </remarks>
public sealed class SnapshotRecorder : IGameReadObserver, IDisposable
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
        DetachedStart.Run(_drain.Start);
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
