/// <summary>How the bot aims, clicks and presses keys in the game.</summary>
internal interface IGameInput
{
    /// <summary>Where the next click or key aims, in screen pixels.</summary>
    void AimAt((int X, int Y) screen);

    void LeftClick();

    void RightClick();

    /// <summary>A left click with shift held (moves a potion from the inventory to the belt).</summary>
    void ShiftLeftClick();

    /// <summary>A right click while standing still (shift held), so a cast does not walk the player.</summary>
    void RightClickStandingStill();

    /// <summary>A key press, aimed (force move and skills act where the cursor is).</summary>
    void PressKey(int virtualKey);

    /// <summary>A key press with shift held (a belt key: the potion goes to the mercenary).</summary>
    void ShiftPressKey(int virtualKey);

    /// <summary>Types text into the focused field of the game (a gold amount): one character message each.</summary>
    void TypeText(string text);

    /// <summary>Puts the cursor at <paramref name="screen"/> for <paramref name="read"/> (to read what is hovered there).</summary>
    T Peek<T>((int X, int Y) screen, Func<T> read);

    /// <summary>The hooks in the game, when installed (they also let the bot tell the game which unit is hovered).</summary>
    InputHook? Hook => null;
}

/// <summary>
/// The input under <c>--plan</c>, which only reads the game and installs no input hook: every send is refused, so
/// nothing reaches the game without the hook (and nothing reaches a null hook).
/// </summary>
internal sealed class NoInput : IGameInput
{
    private static InvalidOperationException Refused() => new("--plan only reads the game: it sends no input.");

    public void AimAt((int X, int Y) screen) => throw Refused();

    public void LeftClick() => throw Refused();

    public void RightClick() => throw Refused();

    public void ShiftLeftClick() => throw Refused();

    public void RightClickStandingStill() => throw Refused();

    public void PressKey(int virtualKey) => throw Refused();

    public void ShiftPressKey(int virtualKey) => throw Refused();

    public void TypeText(string text) => throw Refused();

    public T Peek<T>((int X, int Y) screen, Func<T> read) => throw Refused();
}

/// <summary>
/// Window messages sent to the game, which acts on them while another window is in front (or the game is not focused).
/// The game aims at the cursor (<c>GetCursorPos</c>) and reads Shift from the keyboard's state (<c>GetKeyState</c>), not
/// from a message: the <see cref="InputHook"/> tells it the aim and Shift for each action, so the real mouse pointer is
/// never moved and the player keeps the mouse and keyboard. Each message waits until the game has handled it; a 50 ms
/// rest lets the game see the unit under the aim before an attack (without it, clicks on monsters walked to them).
/// </summary>
internal sealed class BackgroundInput(GameWindow window, InputHook hook) : IGameInput
{
    public InputHook? Hook => hook;

    private const uint MouseMove = 0x0200, LeftDown = 0x0201, LeftUp = 0x0202, RightDown = 0x0204, RightUp = 0x0205;
    private const uint KeyDown = 0x0100, KeyUp = 0x0101;
    private const nint LeftButton = 0x1, RightButton = 0x2, ShiftKey = 0x4; // MK_*

    private (int X, int Y) _aim;

    // The aim of the action under way: the position the messages carry (the real cursor is elsewhere with the hook).
    private (int X, int Y) _acting;

    // Where the messages say the cursor is: in the game's real pixels with the hook (as the hook tells the cursor),
    // else where the real cursor is.
    private nint Where() => window.InClientPhysical(_acting);

    public void AimAt((int X, int Y) screen) => _aim = screen;

    /// <summary>
    /// Lets go of the buttons and Shift an earlier run may have left down in the game: a run stopped between a button's
    /// down and its up (killed by a swap or the supervisor mid-click) leaves the game holding the button, and while the
    /// left one is held the game keeps the hovered unit it had, so no click on a unit takes. (Run2600, started again in
    /// the Tower Cellar after one stopped mid-fight: the cursor hovered no unit, 7 to 8 clicks into each town portal and
    /// 15 on the warp up did nothing for two minutes; one left button up sent beside the bot and she was through the
    /// portal at once.)
    /// </summary>
    /// <remarks>
    /// The ups go at the middle of the game's client area, the cursor told there too: sent at the screen's corner (no
    /// aim yet at the start, so far outside the client) the game ignored them, and the button stayed held. (Run2609,
    /// started by a swap that stopped one walking to the Bank: she stood in the Rogue Encampment, mode 5, every move key
    /// ignored and no unit hovered, though the game read the cursor all along; one left button up sent at 600,400 in the
    /// client and she walked at once. Runs 2602, 2603 and 2607 stood the same way for 40 s, until a new game.)
    /// </remarks>
    public void LetGoOfHeld()
    {
        var (x, y, width, height) = window.ClientArea();
        Borrowed((x + width / 2, y + height / 2), () =>
        {
            var at = Where();
            Send(LeftUp, 0, at);
            Send(RightUp, 0, at);
            Key(Native.VkShift, down: false);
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
            Key(Native.VkShift, down: true);
            Click(LeftDown, LeftUp, LeftButton, ShiftKey);
            Key(Native.VkShift, down: false);
        }
        finally
        {
            HoldShift(false);
        }
    });

    // Shift as the game reads it: the hook's (the real key is never pressed).
    private void HoldShift(bool down) => hook.Shift(down);

    public void RightClickStandingStill() => Borrowed(_aim, () =>
    {
        HoldShift(true);
        try
        {
            Key(Native.VkShift, down: true);
            Click(RightDown, RightUp, RightButton, ShiftKey);
            Key(Native.VkShift, down: false);
        }
        finally
        {
            HoldShift(false);
        }
    });

    public void ShiftPressKey(int virtualKey) => Borrowed(_aim, () =>
    {
        HoldShift(true);
        try
        {
            Key(Native.VkShift, down: true);
            Key(virtualKey, down: true);
            Key(virtualKey, down: false);
            Key(Native.VkShift, down: false);
        }
        finally
        {
            HoldShift(false);
        }
    });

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
            Send(0x0102, c, 1 | ((nint)Native.ScanCode(key) << 16));
            Key(key, down: false);
            Clock.Sleep(TimeSpan.FromMilliseconds(100), "BackgroundInput.TypeText");
        }
    }

    public T Peek<T>((int X, int Y) screen, Func<T> read)
    {
        var result = default(T)!;
        Borrowed(screen, () =>
        {
            Send(MouseMove, 0, Where());
            Clock.Sleep(TimeSpan.FromMilliseconds(60), "BackgroundInput.Peek"); // the game updates what is hovered on its next frames (a few at 60 a second)
            result = read();
        });
        return result;
    }

    // The game sees the cursor at the aim for the action, through the hook; the real pointer stays where the player
    // left it.
    private void Borrowed((int X, int Y) aim, Action action)
    {
        var step = Bot.Step;
        Bot.Step = $"{step} (input at {aim})";
        BotDiagnostics.Inputs.Record();
        _acting = aim;
        // The aim stays told after the action: the game acts on some clicks (a warp, an object) on its next frames,
        // reading the cursor again then. The hook gives the real cursor back when the bot stops.
        hook.Aim(window.ToPhysical(aim));
        try
        {
            action();
        }
        finally
        {
            Bot.Step = step;
        }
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
    // spot, a skill key at her feet).
    private void Settle(nint at)
    {
        if (at != _lastClickAt || DateTime.UtcNow - _lastClickTime > TimeSpan.FromMilliseconds(300))
            Clock.Sleep(TimeSpan.FromMilliseconds(SettleMs), "BackgroundInput.Settle");
        (_lastClickAt, _lastClickTime) = (at, DateTime.UtcNow);
    }

    // How long the cursor rests on the aim before a click or key: about three frames at 60 frames a second.
    private const int SettleMs = 50;

    // lParam: repeat count 1, the scan code at bit 16, and for a release the previous-state and transition bits.
    private void Key(int virtualKey, bool down)
    {
        var lParam = 1 | ((nint)Native.ScanCode(virtualKey) << 16) | (down ? 0 : unchecked((nint)0xC000_0000));
        Send(down ? KeyDown : KeyUp, virtualKey, lParam);
    }

    private void Send(uint message, nint wParam, nint lParam)
    {
        if (!Native.Send(window.Handle, message, wParam, lParam))
            Bot.Log($"The game did not take message 0x{message:X4} within a second.");
    }
}
