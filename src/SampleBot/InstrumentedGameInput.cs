using D2Dotnet.Automation.World;

/// <summary>
/// The input, each send moving the game state's generation on (stage 16 of docs/architecture.md): after a click or a
/// key the game may have changed, so <see cref="IGameState"/>'s next read is fresh. Each member forwards to the input
/// that sends it, and moves the generation on once it is sent. (It moves with <see cref="IGameInput"/> into the
/// library at stage 17, where it also takes over the input counts.)
/// </summary>
internal sealed class InstrumentedGameInput(IGameInput input, GameStateGeneration generation) : IGameInput
{
    public InputHook? Hook => input.Hook;

    public void AimAt((int X, int Y) screen) => input.AimAt(screen);

    public void LeftClick() => Sent(input.LeftClick);

    public void RightClick() => Sent(input.RightClick);

    public void ShiftLeftClick() => Sent(input.ShiftLeftClick);

    public void RightClickStandingStill() => Sent(input.RightClickStandingStill);

    public void PressKey(int virtualKey) => Sent(() => input.PressKey(virtualKey));

    public void ShiftPressKey(int virtualKey) => Sent(() => input.ShiftPressKey(virtualKey));

    public void TypeText(string text) => Sent(() => input.TypeText(text));

    public T Peek<T>((int X, int Y) screen, Func<T> read)
    {
        try
        {
            return input.Peek(screen, read);
        }
        finally
        {
            generation.Advance();
        }
    }

    private void Sent(Action send)
    {
        try
        {
            send();
        }
        finally
        {
            generation.Advance();
        }
    }
}
