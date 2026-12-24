using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Steps;

/// <summary>
/// The input, each send moving the game state's generation on (stage 16 of the architecture's migration): after a click or a
/// key the game may have changed, so <see cref="IGameState"/>'s next read is fresh. Each member forwards to the input
/// that sends it, and moves the generation on once it is sent. (Moved with <see cref="IGameInput"/> into the
/// library at stage 17; the input counts stay where they were taken, in the input that sends, so they count as before.)
/// </summary>
public sealed class InstrumentedGameInput(IGameInput input, GameStateGeneration generation) : IGameInput, IKeysBeside, IKeyHold, IButtonHold
{
    private int _underWay;

    // One send at a time: the bot's flow sends, and the survival watch a belt key or the game's menu while the flow is busy
    // elsewhere (.claude/rules/flow-and-interrupts.md). A send is whole under it: a Shift held for it is let go of before the next.
    private readonly Lock _gate = new();

    // Who holds the gate and since when, and how many wait for it: for the watchdog's line on a hang (17 December 2026: the
    // flow twice gave no beat for minutes, in none of the clock's waits, just after a click's settle wait).
    private volatile string? _holder;
    private long _heldSinceTicks;
    private int _waiting;

    /// <summary>Who sends now and for how long, and how many wait to send; empty when nobody sends.</summary>
    public string Gate
    {
        get
        {
            var (holder, waiting) = (_holder, Volatile.Read(ref _waiting));
            var held = holder is null ? "" : $"{holder} sending for {(DateTime.UtcNow - new DateTime(Interlocked.Read(ref _heldSinceTicks), DateTimeKind.Utc)).TotalSeconds:0} s";
            return waiting > 0 ? $"{held}{(held.Length > 0 ? ", " : "")}{waiting} waiting to send" : held;
        }
    }

    // How deep the holder is in the gate (it enters again within a send); only the holder touches it.
    private int _depth;

    // Enters the gate, noting who waits and then who holds it.
    private GateScope Enter()
    {
        Interlocked.Increment(ref _waiting);
        _gate.Enter();
        Interlocked.Decrement(ref _waiting);
        if (_depth++ == 0)
        {
            Interlocked.Exchange(ref _heldSinceTicks, DateTime.UtcNow.Ticks);
            _holder = Thread.CurrentThread.Name is { Length: > 0 } name ? $"the thread {name}" : $"the thread {Environment.CurrentManagedThreadId}";
        }

        return new GateScope(this);
    }

    private void Exit()
    {
        if (--_depth == 0)
            _holder = null;
        _gate.Exit();
    }

    private readonly struct GateScope(InstrumentedGameInput input) : IDisposable
    {
        public void Dispose() => input.Exit();
    }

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
        using var held = Enter();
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

    /// <summary>
    /// Presses the key beside the other sends, outside the gate, when the input it forwards to offers it
    /// (<see cref="IKeysBeside"/>); otherwise as any other key, through the gate.
    /// </summary>
    public void PressBeside(int virtualKey)
    {
        if (input is not IKeysBeside beside)
        {
            PressKey(virtualKey);
            return;
        }

        beside.PressBeside(virtualKey);
        generation.Advance();
    }

    /// <summary>Holds the key through the gate when the input it forwards to offers it (<see cref="IKeyHold"/>); otherwise presses it.</summary>
    public void HoldKey(int virtualKey, TimeSpan length) =>
        Sent(() => { if (input is IKeyHold hold) hold.HoldKey(virtualKey, length); else input.PressKey(virtualKey); });

    /// <summary>Holds the right button through the gate when the input it forwards to offers it (<see cref="IButtonHold"/>); otherwise clicks it once.</summary>
    public IDisposable HoldRight()
    {
        if (input is not IButtonHold hold)
        {
            RightClickStandingStill();
            return new LetGo(() => { });
        }

        IDisposable? held = null;
        Sent(() => held = hold.HoldRight());
        // (Let go of whatever else is held back: a button left down keeps the game from taking the next click.)
        return new LetGo(() =>
        {
            using var gate = Enter();
            held?.Dispose();
        });
    }

    /// <summary>Holds the left button through the gate when the input it forwards to offers it (<see cref="IButtonHold"/>); otherwise clicks it once.</summary>
    public void HoldLeft(TimeSpan length) =>
        Sent(() => { if (input is IButtonHold hold) hold.HoldLeft(length); else input.LeftClick(); });

    /// <summary>Lets go of what the game may still take for held, when the input it forwards to offers it (<see cref="IButtonHold"/>); otherwise nothing.</summary>
    public void LetGoOfHeld()
    {
        if (input is IButtonHold hold)
            Sent(hold.LetGoOfHeld);
    }

    /// <summary>The aim followed by the button held, or one more click when the input it forwards to holds none.</summary>
    public void FollowHeld()
    {
        if (input is IButtonHold hold)
            Sent(hold.FollowHeld);
        else
            RightClickStandingStill();
    }

    private sealed class LetGo(Action release) : IDisposable
    {
        public void Dispose() => release();
    }

    public T Peek<T>((int X, int Y) screen, Func<T> read)
    {
        using var held = Enter();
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
        using var held = Enter();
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
