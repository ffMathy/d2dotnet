using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Stage 69 (step 11) of the architecture's migration: the fight on the way the walk, its oncoming threat's errand and the level's
// explorer asked of the SampleBot's bot through ILegacyWalk.FightNearbyAsync (the AreaClearer's). A role, so their tests
// note the fight rather than run it.

/// <summary>Fights the enemies near her.</summary>
/// <remarks>
/// Default <see cref="AreaClearer"/>, which asks the <see cref="ITargetSelector"/> whom to fight and the
/// <see cref="IMonsterFight"/> to fight him. Register one of your own before <c>AddD2Automation</c>, and every
/// consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/CombatRoles.cs" region="INearbyFight"/></example>
public interface INearbyFight
{
    /// <summary>Fights the monsters within <paramref name="range"/> until none is left (those <paramref name="worth"/> picks, when given).</summary>
    /// <param name="range">How near, in subtiles.</param>
    /// <param name="worth">Which monsters are fought; all when null.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task FightNearbyAsync(int range, Func<Monster, bool>? worth = null, CancellationToken cancellationToken = default);
}

/// <summary>An <see cref="INearbyFight"/> whose fight is a routine (.claude/rules/flow-and-interrupts.md).</summary>
/// <remarks>
/// <see cref="INearbyFight"/> shipped, so the routine is this interface's (the <see cref="AreaClearer"/> is one). What
/// fights as part of something bigger (the walk's fight on the way, a room explored) nests it through
/// <see cref="NearbyFights.Within"/>: each monster's fight shows under it, and it can be ended between two of them.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/CombatRoles.cs" region="INearbyFightSteps"/></example>
public interface INearbyFightSteps : INearbyFight
{
    /// <summary>The fight with the monsters within <paramref name="range"/> as a routine: each one's fight nested in turn.</summary>
    /// <param name="range">How near, in subtiles.</param>
    /// <param name="worth">Which monsters are fought; all when null.</param>
    Routine FightNearby(int range, Func<Monster, bool>? worth = null);
}

/// <summary>Fights with what is near her as routines, of any <see cref="INearbyFight"/>.</summary>
public static class NearbyFights
{
    /// <summary>
    /// The fight of <paramref name="fight"/> within <paramref name="range"/> as a routine: its own when it is an
    /// <see cref="INearbyFightSteps"/>, else one step that runs <see cref="INearbyFight.FightNearbyAsync"/> to its end.
    /// </summary>
    /// <param name="fight">Who fights.</param>
    /// <param name="range">How near, in subtiles.</param>
    /// <param name="worth">Which monsters are fought; all when null.</param>
    public static Routine Within(INearbyFight fight, int range, Func<Monster, bool>? worth = null)
    {
        ArgumentNullException.ThrowIfNull(fight);
        return fight is INearbyFightSteps steps
            ? steps.FightNearby(range, worth)
            : Routines.Do("", cancellationToken => fight.FightNearbyAsync(range, worth, cancellationToken));
    }
}
