using D2Dotnet.Game;

namespace D2Dotnet.Automation.Town;

/// <summary>
/// A restock plan that learns the belt's columns from how it comes back to town: told the belt on arriving, before it is
/// filled (<see cref="BeltStocker"/>).
/// </summary>
/// <remarks>
/// Default <see cref="ProfileRestockPlan"/>: its mana columns turn to healing when they come back untouched while the healing
/// ran out. An <see cref="IRestockPlan"/> of your own that implements it too is told; one that does not keeps its layout.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/TownRoles.cs" region="IBeltUse"/></example>
public interface IBeltUse
{
    /// <summary>The belt as it came back to town, before it is filled.</summary>
    /// <param name="belt">The belt on arriving.</param>
    /// <returns>What changed in the plan, in a player's words; null when nothing did.</returns>
    string? Observe(Belt belt);
}
