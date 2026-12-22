using D2Dotnet.Game;

namespace D2Dotnet.Automation.World;

// Stage 69 of the architecture's migration (step 8): the SampleBot's Bot.Player() (Bot.Core.cs), the read the ILegacyMovement seam
// gave the movement, the navigation and the interaction, moved here verbatim: the state invalidated, a beat, the beat's
// player. (AddWindowsGameInput's HeartbeatPlayer does the same for the Windows roles.)

/// <summary>
/// Them, read afresh at a safe point: the game state invalidated, a heartbeat (its guards run: End, the death, the arrival,
/// the stuck watchdog), and the player that beat read.
/// </summary>
/// <remarks>
/// The state is invalidated first, so each call reads the player afresh (callers read it again in loops with no wait or
/// input between, and golden tests change the replayed player between calls); the beat's guards and the value returned
/// share that one read (the beat's: another thread's wait may move the generation on in between, and the player returned
/// is still the one the guards checked).
/// </remarks>
public sealed class HeartbeatPlayer
{
    private readonly IGameState _state;
    private readonly Heartbeat _heartbeat;

    /// <summary>Their read through <paramref name="heartbeat"/>, over <paramref name="state"/>.</summary>
    /// <param name="state">The game state the heartbeat reads (invalidated before each read).</param>
    /// <param name="heartbeat">The heartbeat whose guards check each read.</param>
    public HeartbeatPlayer(IGameState state, Heartbeat heartbeat)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(heartbeat);
        (_state, _heartbeat) = (state, heartbeat);
    }

    /// <summary>The main player read anew, after the heartbeat's guards checked them.</summary>
    /// <exception cref="AutomationInterruptedException">A guard interrupted (End pressed, the character died, the character is stuck), or no game runs.</exception>
    public MainPlayer Player()
    {
        // Inside a beat (a guard reading them): that beat's player, not a beat inside the beat.
        if (Heartbeat.CurrentOnThisThread is { } current)
            return current.Player;
        _state.Invalidate();
        var beat = _heartbeat.NewContext();
        _heartbeat.Beat(beat);
        return beat.Player;
    }
}
