namespace D2Dotnet.Automation.Build;

// Stage 69 (step 17) of the architecture's migration: a role of its own so the levelling's tests fake it (convention (d), as at
// steps 15 and 16); the levelling took it from the SampleBot's QuestRunner through ILegacyLevelling.

/// <summary>Their unspent stat and skill points spent.</summary>
/// <remarks>
/// Default <see cref="PointSpender"/>: the points spent as the profile's
/// <see cref="D2Dotnet.Automation.Characters.BuildPlan"/> asks, through the game's own panels. Register one of your
/// own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="IPointSpender"/></example>
public interface IPointSpender
{
    /// <summary>Spends every unspent stat and skill point by the plan of the profile the character plays with (none without a plan).</summary>
    Task SpendPointsAsync(CancellationToken cancellationToken = default);
}
