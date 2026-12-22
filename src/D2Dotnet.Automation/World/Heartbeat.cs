using D2Dotnet.Game;

namespace D2Dotnet.Automation.World;

/// <summary>
/// The <see cref="IHeartbeat"/>: runs its guards in <see cref="IHeartbeatGuard.Order"/> (those of the same order in the
/// order given) on one <see cref="HeartbeatContext"/>. A guard's exception ends the beat there, as the throws inside
/// <c>Bot.Player()</c> did (stage 16 of the architecture's migration).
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

    // Set on a watcher's own thread (the survival watch): a beat there only reads them. Its guards are the flow's (a flight
    // thrown there killed the bot: run2953, 08:15:16, the watch's safe-landing search read them through a HeartbeatPlayer),
    // and its beat is not the flow's (it hid the flow's silence from the watch).
    [ThreadStatic]
    private static bool t_watching;

    // The beat under way on this thread (the state of one call, put back when it ends): a read of them inside a guard takes
    // its player instead of beating again. (A nested beat read them once more: the game left between the two reads while the character
    // was leaving it, and "Not in a game any more" out of the hazard read stopped the bot, 17 December 2026.)
    [ThreadStatic]
    private static HeartbeatContext? t_current;

    /// <summary>The beat under way on this thread, or null outside one.</summary>
    public static HeartbeatContext? CurrentOnThisThread => t_current;

    /// <summary>
    /// Marks the calling thread as a watcher's: a beat on it from now on only reads them, with no guard run and the flow's
    /// last beat left as it was. Called once by a thread beside the flow that reads through the flow's roles.
    /// </summary>
    public static void WatchOnThisThread() => t_watching = true;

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
        if (t_watching)
            return;
        Interlocked.Exchange(ref _lastBeatTicks, context.Now.UtcTicks);
        t_beating++;
        var outer = t_current;
        t_current = context;
        try
        {
            foreach (var guard in _guards)
                guard.Check(context);
        }
        catch (NotInGameException)
        {
            // The game ended under the beat (the character was leaving it): nothing left to guard. Not a stop: whatever reads the game
            // next outside a beat throws it again where it is handled. (A guard's read of the act map or the belt's plan as
            // the character left stopped the bot three times in 40 minutes, run3084, run3258, run3273, 17 December 2026.)
        }
        finally
        {
            t_current = outer;
            t_beating--;
        }
    }
}
