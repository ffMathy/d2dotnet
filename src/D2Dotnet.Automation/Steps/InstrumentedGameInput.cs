using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Steps;

/// <summary>
/// The input, each send moving the game state's generation on (stage 16 of docs/architecture.md): after a click or a
/// key the game may have changed, so <see cref="IGameState"/>'s next read is fresh. Each member forwards to the input
/// that sends it, and moves the generation on once it is sent. (Moved with <see cref="IGameInput"/> into the
/// library at stage 17; the input counts stay where they were taken, in the input that sends, so they count as before.)
/// </summary>
public sealed class InstrumentedGameInput(IGameInput input, GameStateGeneration generation) : IGameInput
{
    private int _underWay;

    /// <summary>
    /// True while one of its actions is being sent: between a button's press and its release, or with Shift held for it. Nothing
    /// else is sent meanwhile (a belt's key with Shift held gives the potion to the mercenary).
    /// </summary>
    public bool UnderWay => Volatile.Read(ref _underWay) > 0;

    public void AimAt((int X, int Y) screen) => input.AimAt(screen);

    public void AimAtWorld((int X, int Y) screen) => input.AimAtWorld(screen);

    public void LeftClick() => Sent(input.LeftClick);

    public void RightClick() => Sent(input.RightClick);

    public void ShiftLeftClick() => Sent(input.ShiftLeftClick);

    public void RightClickStandingStill() => Sent(input.RightClickStandingStill);

    public void PressKey(int virtualKey) => Sent(() => input.PressKey(virtualKey));

    public void ShiftPressKey(int virtualKey) => Sent(() => input.ShiftPressKey(virtualKey));

    public void TypeText(string text) => Sent(() => input.TypeText(text));

    public T Peek<T>((int X, int Y) screen, Func<T> read)
    {
        Interlocked.Increment(ref _underWay);
        try
        {
            return input.Peek(screen, read);
        }
        finally
        {
            Interlocked.Decrement(ref _underWay);
            generation.Advance();
        }
    }

    private void Sent(Action send)
    {
        Interlocked.Increment(ref _underWay);
        try
        {
            send();
        }
        finally
        {
            Interlocked.Decrement(ref _underWay);
            generation.Advance();
        }
    }
}
