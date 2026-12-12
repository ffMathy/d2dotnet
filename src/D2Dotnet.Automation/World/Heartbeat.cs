using D2Dotnet.Game;

namespace D2Dotnet.Automation.World;

/// <summary>
/// The <see cref="IHeartbeat"/>: runs its guards in <see cref="IHeartbeatGuard.Order"/> (those of the same order in the
/// order given) on one <see cref="HeartbeatContext"/>. A guard's exception ends the beat there, as the throws inside
/// <c>Bot.Player()</c> did (stage 16 of docs/architecture.md).
/// </summary>
public sealed class Heartbeat : IHeartbeat
{
    private readonly IHeartbeatGuard[] _guards;
    private readonly IGameState _state;
    private readonly TimeProvider _time;
    private long _lastBeatTicks = DateTimeOffset.MinValue.UtcTicks;

    // How many beats run on this thread now (a guard's event handler may read the player again): the clock's waits
    // inside a beat are no safe points (stage 23).
    [ThreadStatic]
    private static int t_beating;

    /// <summary>True while a beat of any heartbeat runs on the calling thread.</summary>
    public static bool BeatingOnThisThread => t_beating > 0;

    /// <summary>A heartbeat running <paramref name="guards"/> over <paramref name="state"/>, timed by <paramref name="time"/>.</summary>
    public Heartbeat(IEnumerable<IHeartbeatGuard> guards, IGameState state, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(guards);
        ArgumentNullException.ThrowIfNull(state);
        _guards = [.. guards.Select((guard, index) => (guard, index)).OrderBy(g => g.guard.Order).ThenBy(g => g.index).Select(g => g.guard)];
        _state = state;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The guards, in the order they run.</summary>
    public IReadOnlyList<IHeartbeatGuard> Guards => _guards;

    /// <inheritdoc />
    public DateTimeOffset LastBeat => new(Interlocked.Read(ref _lastBeatTicks), TimeSpan.Zero);

    /// <inheritdoc />
    public void Beat() => Beat(NewContext());

    /// <summary>A context for a beat now, on the heartbeat's state.</summary>
    public HeartbeatContext NewContext() => new(_state, _time.GetUtcNow());

    /// <summary>A context for a beat now on the heartbeat's state, with the player already read (<paramref name="player"/>).</summary>
    public HeartbeatContext NewContext(MainPlayer player) => new(_state, _time.GetUtcNow(), player);

    /// <summary>
    /// Runs every guard in order on <paramref name="context"/>: its caller then has the player the guards checked
    /// (<see cref="HeartbeatContext.Player"/>), the very object, even when the generation moved on meanwhile.
    /// </summary>
    public void Beat(HeartbeatContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Interlocked.Exchange(ref _lastBeatTicks, context.Now.UtcTicks);
        t_beating++;
        try
        {
            foreach (var guard in _guards)
                guard.Check(context);
        }
        finally
        {
            t_beating--;
        }
    }
}
