using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

// Stage 69 of the architecture's migration (step 8): the ILegacyMovement seam's DrinkIfNeededAsync (the bot's
// Upkeep.DrinkIfNeededAsync), which the walk, the pick-up and the object click await between their steps. FieldUpkeep
// implements it; a role of its own so their tests give the check without the survival's whole graph (the repairs trip,
// the mercenary, the potion drinker, the fight near them).

/// <summary>The survival check on the way: a potion, or out to town or the game, when life or mana call for it.</summary>
/// <remarks>
/// Default <see cref="FieldUpkeep"/>, which asks the <see cref="ISurvivalPolicy"/> through the
/// <see cref="SurvivalCheck"/>. One of your own, registered before <c>AddD2Automation</c>, reaches what asks for
/// the interface; the services that use more of the class keep the library's, unless that class is registered too.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SurvivalRoles.cs" region="IFieldUpkeep"/></example>
public interface IFieldUpkeep
{
    /// <summary>The survival check: a potion, or out to town or the game, when life or mana call for it.</summary>
    /// <param name="player">Them, as just read.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task DrinkIfNeededAsync(MainPlayer player, CancellationToken cancellationToken = default);
}
