using D2Dotnet.Game;

namespace D2Dotnet.Automation.World;

/// <summary>
/// The reactions that run at a safe point (docs/architecture.md, sections 5.1 and 7.1): what <c>Bot.Player()</c> did
/// besides the read, each a <see cref="IHeartbeatGuard"/>, run in their <see cref="IHeartbeatGuard.Order"/>.
/// </summary>
/// <remarks>
/// Default <see cref="Heartbeat"/>; a clock wait beats the <see cref="WaitHeartbeat"/> over it. The guards are a
/// fixed list: to add one, register a <see cref="Heartbeat"/> with it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/WorldRoles.cs" region="IHeartbeat"/></example>
public interface IHeartbeat
{
    /// <summary>Runs every guard in order. May throw an <see cref="AutomationInterruptedException"/>.</summary>
    void Beat();

    /// <summary>When <see cref="Beat"/> last ran (<see cref="DateTimeOffset.MinValue"/> before the first).</summary>
    DateTimeOffset LastBeat { get; }
}

/// <summary>One reaction checked at each heartbeat.</summary>
/// <remarks>
/// The defaults, in the order <c>Bot.Player()</c> had them: <see cref="StopKeyGuard"/> (End pressed: an
/// <see cref="AutomationStoppedException"/>), <see cref="DeathGuard"/> (the first read of the player; dead: a
/// <see cref="CharacterDiedException"/>), <see cref="AreaArrivalGuard"/> (publishes <c>AreaEntered</c>) and
/// <see cref="StuckWatchdog"/> (five minutes within 10 by 10 tiles: a stop; gaps over 30 s ignored).
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/WorldRoles.cs" region="IHeartbeatGuard"/></example>
public interface IHeartbeatGuard
{
    /// <summary>Where the guard runs among the others: lower first.</summary>
    int Order { get; }

    /// <summary>Checks the game at this beat; throws an <see cref="AutomationInterruptedException"/> to interrupt.</summary>
    void Check(HeartbeatContext context);
}

/// <summary>What one heartbeat sees: the game state, the player (read once, by the first guard that asks), the time.</summary>
public sealed class HeartbeatContext
{
    private MainPlayer? _player;

    /// <summary>A beat on <paramref name="state"/> at <paramref name="now"/>.</summary>
    public HeartbeatContext(IGameState state, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(state);
        (State, Now) = (state, now);
    }

    /// <summary>A beat on <paramref name="state"/> at <paramref name="now"/>, the player already read (<paramref name="player"/>).</summary>
    public HeartbeatContext(IGameState state, DateTimeOffset now, MainPlayer player)
        : this(state, now)
    {
        ArgumentNullException.ThrowIfNull(player);
        _player = player;
    }

    /// <summary>The game state of the beat.</summary>
    public IGameState State { get; }

    /// <summary>When the beat began.</summary>
    public DateTimeOffset Now { get; }

    /// <summary>
    /// The main player, read the first time a guard asks (after the stop key, as <c>Bot.Player()</c> read it) and the
    /// same for the rest of the beat. Throws <see cref="AutomationStoppedException"/> when no game is running.
    /// </summary>
    public MainPlayer Player => _player ??= State.Player;
}
