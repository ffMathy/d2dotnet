namespace D2Dotnet.Automation.Build;

// Stage 69 (step 17) of docs/architecture.md: a role of its own so the levelling's tests fake it (convention (d), as at
// steps 15 and 16); the levelling took it from the SampleBot's QuestRunner through ILegacyLevelling.

/// <summary>Her unspent stat and skill points spent.</summary>
public interface IPointSpender
{
    /// <summary>Spends every unspent stat and skill point by the plan of the profile she plays with (none without a plan).</summary>
    Task SpendPointsAsync(CancellationToken cancellationToken = default);
}
