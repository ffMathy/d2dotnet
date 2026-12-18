using D2Dotnet.Game;

namespace D2Dotnet.Automation.World;

// Stage 69 (step 16) of the architecture's migration: a role of its own so the act quests' tests fake it (convention (d), as at
// step 15); the act quests took it from the SampleBot's bot through ILegacyActQuests.

/// <summary>The open ground of a level.</summary>
/// <remarks>
/// Default <see cref="WorldGrid"/>. Register one of your own before <c>AddD2Automation</c>, and every consumer
/// takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/WorldRoles.cs" region="IWalkableGround"/></example>
public interface IWalkableGround
{
    /// <summary>The open ground of <paramref name="here"/> nearest <paramref name="target"/>, within <paramref name="within"/>; null when none.</summary>
    Point? NearestWalkable(AreaId here, Point target, int within);
}
