namespace D2Dotnet.Automation.Combat;

// Stage 34 of docs/architecture.md: the SampleBot's TooDangerous (Bot.Exceptions.cs), thrown by the clear of an area
// (AreaClearer), which moved here; the SampleBot keeps the name as an alias. A plain exception, as it was (not an
// interrupt): the quests catch it where they leave the area.

/// <summary>Something too dangerous for the character is near: she leaves the area (see <c>MonsterQueries.IsDeadly</c>).</summary>
public sealed class TooDangerousException : Exception
{
    /// <summary>Too dangerous, for <paramref name="reason"/>.</summary>
    public TooDangerousException(string reason)
        : base(reason)
    {
    }

    /// <summary>Too dangerous, with no reason given.</summary>
    public TooDangerousException()
    {
    }

    /// <summary>Too dangerous, for <paramref name="reason"/>, caused by <paramref name="inner"/>.</summary>
    public TooDangerousException(string reason, Exception inner)
        : base(reason, inner)
    {
    }
}
