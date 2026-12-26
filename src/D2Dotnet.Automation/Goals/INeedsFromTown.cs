namespace D2Dotnet.Automation.Goals;

/// <summary>An activity that knows of something it will need from town: it says so before the town visit that comes before it.</summary>
/// <remarks>
/// The default is <see cref="Quests.Act4.TerrorsEnd"/>: it asks for the mercenary when the first of Diablo's seal bosses is one only they can hurt;
/// every other quest that ends in a boss asks for a dead one who is paid for.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="INeedsFromTown"/></example>
public interface INeedsFromTown
{
    /// <summary>Notes what the visit is to bring (the mercenary, for a boss only they can hurt).</summary>
    void BeforeTown();
}
