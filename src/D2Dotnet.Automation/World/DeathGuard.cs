using D2Dotnet.Automation.Diagnostics;

namespace D2Dotnet.Automation.World;

/// <summary>
/// The second guard: reads the player (the beat's first read: no game, an <see cref="AutomationStoppedException"/>)
/// and, when she is dead (no life stat left, or 0), publishes <see cref="CharacterDied"/> and throws a
/// <see cref="CharacterDiedException"/>. Not while <see cref="Suspended"/> (she is being brought back to life).
/// </summary>
public sealed class DeathGuard : IHeartbeatGuard
{
    private readonly IAutomationEvents _events;
    private volatile bool _suspended;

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

    /// <summary>True while she is being brought back to life (the death screen's Esc): a death is not one again.</summary>
    public bool Suspended
    {
        get => _suspended;
        set => _suspended = value;
    }

    /// <inheritdoc />
    public void Check(HeartbeatContext context)
    {
        var player = context.Player;
        if (!_suspended && (player.GetStat(StatId.Life) ?? 0) == 0) // a dead character has no life stat left, or 0
        {
            _events.Publish(new CharacterDied(player.Area, player.Position));
            throw new CharacterDiedException(player.Area, player.Position);
        }
    }
}
