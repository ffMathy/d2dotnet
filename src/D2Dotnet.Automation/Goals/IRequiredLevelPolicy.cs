using D2Dotnet.Automation.Activities;

namespace D2Dotnet.Automation.Goals;

// Stage 51 of the architecture's migration (.claude/rules/roles-and-registration.md): the level an activity needs, and what a try's end tells it. The SampleBot's
// QuestRunner implemented it (the guide's boss level, the beatings and the hard tries, Quests.cs) until stage 52 moved
// that into EscalatingLevelPolicy, the default.

/// <summary>How a try of an activity ended, as the level policy counts it.</summary>
public enum TryOutcome
{
    /// <summary>Driven out: low life, too dangerous, or a death.</summary>
    DrivenOut,

    /// <summary>Their mana and the potions for it spent, their life not in danger: to town for more.</summary>
    OutOfMana,

    /// <summary>Driven out by a death: as <see cref="DrivenOut"/>, and counted against a levelling area whatever it gave.</summary>
    Died,

    /// <summary>
    /// To town to heal and back through the portal: what the character killed stays dead. The default counts it as
    /// <see cref="DrivenOut"/> only when nothing was killed since the last such trip.
    /// </summary>
    HealedInTown,
}

/// <summary>The level an activity needs now.</summary>
/// <remarks>
/// Default <see cref="EscalatingLevelPolicy"/>: the quest's and the guides' level, and more after each try that
/// drove them out. Register one of your own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="IRequiredLevelPolicy"/></example>
public interface IRequiredLevelPolicy
{
    /// <summary>The character level wanted before <paramref name="activity"/> is tried; below it, the character levels first.</summary>
    int RequiredLevel(IActivity activity, ActivityContext context);

    /// <summary>Counts how a try of <paramref name="activity"/> ended.</summary>
    void Record(IActivity activity, TryOutcome outcome);
}
