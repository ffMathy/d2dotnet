namespace D2Dotnet.Automation.Town;

/// <summary>How a town portal just opened is clicked on (measured against each other by <c>d2dotnet run portal-timing</c>).</summary>
public enum PortalClicking
{
    /// <summary>Again and again from the first sight of it until the character leaves: no wait to get wrong, on a slow computer too.</summary>
    Repeated,

    /// <summary>One click at the first sight of it, again when it did nothing.</summary>
    OnceSeen,

    /// <summary>One click when it has risen, again when it did nothing.</summary>
    OnceOpen,
}

/// <summary>The times of one town portal, from the cast to the first sign that the character leaves.</summary>
public sealed record PortalTimes
{
    /// <summary>The first key or click of the cast.</summary>
    public DateTime? Cast { get; init; }

    /// <summary>The portal read among the objects.</summary>
    public DateTime? Seen { get; init; }

    /// <summary>It had risen (its mode no longer 1).</summary>
    public DateTime? Open { get; init; }

    /// <summary>The area changes, or the loading screen is up; null when it never did.</summary>
    public DateTime? Leaving { get; init; }

    /// <summary>The clicks on it.</summary>
    public int Clicks { get; init; }
}
