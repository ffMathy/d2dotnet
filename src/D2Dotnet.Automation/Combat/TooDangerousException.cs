using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Combat;

// Stage 34 of the architecture's migration: the SampleBot's TooDangerous (Bot.Exceptions.cs), thrown by the clear of an area
// (AreaClearer), which moved here; the SampleBot kept the name as an alias until stage 69. The quests catch it where they leave the
// area. Stage 51: one of the interrupts (section 7.2), so the goal runner hands it to its handler (QuestRunner.Run caught
// it beside LowLife). No catch changes with it: none of the catches that let an interrupt pass ever saw one (their tries
// read the game's memory only), and the others name it.

/// <summary>Something too dangerous for the character is near: the character leaves the area (see <c>MonsterQueries.IsDeadly</c>).</summary>
public sealed class TooDangerousException : AutomationInterruptedException
{
    /// <summary>Too dangerous, for <paramref name="reason"/>.</summary>
    public TooDangerousException(string reason)
        : base(reason)
    {
    }

    /// <summary>Too dangerous, with no reason given.</summary>
    // (Never thrown so: an interrupt carries its reason in words, so this one says it plainly.)
    public TooDangerousException()
        : base("Too dangerous.")
    {
    }

    /// <summary>Too dangerous, for <paramref name="reason"/>, caused by <paramref name="inner"/>.</summary>
    public TooDangerousException(string reason, Exception inner)
        : base(reason, inner)
    {
    }
}
