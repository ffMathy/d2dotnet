using D2Dotnet.Maps;

namespace D2Dotnet.Automation.World;

// Stage 69 of the architecture's migration (step 9): the ILegacyCombat seam's Act and KnownAct, which the SampleBot's Bot answered
// with its ActMapCache. A role of its own, as IPlayerGrid is for the grid (step 8), so the monster reads' and the fight's
// tests give an act (its difficulty, its levels) without the game's files and map context the ActMapCache generates
// from; the ActMapCache implements it.

/// <summary>The generated map of the act the character is in.</summary>
/// <remarks>
/// Default <see cref="ActMapCache"/>: the act generated from the game's seed, once an act. Register one of your own
/// before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/WorldRoles.cs" region="IActMap"/></example>
public interface IActMap
{
    /// <summary>The generated map of the act the player is in, generated again when the act or the game changes.</summary>
    /// <exception cref="AutomationStoppedException">The character is not in a game, or their area is in no act.</exception>
    GeneratedAct Act { get; }

    /// <summary>The act generated last, without reading the game (null before the first).</summary>
    GeneratedAct? KnownAct { get; }
}
