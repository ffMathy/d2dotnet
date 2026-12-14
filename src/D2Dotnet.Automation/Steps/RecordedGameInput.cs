using D2Dotnet.Automation.Diagnostics.Recording;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Steps;

/// <summary>
/// The bot's input, written down as it is sent (<c>--record</c>): each member forwards to the input that sends it, and
/// hands the recorder what was sent, where it aimed, the key and the text. (The SampleBot's until stage 69, step 22.)
/// </summary>
public sealed class RecordedGameInput(IGameInput input, SnapshotRecorder recorder) : IGameInput, ITargetObserver
{
    private (int X, int Y) _aim;

    public void AimAt((int X, int Y) screen)
    {
        _aim = screen;
        input.AimAt(screen);
    }

    public void AimAtWorld((int X, int Y) screen)
    {
        _aim = screen;
        input.AimAtWorld(screen);
    }

    public void LeftClick() => Send(new RecordedInput(nameof(LeftClick), _aim), input.LeftClick);

    public void RightClick() => Send(new RecordedInput(nameof(RightClick), _aim), input.RightClick);

    public void ShiftLeftClick() => Send(new RecordedInput(nameof(ShiftLeftClick), _aim), input.ShiftLeftClick);

    public void RightClickStandingStill() => Send(new RecordedInput(nameof(RightClickStandingStill), _aim), input.RightClickStandingStill);

    public void PressKey(int virtualKey) => Send(new RecordedInput(nameof(PressKey), _aim, virtualKey), () => input.PressKey(virtualKey));

    public void ShiftPressKey(int virtualKey) => Send(new RecordedInput(nameof(ShiftPressKey), _aim, virtualKey), () => input.ShiftPressKey(virtualKey));

    public void TypeText(string text) => Send(new RecordedInput(nameof(TypeText), Text: text), () => input.TypeText(text));

    public T Peek<T>((int X, int Y) screen, Func<T> read)
    {
        recorder.Sent(new RecordedInput(nameof(Peek), screen));
        return input.Peek(screen, read);
    }

    /// <summary>
    /// The unit made the game's hovered unit for a click (<c>UnitClicks.InteractAsync</c>, was <c>ClickTargets.Interact</c>),
    /// before the click.
    /// </summary>
    public void Targeted(UnitType type, UnitId id) => recorder.Sent(new RecordedInput("Target", Unit: new HoveredUnit(type, id)));

    // Written down as it starts: the reads the game's answer brings come after it.
    private void Send(RecordedInput sent, Action send)
    {
        recorder.Sent(sent);
        send();
    }
}
