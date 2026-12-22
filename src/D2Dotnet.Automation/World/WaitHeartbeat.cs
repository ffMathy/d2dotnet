namespace D2Dotnet.Automation.World;

/// <summary>
/// The heartbeat a clock wait beats (stage 23 of the architecture's migration: <see cref="ClockOptions.BeatOnWait"/>), over the
/// bot's own <see cref="Heartbeat"/>, so a beat at a wait is the beat a read of the player makes (the same guards, the
/// same <see cref="IHeartbeat.LastBeat"/>), with the two cases a wait meets that a read of the player does not:
/// <list type="bullet">
/// <item>no game (the menus, a load between games): a read of the player stops the bot ("Not in a game any more."),
/// but a wait there is the bot's own business (leaving a game, making the next); only the stop key is checked;</item>
/// <item>a death being handled (the <see cref="DeathGuard"/> threw for it and the character is still dead: the death screen, the
/// Esc, the screenshot): the death is not thrown again from the handler's own waits; only the stop key is checked.</item>
/// </list>
/// Otherwise the player is read once (on the state's current generation) and the heartbeat runs on that read.
/// </summary>
public sealed class WaitHeartbeat : IHeartbeat
{
    private readonly Heartbeat _heartbeat;
    private readonly CachedGameState _state;
    private readonly DeathGuard? _death;
    private readonly StopKeyGuard? _stop;

    /// <summary>
    /// Beats <paramref name="heartbeat"/> on <paramref name="state"/>'s player at a wait; <paramref name="death"/> tells
    /// a death being handled, <paramref name="stop"/> is checked alone when the heartbeat cannot run.
    /// </summary>
    public WaitHeartbeat(Heartbeat heartbeat, CachedGameState state, DeathGuard? death = null, StopKeyGuard? stop = null)
    {
        ArgumentNullException.ThrowIfNull(heartbeat);
        ArgumentNullException.ThrowIfNull(state);
        (_heartbeat, _state, _death, _stop) = (heartbeat, state, death, stop);
    }

    /// <inheritdoc />
    public DateTimeOffset LastBeat => _heartbeat.LastBeat;

    /// <inheritdoc />
    public void Beat()
    {
        if (_state.PlayerOrNull is not { } player || _death is { Reported: true } && DeathGuard.IsDead(player))
        {
            _stop?.Check(_heartbeat.NewContext());
            return;
        }

        _heartbeat.Beat(_heartbeat.NewContext(player));
    }
}
