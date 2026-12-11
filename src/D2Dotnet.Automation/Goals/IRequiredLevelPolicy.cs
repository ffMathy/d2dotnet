using D2Dotnet.Automation.Activities;

namespace D2Dotnet.Automation.Goals;

// Stage 51 of docs/architecture.md, section 5.6: the level an activity needs, and what a try's end tells it. The SampleBot's
// QuestRunner implemented it (the guide's boss level, the beatings and the hard tries, Quests.cs) until stage 52 moved
// that into EscalatingLevelPolicy, the default.

/// <summary>How a try of an activity ended, as the level policy counts it.</summary>
public enum TryOutcome
{
    /// <summary>Driven out: low life or mana, a flight to town to heal, too dangerous, or a death.</summary>
    DrivenOut,
}

/// <summary>The level an activity needs now.</summary>
public interface IRequiredLevelPolicy
{
    /// <summary>The character level wanted before <paramref name="activity"/> is tried; below it, she levels first.</summary>
    int RequiredLevel(IActivity activity, ActivityContext context);

    /// <summary>Counts how a try of <paramref name="activity"/> ended.</summary>
    void Record(IActivity activity, TryOutcome outcome);
}
