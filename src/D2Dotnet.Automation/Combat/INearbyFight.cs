using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Stage 69 (step 11) of the architecture's migration: the fight on the way the walk, its oncoming threat's errand and the level's
// explorer asked of the SampleBot's bot through ILegacyWalk.FightNearbyAsync (the AreaClearer's). A role, so their tests
// note the fight rather than run it.

/// <summary>Fights the enemies near them.</summary>
/// <remarks>
/// Default <see cref="AreaClearer"/>, which asks the <see cref="ITargetSelector"/> whom to fight and the
/// <see cref="IMonsterFight"/> to fight them. Register one of your own before <c>AddD2Automation</c>, and every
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
