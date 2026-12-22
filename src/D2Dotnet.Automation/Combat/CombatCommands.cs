using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Stage 5 of the commands (.claude/rules/actions-as-commands.md): their fights, at the level of an action a player names
// ("fighting the Flayer", "fighting what is close by", "fighting Mephisto"). The roles that fight them (IMonsterFight,
// INearbyFight, IBossFight) are what the handlers take, so a role a user registers still fights; the fight's ticks and
// tactics stay those roles' strategies, not commands (a bus per tick buys nothing). Each handler
// awaits the role's method in the sender's run, so its marks nest there.

/// <summary>One monster fought until it dies, leaves, or <paramref name="Seconds"/> pass.</summary>
/// <param name="Monster">The monster.</param>
/// <param name="Seconds">The longest the fight lasts.</param>
public sealed record FightMonster(UnitId Monster, int Seconds = 12);

/// <summary>The monsters within <paramref name="Range"/> fought until none is left (those <paramref name="Worth"/> picks, when given).</summary>
/// <param name="Range">How near, in subtiles.</param>
/// <param name="Worth">Which monsters are fought; all when null.</param>
public sealed record ClearAround(int Range, Func<Monster, bool>? Worth = null);

/// <summary>The boss <paramref name="IsBoss"/> picks fought until dead: true once they are.</summary>
/// <param name="IsBoss">Which monster is the boss.</param>
/// <param name="Name">Their name, as a player says it.</param>
public sealed record FightBoss(Func<Monster, bool> IsBoss, string Name);

/// <summary>The fights, each by the role that fights it.</summary>
public static class CombatHandler
{
    /// <summary>Fights them.</summary>
    /// <param name="command">The command.</param>
    /// <param name="fight">The fight of one monster.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(FightMonster command, IMonsterFight fight, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(fight);
        return fight.FightAsync(command.Monster, command.Seconds, cancellationToken);
    }

    /// <summary>Clears around them.</summary>
    /// <param name="command">The command.</param>
    /// <param name="fight">The fight with what is near.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(ClearAround command, INearbyFight fight, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(fight);
        return fight.FightNearbyAsync(command.Range, command.Worth, cancellationToken);
    }

    /// <summary>Fights the boss.</summary>
    /// <param name="command">The command.</param>
    /// <param name="fight">The boss fight.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task<bool> Handle(FightBoss command, IBossFight fight, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(fight);
        return fight.FightAsync(command.IsBoss, command.Name, cancellationToken);
    }
}
