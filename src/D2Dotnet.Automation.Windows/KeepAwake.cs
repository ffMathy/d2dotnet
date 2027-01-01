using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Windows;

/// <summary>
/// Keeps the computer from sleeping and its screen from turning off while the bot plays, switched off and on again with the Insert key while the game's
/// window is in front. Off, Windows does both as its own power settings say. It asks Windows only for as long as it lives, and cannot hold
/// off the power button or a closed lid.
/// </summary>
// (Insert: the game has no action on it by default, and it is not beside End, which stops the bot.)
public sealed partial class KeepAwake : IHotkey, IDisposable
{
    // (How often the key is looked at: a press lasts some 80 ms.)
    private static readonly TimeSpan Every = TimeSpan.FromMilliseconds(20);

    private readonly Func<bool> _pressed;
    private readonly Action<uint> _ask;
    private readonly ILogger? _logger;
    private readonly ManualResetEventSlim _stop = new();
    private readonly Thread _thread;
    private volatile bool _on;
    private bool _down;

    /// <summary>Keeps it awake from now on when <paramref name="startsOn"/>, and watches the key while <paramref name="window"/> is the one in front.</summary>
    public KeepAwake(GameWindow window, bool startsOn = true, ILogger<KeepAwake>? logger = null)
        : this(PressedIn(window ?? throw new ArgumentNullException(nameof(window))), static flags => Interop.SetThreadExecutionState(flags), startsOn, logger)
    {
    }

    internal KeepAwake(Func<bool> pressed, Action<uint> ask, bool startsOn, ILogger? logger = null)
    {
        (_pressed, _ask, _on, _logger) = (pressed, ask, startsOn, logger);
        _down = pressed(); // (Held down since before: no press.)
        // (Its own thread: what Windows is asked for is the asking thread's, and dropped as it ends.)
        _thread = new Thread(Run) { IsBackground = true, Name = "Keep awake", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    private static Func<bool> PressedIn(GameWindow window) =>
        () => Interop.IsKeyDown(Interop.VkInsert) && Interop.GetForegroundWindow() == window.Handle;

    /// <inheritdoc/>
    public string Key => "Insert";

    /// <inheritdoc/>
    public string Does => "Keep PC and screen awake";

    /// <inheritdoc/>
    public bool? IsOn => _on;

    private void Run()
    {
        Ask();
        do
            Look();
        while (!_stop.Wait(Every));
        _ask(Interop.EsContinuous);
    }

    // One look at the key: a press switches, once however long it is held.
    private void Look()
    {
        var down = _pressed();
        if (down && !_down)
        {
            _on = !_on;
            Ask();
        }

        _down = down;
    }

    private void Ask()
    {
        _ask(_on ? Interop.EsContinuous | Interop.EsSystemRequired | Interop.EsDisplayRequired : Interop.EsContinuous);
        if (_logger is not null)
            Log(_logger, _on ? "Keep awake is on: the computer does not sleep and the screen stays on (Insert switches it off)."
                : "Keep awake is off: the computer and the screen sleep as Windows is set to (Insert switches it on).");
    }

    /// <summary>Lets the computer sleep and the screen turn off again.</summary>
    public void Dispose()
    {
        if (_stop.IsSet)
            return;
        _stop.Set();
        _thread.Join();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
