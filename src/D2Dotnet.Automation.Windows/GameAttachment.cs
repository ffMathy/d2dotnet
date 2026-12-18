using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Diagnostics.Recording;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Data;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Windows;

// Stage 69 (step 22) of the architecture's migration: moved verbatim from the SampleBot's GoalHost.Run.cs (Program.cs's until
// stage 65) with its comments: one bot at a time, the game started when it does not run, its process attached, the
// offsets, the recording, the hook. The SampleBot's name is an option now; the steps' order and their lines are as they were.

/// <summary>
/// The running game, attached: its process and the reader of its memory, the input hook in it (none for a read-only look)
/// and the recording when one is made. Made before the game's provider, as which input is registered depends on the hook
/// (<see cref="GameAttachmentServiceCollectionExtensions.AddAttachedGame"/>); disposed after it.
/// </summary>
public sealed class GameAttachment : IDisposable
{
    private readonly Mutex? _single;
    private UnseenFrames? _frames;

    /// <summary>A game attached already.</summary>
    /// <param name="process">The game's process; disposed with this.</param>
    /// <param name="reader">The reader of its memory.</param>
    /// <param name="hook">The input hook in it, or null for a look that sends no input; disposed with this.</param>
    /// <param name="recorder">What writes down the reads and the input, or null; disposed with this.</param>
    public GameAttachment(GameProcess process, GameReader reader, InputHook? hook = null, SnapshotRecorder? recorder = null)
        : this(process, reader, hook, recorder, single: null)
    {
    }

    private GameAttachment(GameProcess process, GameReader reader, InputHook? hook, SnapshotRecorder? recorder, Mutex? single)
    {
        ArgumentNullException.ThrowIfNull(process);
        ArgumentNullException.ThrowIfNull(reader);
        (Process, Reader, Hook, Recorder, _single) = (process, reader, hook, recorder, single);
    }

    /// <summary>The game's process.</summary>
    public GameProcess Process { get; }

    /// <summary>The reader of its memory.</summary>
    public GameReader Reader { get; }

    /// <summary>The input hook in it; null for a look that sends no input.</summary>
    public InputHook? Hook { get; }

    /// <summary>What writes down the reads and the input, when asked for.</summary>
    public SnapshotRecorder? Recorder { get; }

    /// <summary>Whether the game is only looked at: no hook, every send refused.</summary>
    public bool IsReadOnly => Hook is null;

    /// <summary>
    /// Attaches to the game: alone (one program of the name at a time), the game started when it does not run, its
    /// offsets loaded or found, the hook installed. Null when there is nothing to play with, said on the console with why.
    /// </summary>
    /// <param name="options">How.</param>
    /// <param name="data">The install's tables, which the reader reads by.</param>
    /// <param name="folder">The bot's folder: the offsets found, the recordings.</param>
    /// <param name="log">The bot's log.</param>
    /// <param name="logs">The loggers (the hook's lines).</param>
    public static GameAttachment? Attach(GameAttachmentOptions options, GameDatabase data, DataFolder folder, ActivityLog log, ILoggerFactory logs)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(logs);

        // What is made here is let go of again, the last first, when a step fails.
        var made = new Stack<IDisposable>();
        try
        {
            var attachment = AttachInOrder(options, data, folder, log, logs, made);
            if (attachment is not null)
                made.Clear();
            return attachment;
        }
        finally
        {
            while (made.TryPop(out var one))
                one.Dispose();
        }
    }

    private static GameAttachment? AttachInOrder(GameAttachmentOptions options, GameDatabase data, DataFolder folder, ActivityLog log, ILoggerFactory logs,
        Stack<IDisposable> made)
    {
        // Two bots at once would fight over the cursor and the keys: one at a time.
        // (--plan (its input refuses every send) sends no input: it may run beside a bot.)
        var single = new Mutex(true, $@"Local\D2Dotnet.{options.InstanceName}", out var first);
        made.Push(single);
        if (!first && !options.ReadOnly)
        {
            Console.Error.WriteLine($"Another {options.InstanceName} is running; stop it first.");
            return null;
        }

        // Before anything touches the game, whoever's bot it is.
        Console.WriteLine(OfflineOnly.Notice);

        // Beside a running bot (a read-only look let past the mutex) nothing is written into the game either: installing the
        // hook finds the running bot's and releases it (its aim and Shift turned off mid-play), and disposing releases it
        // again. Such a look runs like --plan: no hook, its input refuses every send, no title or character-selection keys.
        var readOnly = options.ReadOnly || !first;

        // No game running (it closed, or the computer restarted): started through the Battle.net app.
        if (!readOnly && options.LaunchIfNotRunning && !GameLauncher.IsRunning())
        {
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] The game is not running: starting it.");
            var launched = GameLauncher.Start(options.LaunchTimeout);
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] The game started (process {launched}).");
        }

        var process = GameProcess.Attach();
        made.Push(process);
        var reader = new GameReader(process, data, GameOffsets.LoadOrScan(process, new GameOffsetsFileStore(folder)));
        var recorder = options.Record ? SnapshotRecorder.Start(reader, folder, log) : null;
        if (recorder is not null)
        {
            made.Push(recorder);
            log.Write($"Recording what is read of the game and the input sent to {recorder.Path}.");
        }

        foreach (var missing in reader.Offsets.Missing)
            Console.Error.WriteLine($"warning: the {missing} offset was not found in this game build; what depends on it is unavailable.");

        // The game told the bot's aim (GetCursorPos hooked in the game), so the player keeps the real mouse. Without the hook
        // the bot does not play: it never moves the mouse pointer.
        var hook = readOnly ? null : InputHook.Install((int)process.ProcessId, logs.CreateLogger<InputHook>());
        if (hook is null && !readOnly)
        {
            Console.WriteLine("The input hook could not be installed in the game (see above), and the bot never moves the mouse pointer: stopping.");
            return null;
        }

        // The game's full frame rate while nobody sees its window too (the session locked, the display off).
        var frames = readOnly ? null : UnseenFrames.Install((int)process.ProcessId, logs.CreateLogger<UnseenFrames>());
        return new GameAttachment(process, reader, hook, recorder, single) { _frames = frames };
    }

    /// <summary>Releases the hook, closes the recording, lets go of the process and of the program's name, in that order.</summary>
    public void Dispose()
    {
        _frames?.Dispose();
        Hook?.Dispose();
        Recorder?.Dispose();
        Process.Dispose();
        _single?.Dispose();
    }
}
