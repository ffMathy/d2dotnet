namespace D2Dotnet.Automation.Activities;

// Stage 69 (step 17) of the architecture's migration: a role of its own so the levelling's tests fake it (convention (d), as at
// steps 15 and 16); the levelling took it from the SampleBot's QuestRunner through ILegacyLevelling. The quests' catalogue
// answers it (Quests.LevellingQuests).

/// <summary>What the levelling asks of the quests: whether one is done, and the way into Tristram.</summary>
/// <remarks>
/// Default <see cref="D2Dotnet.Automation.Quests.LevellingQuests"/>, over the
/// <see cref="D2Dotnet.Automation.Quests.QuestCatalog"/>. Register one of your own before <c>AddD2Automation</c>,
/// and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="ILevellingQuests"/></example>
public interface ILevellingQuests
{
    /// <summary>
    /// The quest list's own check that <paramref name="quest"/> is done (the Search for Cain, the Tainted Sun, Baal's), as
    /// the levelling asks it.
    /// </summary>
    bool QuestDone(QuestId quest);

    /// <summary>Into Tristram, through the Cairn Stones' portal (not on foot).</summary>
    Task EnterTristramAsync(CancellationToken cancellationToken = default);
}
