using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

// Stage 69 of docs/architecture.md (step 8): the ILegacyMovement seam's DrinkIfNeededAsync (the bot's
// Upkeep.DrinkIfNeededAsync), which the walk, the pick-up and the object click await between their steps. FieldUpkeep
// implements it; a role of its own so their tests give the check without the survival's whole graph (the repairs trip,
// the mercenary, the potion drinker, the fight near her).

/// <summary>The survival check on the way: a potion, or out to town or the game, when life or mana call for it.</summary>
public interface IFieldUpkeep
{
    /// <summary>The survival check: a potion, or out to town or the game, when life or mana call for it.</summary>
    /// <param name="player">Her, as just read.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task DrinkIfNeededAsync(MainPlayer player, CancellationToken cancellationToken = default);
}
