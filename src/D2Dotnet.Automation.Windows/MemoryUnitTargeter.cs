using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Windows;

// Moved from the SampleBot's ClickTargets.Interact at stage 18 of the architecture's migration: the bot's
// input, reader, window, player and clock given to it; the hover held for casts (Bot.Hover) made here too, so one
// HoveredUnitOverride serves both. Otherwise unchanged. At stage 19 it writes through the hook's IProcessMemoryWriter
// (the same write) rather than the hook, which it no longer sees. At stage 60 Interact became InteractAsync: its two waits
// awaited on the clock, the writer awaited at the end rather than waited for.

/// <summary>
/// Clicks a unit through the game's memory: its type and id written into the hovered-unit record (a flag, the type at
/// +4, the id at +8) for the click and the frames after it (the game picks the hovered unit every frame from the
/// cursor, so it is written again and again), the click sent at the unit's spot. Andariel's door, 32 subtiles off,
/// opened this way with nothing under the cursor.
/// </summary>
public sealed class MemoryUnitTargeter : IUnitTargeter, IDisposable
{
    private readonly IGameInput _input;
    private readonly IProcessMemoryWriter _memory;
    private readonly nuint _hoverAddress;
    private readonly GameWindow _window;
    private readonly Func<Point> _playerPosition;
    private readonly IGameClock _clock;
    private readonly Lazy<HoveredUnitOverride> _override;

    /// <summary>A targeter over the game's memory.</summary>
    /// <param name="input">The input the clicks go through (its aim told to the game by the hook).</param>
    /// <param name="memory">Writes the hovered unit into the game (the hook's <see cref="InputHook.Memory"/>).</param>
    /// <param name="hoverAddress">The game's hovered-unit record (<see cref="HoverAddress"/>).</param>
    /// <param name="window">The game's window, which projects the unit's spot on the screen.</param>
    /// <param name="playerPosition">Where the character stands now (read afresh at each call).</param>
    /// <param name="clock">The waits.</param>
    public MemoryUnitTargeter(IGameInput input, IProcessMemoryWriter memory, nuint hoverAddress, GameWindow window,
        Func<Point> playerPosition, IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(playerPosition);
        ArgumentNullException.ThrowIfNull(clock);
        (_input, _memory, _hoverAddress, _window, _playerPosition, _clock) = (input, memory, hoverAddress, window, playerPosition, clock);
        _override = new Lazy<HoveredUnitOverride>(() => new HoveredUnitOverride(memory, hoverAddress, clock));
    }

    /// <summary>The address of the game's hovered-unit record, as <paramref name="reader"/> found it.</summary>
    public static nuint HoverAddress(GameReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return unchecked(reader.Process.ModuleBaseAddress + reader.Offsets.Hover);
    }

    /// <summary>
    /// While the character casts (a Teleport's landing still under way), how long their cast lasts by their faster cast rate (their
    /// breakpoint's frames, <see cref="D2Dotnet.Game.MainPlayer.CastingFrames"/>); null when the character is not casting. The game takes no click while
    /// the character casts, so a click waits until the character is out of the cast's mode, for at most that long. Null: not looked at.
    /// </summary>
    // (83 first clicks at the Forgotten Tower's door took them nowhere, made just after the Teleport there with them still in
    // the cast's mode (10), about 2 s lost at each Countess run, runs 2929 to 2939.)
    public Func<TimeSpan?>? CastUnderWay { get; init; }

    /// <summary>The hover held for bursts of casts (made on first use; it runs a writer thread).</summary>
    public HoveredUnitOverride Override => _override.Value;

    /// <inheritdoc/>
    /// <remarks>Always true: the click goes whatever is under the cursor. The aim defaults to 20 original pixels up the unit.</remarks>
    public async Task<bool> InteractAsync(UnitRef unit, MouseButton button = MouseButton.Left, (int X, int Y)? aim = null,
        CancellationToken cancellationToken = default)
    {
        if (CastUnderWay?.Invoke() is { } lasts)
            for (var castUntil = _clock.Time.GetUtcNow() + lasts; CastUnderWay() is not null && _clock.Time.GetUtcNow() < castUntil;)
                await _clock.DelayAsync(TimeSpan.FromMilliseconds(20), "ClickTargets.Cast", cancellationToken).ConfigureAwait(false);
        var record = new byte[12];
        BitConverter.TryWriteBytes(record.AsSpan(0), (ushort)1);
        BitConverter.TryWriteBytes(record.AsSpan(4), (uint)unit.Type);
        BitConverter.TryWriteBytes(record.AsSpan(8), unit.Id.Value);
        // The first write is made here, before the click can go: a writer started on the thread pool may not run until
        // after the click (a busy pool), and the click would then go at whatever is under the cursor. The writes again
        // and again go on a thread of their own for the same reason.
        _memory.Write(_hoverAddress, record);
        Interlocked.Increment(ref _interacting);
        using var stop = new CancellationTokenSource();
        // (Off the flow, stage 60: the writer never takes the bot's safe point.)
        var writer = DetachedStart.Run(() => Task.Factory.StartNew(() =>
        {
            while (!stop.IsCancellationRequested)
                _memory.Write(_hoverAddress, _override is { IsValueCreated: true, Value.HoldsNone: true } ? Nothing : record);
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default));
        try
        {
            // (A frame of the game for it to read the unit as hovered before the click.)
            await _clock.DelayAsync(GameFrames.One, "ClickTargets.Interact", cancellationToken).ConfigureAwait(false);
            _input.AimAt(_window.ToScreen(_playerPosition(), unit.Position, aim ?? (0, -20)));
            if (button == MouseButton.Right)
                _input.RightClick();
            else
                _input.LeftClick();
            // Held two of the game's frames (25 a second) after the click, for the game to read it: those who click wait for
            // what the click does themselves (an item gone, a menu open) and click again if nothing came. (Was 200 ms,
            // kept from the first bot with no reason given: a fifth of a second idle at every item, chest and door, run2871,
            // 16 December 2026, 600 to 700 ms each gold pickup with the Teleport to the next.)
            await _clock.DelayAsync(HeldAfterClick, "ClickTargets.Interact", cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await stop.CancelAsync().ConfigureAwait(false);
            await writer.ConfigureAwait(false);
            Interlocked.Decrement(ref _interacting);
        }

        return true;
    }

    private static readonly TimeSpan HeldAfterClick = GameFrames.Of(2);

    // Between two clicks of a run of them: two frames of the game, so each is seen.
    private static readonly TimeSpan BetweenClicks = TimeSpan.FromMilliseconds(30);

    /// <summary>
    /// Left clicks on the unit one after another, held as the hovered unit all the while, until <paramref name="done"/> (asked
    /// before each) or for <paramref name="atMost"/>. No wait before the first or after the last: one that comes too early
    /// is followed by the next.
    /// </summary>
    /// <returns>The clicks made.</returns>
    public async Task<int> InteractUntilAsync(UnitRef unit, Func<bool> done, TimeSpan atMost, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(done);
        var (clicks, until) = (0, _clock.Time.GetUtcNow() + atMost);
        using var held = Hold(unit);
        for (; !done() && _clock.Time.GetUtcNow() < until; clicks++)
        {
            _input.AimAt(_window.ToScreen(_playerPosition(), unit.Position, (0, -20)));
            _input.LeftClick();
            await _clock.DelayAsync(BetweenClicks, "ClickTargets.InteractUntil", cancellationToken).ConfigureAwait(false);
        }

        return clicks;
    }

    /// <inheritdoc/>
    public IDisposable Hold(UnitRef unit) => Override.Holding(unit.Type, unit.Id);

    /// <inheritdoc/>
    public IDisposable HoldNone() => Override.HoldingNone();

    /// <inheritdoc/>
    public bool Holds => Volatile.Read(ref _interacting) > 0 || _override is { IsValueCreated: true, Value.Holds: true };

    // The clicks through memory under way, each writing its unit as hovered; and the record with none.
    private int _interacting;
    private static readonly byte[] Nothing = new byte[12];

    /// <summary>Stops the hover's writer, if it was started.</summary>
    public void Dispose()
    {
        if (_override.IsValueCreated)
            _override.Value.Dispose();
    }
}
