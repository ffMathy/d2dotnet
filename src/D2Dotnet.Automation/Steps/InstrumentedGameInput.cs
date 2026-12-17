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

    // One send at a time: the bot's flow sends, and the survival watch a belt key or the game's menu while the flow is busy
    // elsewhere (docs/architecture/supervisor.md 7.2). A send is whole under it: a Shift held for it is let go of before the next.
    private readonly Lock _gate = new();

    // Until when the flow's sends are held back (the game's menu opened by the watch for a flight: a click would land on it).
    private long _heldUntilTicks;

    /// <summary>
    /// Sends <paramref name="send"/> (through this input) and holds back every other send of clicks, keys and text that comes
    /// for up to <paramref name="hold"/>, or until <see cref="Release"/>: the game's menu opened for a flight stays open for the
    /// flow to leave through it, and no click of a step the flow was in lands on its buttons.
    /// </summary>
    /// <param name="send">What to send first, with this input.</param>
    /// <param name="hold">How long at most the sends after it are held back.</param>
    public void SendThenHold(Action<IGameInput> send, TimeSpan hold)
    {
        ArgumentNullException.ThrowIfNull(send);
        using var held = _gate.EnterScope();
        send(this);
        Interlocked.Exchange(ref _heldUntilTicks, DateTime.UtcNow.Add(hold).Ticks);
    }

    /// <summary>Ends a hold of <see cref="SendThenHold"/>: the flow sends again.</summary>
    public void Release() => Interlocked.Exchange(ref _heldUntilTicks, 0);

    /// <summary>True while the flow's sends are held back.</summary>
    public bool Held => DateTime.UtcNow.Ticks < Interlocked.Read(ref _heldUntilTicks);

    /// <summary>The sends held back so far.</summary>
    public int HeldBack => Volatile.Read(ref _heldBack);

    private int _heldBack;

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
        using var held = _gate.EnterScope();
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
        using var held = _gate.EnterScope();
        if (Held)
        {
            Interlocked.Increment(ref _heldBack);
            return;
        }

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
