using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Windows;

// Moved from the SampleBot's GameInput.cs (BackgroundInput) at stage 17 of the architecture's migration: renamed
// WindowMessageInput, public, given what it reached through the bot's statics (the clock, Bot.Step's reporter, the
// input counts, Bot.Log's logger), Native now Interop; otherwise unchanged. IGameInput and NoInput went to
// D2Dotnet.Automation.Steps.

/// <summary>
/// Window messages sent to the game, which acts on them while another window is in front (or the game is not focused).
/// The game aims at the cursor (<c>GetCursorPos</c>) and reads Shift from the keyboard's state (<c>GetKeyState</c>), not
/// from a message: the <see cref="InputHook"/> tells it the aim and Shift for each action, so the real mouse pointer is
/// never moved and the player keeps the mouse and keyboard. Each message waits until the game has handled it; a rest
/// until the game has read the aim twice (at most 50 ms) lets it see the unit under the aim before an attack (without it,
/// clicks on monsters walked to them).
/// </summary>
/// <remarks>
/// The game looks at its messages once a frame, and while nobody can see its window (the session locked, the display off)
/// Windows takes a frame from it only every 250 ms: each message waited for then costs a quarter of a second. So an
/// action at a spot of the world (<see cref="AimAtWorld"/>) goes in as few looks as it can: the move to a new spot in
/// one, and the press and the release together in the next (at the spot of the last action, all in one).
/// </remarks>
public sealed partial class WindowMessageInput(
    GameWindow window, IInputHook hook, IGameClock clock, IActivityReporter reporter, InputStats inputs,
    ILogger<WindowMessageInput>? logger = null) : IGameInput, IKeysBeside, IKeyHold, IButtonHold
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

    private const uint MouseMove = 0x0200, LeftDown = 0x0201, LeftUp = 0x0202, RightDown = 0x0204, RightUp = 0x0205;
    private const uint KeyDown = 0x0100, KeyUp = 0x0101;
    private const nint LeftButton = 0x1, RightButton = 0x2, ShiftKey = 0x4; // MK_*

    // How long a window may take over one message before it is given up, in milliseconds; a test's own on a machine that stalls.
    internal uint TakenWithin { get; init; } = 1000;

    private (int X, int Y) _aim;

    // The aim is at a spot of the world: no rest, one burst.
    private bool _world;

    // The messages of the action under way, held back until its last (a burst), or null when each is sent as it comes.
    private List<(uint Message, nint WParam, nint LParam)>? _burst;

    // The aim of the action under way: the position the messages carry (the real cursor is elsewhere with the hook).
    private (int X, int Y) _acting;

    // Where the messages say the cursor is: in the game's real pixels with the hook (as the hook tells the cursor),
    // else where the real cursor is.
    private nint Where() => window.InClientPhysical(_acting);

    public void AimAt((int X, int Y) screen) => (_aim, _world) = (screen, false);

    public void AimAtWorld((int X, int Y) screen) => (_aim, _world) = (screen, true);

    /// <summary>
    /// Lets go of the buttons and Shift an earlier run may have left down in the game: a run stopped between a button's
    /// down and its up (killed by a swap or the supervisor mid-click) leaves the game holding the button, and while the
    /// left one is held the game keeps the hovered unit it had, so no click on a unit takes. (Run2600, started again in
    /// the Tower Cellar after one stopped mid-fight: the cursor hovered no unit, 7 to 8 clicks into each town portal and
    /// 15 on the warp up did nothing for two minutes; one left button up sent beside the bot and the character was through the
    /// portal at once.)
    /// </summary>
    /// <remarks>
    /// The ups go at the middle of the game's client area, the cursor told there too: sent at the screen's corner (no
    /// aim yet at the start, so far outside the client) the game ignored them, and the button stayed held. (Run2609,
    /// started by a swap that stopped one walking to the Bank: the character stood in the Rogue Encampment, mode 5, every move key
    /// ignored and no unit hovered, though the game read the cursor all along; one left button up sent at 600,400 in the
    /// client and the character walked at once. Runs 2602, 2603 and 2607 stood the same way for 40 s, until a new game.)
    /// </remarks>
    public void LetGoOfHeld()
    {
        var (x, y, width, height) = window.ClientArea();
        _world = false;
        Borrowed((x + width / 2, y + height / 2), () =>
        {
            var at = Where();
            Send(LeftUp, 0, at);
            Send(RightUp, 0, at);
            Key(Interop.VkShift, down: false);
        });
    }

    public void LeftClick() => Borrowed(_aim, () => Click(LeftDown, LeftUp, LeftButton, 0));

    public void RightClick() => Borrowed(_aim, () => Click(RightDown, RightUp, RightButton, 0));

    // The game reads Shift from the keyboard's state, which a message does not change: Shift is held for real (like
    // the borrowed cursor) for the click only.
    public void ShiftLeftClick() => Borrowed(_aim, () =>
    {
        HoldShift(true);
        try
        {
            Key(Interop.VkShift, down: true);
            Click(LeftDown, LeftUp, LeftButton, ShiftKey);
            Key(Interop.VkShift, down: false);
            Flush(); // while the hook still holds Shift
        }
        finally
        {
            HoldShift(false);
        }
    });

    // Shift as the game reads it: the hook's (the real key is never pressed). Counted, for a key sent beside it.
    private void HoldShift(bool down)
    {
        hook.Shift(down);
        Volatile.Write(ref _shiftHeld, down);
    }

    private bool _shiftHeld;

    // A Shift-held click lasts its settle and its sends; longer, it is not ending, and a potion now matters more.
    private static readonly TimeSpan ShiftWaitAtMost = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// The key straight to the game, beside any other send (no aim, no hover rest, no burst): only a Shift-held click is let
    /// finish first, up to 100 ms, so a belt's potion is not given to the mercenary.
    /// </summary>
    public void PressBeside(int virtualKey)
    {
        for (var until = clock.Time.GetUtcNow() + ShiftWaitAtMost; Volatile.Read(ref _shiftHeld) && clock.Time.GetUtcNow() < until;)
            clock.Sleep(TimeSpan.FromMilliseconds(5), "BackgroundInput.ShiftLetGo");
        inputs.Record();
        foreach (var down in new[] { true, false })
        {
            var message = down ? KeyDown : KeyUp;
            var lParam = 1 | ((nint)Interop.ScanCode(virtualKey) << 16) | (down ? 0 : unchecked((nint)0xC000_0000));
            if (!Interop.Send(window.Handle, message, virtualKey, lParam, TakenWithin))
                LogNotTaken(_logger, message);
        }
    }

    public void RightClickStandingStill() => Borrowed(_aim, () =>
    {
        HoldShift(true);
        try
        {
            Key(Interop.VkShift, down: true);
            Click(RightDown, RightUp, RightButton, ShiftKey);
            Key(Interop.VkShift, down: false);
            Flush(); // while the hook still holds Shift
        }
        finally
        {
            HoldShift(false);
        }
    });

    /// <summary>The right button down, standing still (Shift held for the press only: a belt key meanwhile is the character's own), up when disposed.</summary>
    public IDisposable HoldRight()
    {
        Borrowed(_aim, () =>
        {
            HoldShift(true);
            try
            {
                Key(Interop.VkShift, down: true);
                var at = Where();
                Send(MouseMove, ShiftKey, at);
                Settle(at);
                Send(RightDown, RightButton | ShiftKey, at);
                Key(Interop.VkShift, down: false);
                Flush(); // while the hook still holds Shift
            }
            finally
            {
                HoldShift(false);
            }
        });
        return new HeldRight(this);
    }

    /// <summary>The left button down at the aim, the cursor's moves with it held a frame of the game apart, then up.</summary>
    public void HoldLeft(TimeSpan length) => Borrowed(_aim, atOnce: true, action: () =>
    {
        var at = Where();
        Send(MouseMove, 0, at);
        Send(LeftDown, LeftButton, at);
        try
        {
            for (var until = clock.Time.GetUtcNow() + length; clock.Time.GetUtcNow() < until;)
            {
                clock.Sleep(GameFrames.One, "BackgroundInput.HoldLeft");
                Send(MouseMove, LeftButton, at);
            }
        }
        finally
        {
            Send(LeftUp, 0, at);
        }
    });

    public void FollowHeld() => Borrowed(_aim, () => Send(MouseMove, RightButton, Where()));

    private sealed class HeldRight(WindowMessageInput input) : IDisposable
    {
        private bool _up;

        public void Dispose()
        {
            if (_up)
                return;
            _up = true;
            input.Borrowed(input._aim, () => input.Send(RightUp, 0, input.Where()));
        }
    }

    public void ShiftPressKey(int virtualKey) => Borrowed(_aim, () =>
    {
        HoldShift(true);
        try
        {
            Key(Interop.VkShift, down: true);
            Key(virtualKey, down: true);
            Key(virtualKey, down: false);
            Key(Interop.VkShift, down: false);
            Flush(); // while the hook still holds Shift
        }
        finally
        {
            HoldShift(false);
        }
    });

    /// <summary>
    /// The key held: down, the repeats Windows sends while a key stays down (the previous-state bit set), a frame of the game
    /// apart, then up.
    /// </summary>
    public void HoldKey(int virtualKey, TimeSpan length) => Borrowed(_aim, atOnce: true, action: () =>
    {
        // (Shift is the one key the hook tells the game is down however it asks, not only by the message.)
        var before = (hook as InputHook)?.Calls();
        if (virtualKey == VirtualKeys.Shift)
            hook.Shift(true);
        Key(virtualKey, down: true);
        var repeat = 1 | ((nint)Interop.ScanCode(virtualKey) << 16) | (nint)0x4000_0000;
        for (var until = clock.Time.GetUtcNow() + length; clock.Time.GetUtcNow() < until;)
        {
            clock.Sleep(GameFrames.One, "BackgroundInput.HoldKey");
            Send(KeyDown, virtualKey, repeat);
        }

        // (The hook lets go before the message says so: asked while it came, the game was told Shift is still down.)
        if (virtualKey == VirtualKeys.Shift)
            hook.Shift(false);
        Key(virtualKey, down: false);
        // (By what the game asks while a key is held: which answer it goes by where the messages do nothing, as in its films.)
        if (before is { } was && (hook as InputHook)?.Calls() is { } now)
            LogHeld(_logger, virtualKey, now.KeyState - was.KeyState, now.AsyncKeyState - was.AsyncKeyState, now.KeyboardState - was.KeyboardState, now.RawInput - was.RawInput);
    });

    [LoggerMessage(Level = LogLevel.Information, Message = "Held key 0x{Key:X}: meanwhile the game asked GetKeyState {KeyState} times, GetAsyncKeyState {AsyncKeyState}, GetKeyboardState {KeyboardState}, raw input {RawInput}.")]
    private static partial void LogHeld(ILogger logger, int key, int keyState, int asyncKeyState, int keyboardState, int rawInput);

    public void PressKey(int virtualKey) => Borrowed(_aim, () =>
    {
        // The hover rest only when the cursor moved: a skill key in a fight needs none (the 50 ms delayed every switch
        // before its cast), but binding a skill is a key on the icon hovered (without the rest no binding took).
        var at = Where();
        Send(MouseMove, 0, at);
        Settle(at);
        Key(virtualKey, down: true);
        Key(virtualKey, down: false);
    });

    // WM_CHAR: a key message sent (not posted) is never translated into the character a text field reads.
    public void TypeText(string text)
    {
        // Each character as a real key press brings it: the key down, the character (with the key's scan code), the key
        // up. (The character alone, at once or 80 or 300 ms apart: only the first reached the field, "5000" withdrew 5.)
        foreach (var c in text)
        {
            var key = char.ToUpperInvariant(c);
            Key(key, down: true);
            Send(0x0102, c, 1 | ((nint)Interop.ScanCode(key) << 16));
            Key(key, down: false);
            clock.Sleep(TimeSpan.FromMilliseconds(100), "BackgroundInput.TypeText");
        }
    }

    public T Peek<T>((int X, int Y) screen, Func<T> read)
    {
        var result = default(T)!;
        var world = _world;
        _world = false;
        Borrowed(screen, () =>
        {
            Send(MouseMove, 0, Where());
            clock.Sleep(TimeSpan.FromMilliseconds(60), "BackgroundInput.Peek"); // the game updates what is hovered on its next frames (a few at 60 a second)
            result = read();
        });
        _world = world;
        return result;
    }

    // The game sees the cursor at the aim for the action, through the hook; the real pointer stays where the player
    // left it.
    // (At once: each message as it comes, also with the aim in the world. A hold is made of the time between its messages; held
    // back for one burst it came to the game as a down and an up together, and no film begun from an NPC's menu was ever skipped:
    // 204 s before Lut Gholein and 275 s before Kurast for every character, last in run4014 18:23:42, 24 December 2026.)
    private void Borrowed((int X, int Y) aim, Action action, bool atOnce = false)
    {
        var step = reporter.Step;
        reporter.Step = $"{step} (input at {aim})";
        _whereBefore = reporter.Where;
        Doing("telling the game the aim");
        inputs.Record();
        _acting = aim;
        // The aim stays told after the action: the game acts on some clicks (a warp, an object) on its next frames,
        // reading the cursor again then. The hook gives the real cursor back when the bot stops.
        hook.Aim(window.ToPhysical(aim));
        _readsAtAim = CursorReads();
        try
        {
            if (!_world || atOnce)
            {
                action();
                return;
            }

            _burst = [];
            action();
            Flush();
        }
        finally
        {
            _burst = null;
            reporter.Step = step;
            reporter.Where = _whereBefore ?? reporter.Where;
            _whereBefore = null;
        }
    }

    // Where the flow was before the send, and what the send is at now: told in the reporter's Where while it sends, for a
    // hang's line. (17 December 2026, twice: the flow stood for minutes inside a send, after its settle wait, and nothing
    // read could tell in which call.)
    private string? _whereBefore;

    private void Doing(string what)
    {
        if (_whereBefore is { } where)
            reporter.Where = $"{where}; the input {what}";
    }

    // Sends what a burst holds back: all but the last without waiting, then the last waited for. They are handled in this
    // order, so once the last is they all are.
    private void Flush()
    {
        if (_burst is not { Count: > 0 } burst)
            return;
        Doing($"sending a burst of {burst.Count} messages");
        foreach (var (message, wParam, lParam) in burst.Take(burst.Count - 1))
            if (!Interop.SendNotify(window.Handle, message, wParam, lParam))
                LogNotTaken(_logger, message);
        var last = burst[^1];
        Doing($"waiting for the game to take message 0x{last.Message:X4}, the last of a burst");
        if (!Interop.Send(window.Handle, last.Message, last.WParam, last.LParam, TakenWithin))
            LogNotTaken(_logger, last.Message);
        burst.Clear();
    }

    private void Click(uint down, uint up, nint button, nint modifiers)
    {
        var at = Where();
        Send(MouseMove, modifiers, at);
        // The game updates what is hovered on its next frame; a click before that misses the unit.
        Settle(at);
        Send(down, button | modifiers, at);
        Send(up, modifiers, at);
    }

    private nint _lastClickAt;
    private DateTime _lastClickTime;

    // Rests for the hover unless the cursor stayed where the last input was, a moment ago (a burst of casts at one
    // spot, a skill key at their feet).
    private void Settle(nint at)
    {
        if (at != _lastClickAt || (DateTime.UtcNow - _lastClickTime > TimeSpan.FromMilliseconds(300) && _burst is null))
        {
            // (A burst too: a press in the same look of the game as the move to a new spot does nothing. Run 2656,
            // 2026-12-14 03:56: the first click of 6 of 16 teleports lost, the second at the same spot taken.)
            Flush();
            Doing("resting for the hover");
            // Until the game has read the aim twice since it was told (its hover is then of the new spot), at most the old
            // fixed rest: the game's own reads, counted by the hook, not a guess at its frames. Without the hook's counts the
            // fixed rest. (Each teleport hop rested the whole 50 ms, run3563: idle 125 ms between hops.)
            var until = clock.Time.GetUtcNow() + TimeSpan.FromMilliseconds(SettleMs);
            if (_readsAtAim is { } told)
                while (CursorReads() - told < ReadsToSettle && clock.Time.GetUtcNow() < until)
                    clock.Sleep(TimeSpan.FromMilliseconds(2), "BackgroundInput.Settle");
            else
                clock.Sleep(TimeSpan.FromMilliseconds(SettleMs), "BackgroundInput.Settle");
            Doing("rested for the hover");
        }

        (_lastClickAt, _lastClickTime) = (at, DateTime.UtcNow);
    }

    // How long the cursor rests on the aim before a click or key at most: about three frames at 60 frames a second.
    private const int SettleMs = 50;

    // The game's reads of the cursor after the aim was told before a click goes: the second is in a later look of the game
    // than the move (a press in the same look as the move does nothing, run 2656).
    private const int ReadsToSettle = 2;

    private int? _readsAtAim;

    // The game's reads of the cursor so far, as the hook counts them; null without the hook's counts.
    private int? CursorReads() => hook is InputHook counted ? counted.Calls().Cursor : null;

    // lParam: repeat count 1, the scan code at bit 16, and for a release the previous-state and transition bits.
    private void Key(int virtualKey, bool down)
    {
        var lParam = 1 | ((nint)Interop.ScanCode(virtualKey) << 16) | (down ? 0 : unchecked((nint)0xC000_0000));
        Send(down ? KeyDown : KeyUp, virtualKey, lParam);
    }

    private void Send(uint message, nint wParam, nint lParam)
    {
        if (_burst is { } burst)
        {
            burst.Add((message, wParam, lParam));
            return;
        }

        Doing($"waiting for the game to take message 0x{message:X4}");
        if (!Interop.Send(window.Handle, message, wParam, lParam, TakenWithin))
            LogNotTaken(_logger, message);
        Doing($"sent message 0x{message:X4}");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The game did not take message 0x{MessageId:X4} within a second.")]
    private static partial void LogNotTaken(ILogger logger, uint messageId);
}
