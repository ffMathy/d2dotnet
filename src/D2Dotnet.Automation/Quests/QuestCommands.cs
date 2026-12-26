using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests;

/// <summary>
/// The boss <paramref name="IsBoss"/> picks fought until dead (<see cref="Combat.FightBoss"/>), and then what they dropped picked up where they fell
/// (<see cref="BossLoot"/>): true once they are dead.
/// </summary>
/// <param name="IsBoss">Which monster is the boss.</param>
/// <param name="Name">Their name, as a player says it.</param>
public sealed record KillBoss(Func<Monster, bool> IsBoss, string Name);

/// <summary>The bosses killed for what they drop.</summary>
public static class KillBossHandler
{
    /// <summary>Kills the boss and picks up their drop.</summary>
    /// <param name="command">The command.</param>
    /// <param name="services">What the fight and the pick-up are done with.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(KillBoss command, QuestServices services, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(services);
        return services.KillBossAsync(command.IsBoss, command.Name, cancellationToken);
    }
}
