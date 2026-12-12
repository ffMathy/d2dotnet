using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Stage 69 (step 11) of docs/architecture.md: the fight on the way the walk, its oncoming threat's errand and the level's
// explorer asked of the SampleBot's bot through ILegacyWalk.FightNearbyAsync (the AreaClearer's). A role, so their tests
// note the fight rather than run it.

/// <summary>Fights the enemies near her.</summary>
public interface INearbyFight
{
    /// <summary>Fights the monsters within <paramref name="range"/> until none is left (those <paramref name="worth"/> picks, when given).</summary>
    /// <param name="range">How near, in subtiles.</param>
    /// <param name="worth">Which monsters are fought; all when null.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task FightNearbyAsync(int range, Func<Monster, bool>? worth = null, CancellationToken cancellationToken = default);
}
