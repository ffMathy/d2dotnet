namespace D2Dotnet.Automation.Steps;

// Moved verbatim from the SampleBot's GameInput.cs at stage 17 of the architecture's migration (namespace and visibility only;
// the window-message input that implements it is D2Dotnet.Automation.Windows.WindowMessageInput). Its Hook was removed
// at stage 19: code that needs the hover takes IUnitTargeter, the aim or Shift IInputHook, a write into the game
// D2Dotnet.Memory.IProcessMemoryWriter.

/// <summary>How the bot aims, clicks and presses keys in the game.</summary>
/// <remarks>
/// The default is D2Dotnet.Automation.Windows' <c>WindowMessageInput</c>: window messages to the game and the hook
/// in it, never the real mouse or keyboard. Registered with the attached game; a look that sends nothing gets an
/// input that refuses every send.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/StepRoles.cs" region="IGameInput"/></example>
public interface IGameInput
{
    /// <summary>Where the next click or key aims, in screen pixels.</summary>
    void AimAt((int X, int Y) screen);

    /// <summary>
    /// Where the next click or key aims, when that is a spot of the world (a cast, a step) and not something the game
    /// answers press by press (a button, an item, an icon): its press and release can go together. An input that makes no
    /// difference takes it as <see cref="AimAt"/>.
    /// </summary>
    /// <param name="screen">The spot, in screen pixels.</param>
    void AimAtWorld((int X, int Y) screen) => AimAt(screen);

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
}

/// <summary>
/// The input under <c>--plan</c>, which only reads the game and installs no input hook: every send is refused, so
/// nothing reaches the game without the hook (and nothing reaches a null hook).
/// </summary>
public sealed class NoInput : IGameInput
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
