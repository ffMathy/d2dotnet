using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Windows;

// Moved verbatim from the SampleBot's BotHeartbeat.cs at stage 69 (step 3) of the architecture's migration: the stop key the
// heartbeat's first guard reads (StopKeyGuard), registered by AddWindowsGameInput.

/// <summary>The stop key of the SampleBot: End, held down (read with GetAsyncKeyState, as Bot.Player() read it).</summary>
public sealed class EndKey : IStopKey, IHotkey
{
    private readonly GameWindow? _window;

    /// <summary>End held down anywhere.</summary>
    public EndKey()
    {
    }

    /// <summary>End held down while <paramref name="window"/> is the one in front: End typed in another program does not stop them.</summary>
    // (The key is read from the whole keyboard; the user types beside them as the character plays, and End in an editor stopped run 2836,
    // 15 December 2026.)
    public EndKey(GameWindow window) => _window = window ?? throw new ArgumentNullException(nameof(window));

    string IHotkey.Key => "End";

    string IHotkey.Does => "Stop the bot";

    bool? IHotkey.IsOn => null;

    /// <inheritdoc />
    public bool IsPressed => Interop.IsKeyDown(Interop.VkEnd) && (_window is null || Interop.GetForegroundWindow() == _window.Handle);
}
