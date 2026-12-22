using D2Dotnet.Game;
using D2Dotnet.Automation.Diagnostics;

namespace D2Dotnet.Automation.World;

/// <summary>
/// The second guard: reads the player (the beat's first read: no game, an <see cref="AutomationStoppedException"/>)
/// and, when the character is dead (no life stat left, or 0), publishes <see cref="CharacterDied"/> and throws a
/// <see cref="CharacterDiedException"/>. Not while <see cref="Suspended"/> (the character is being brought back to life).
/// </summary>
public sealed class DeathGuard : IHeartbeatGuard
{
    private readonly IAutomationEvents _events;
    private volatile bool _suspended;
    private volatile bool _reported;

    /// <summary>A guard publishing on <paramref name="events"/>.</summary>
    public DeathGuard(IAutomationEvents events)
    {
        ArgumentNullException.ThrowIfNull(events);
        _events = events;
    }

    /// <summary>After the stop key.</summary>
    public const int DefaultOrder = 200;

    /// <inheritdoc />
    public int Order => DefaultOrder;

    /// <summary>True while the character is being brought back to life (the death screen's Esc): a death is not one again.</summary>
    public bool Suspended
    {
        get => _suspended;
        set => _suspended = value;
    }

    /// <summary>
    /// True from the beat that threw for their death until a beat sees them alive again: the death is being handled (the
    /// waits' heartbeat, <see cref="WaitHeartbeat"/>, does not throw it again meanwhile; a read of the player does, as
    /// before). Changes nothing the guard does.
    /// </summary>
    public bool Reported => _reported;

    /// <summary>
    /// Whether <paramref name="player"/> is dead: no life stat left, or 0, in a level. (In none yet, the game is still
    /// loading and the character has no stats: run 2630 took that for a death, "Died in None", and left the new game for another one
    /// to bring a corpse that was not there to town.)
    /// </summary>
    public static bool IsDead(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return player.Area != AreaId.None && (player.GetStat(StatId.Life) ?? 0) == 0;
    }

    /// <summary>Their experience when the character was last seen alive, and at the last death: just before it, and once the character was back to life.</summary>
    public (uint Now, uint BeforeDeath, uint AfterDeath) Experience { get; private set; }

    /// <inheritdoc />
    public void Check(HeartbeatContext context)
    {
        var player = context.Player;
        var dead = IsDead(player); // a dead character has no life stat left, or 0
        if (!dead && player.Experience > 0)
            Experience = _reported ? (player.Experience, Experience.Now, player.Experience) : Experience with { Now = player.Experience };
        if (!dead)
            _reported = false;
        if (!_suspended && dead)
        {
            _reported = true;
            _events.Publish(new CharacterDied(player.Area, player.Position));
            throw new CharacterDiedException(player.Area, player.Position);
        }
    }
}
