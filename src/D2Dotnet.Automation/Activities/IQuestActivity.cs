namespace D2Dotnet.Automation.Activities;

// Stage 52 of docs/architecture.md: the level policy (Goals.EscalatingLevelPolicy) counts beatings and hard tries by quest
// and asks the guide's level by quest, as the SampleBot's QuestRunner did (by IQuest.Id). An activity that is a quest's
// says which: the QuestActivity is one (the SampleBot's LegacyQuestActivity was, until the quests moved at stages 53 to 58).

/// <summary>An activity that is (a part of) a quest.</summary>
/// <remarks>
/// The defaults are the <see cref="D2Dotnet.Automation.Quests.QuestCatalog"/>'s quests, each a
/// <see cref="D2Dotnet.Automation.Quests.QuestActivity"/>; derive from that rather than implement this.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="IQuestActivity"/></example>
public interface IQuestActivity : IActivity
{
    /// <summary>The quest it belongs to (its counts are kept by it).</summary>
    QuestId Quest { get; }

    /// <summary>
    /// True when the levelling guide's boss level applies before it: false for the way on to the next act after the
    /// boss (the boat, the Hell Gate), which shares the boss quest's id.
    /// </summary>
    bool WaitsForGuideLevel { get; }
}
