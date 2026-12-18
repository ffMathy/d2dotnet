using D2Dotnet.Game;

namespace D2Dotnet.Automation.Town;

/// <summary>
/// A restock plan that learns the belt's columns from how it comes back to town: told the belt on arriving, before it is
/// filled (<see cref="BeltStocker"/>).
/// </summary>
public interface IBeltUse
{
    /// <summary>The belt as it came back to town, before it is filled.</summary>
    /// <param name="belt">The belt on arriving.</param>
    /// <returns>What changed in the plan, in a player's words; null when nothing did.</returns>
    string? Observe(Belt belt);
}
