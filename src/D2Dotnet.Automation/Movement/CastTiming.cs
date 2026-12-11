namespace D2Dotnet.Automation.Movement;

// Stage 28 of docs/architecture.md: the SampleBot's Bot.CastMs (550), the time a cast's animation takes before the next
// cast goes. It stays 550 ms for the Sorceress in this stage; the FCR breakpoints of the profile come later (section 6.1).

/// <summary>How long a cast's animation lasts, before which another cast is lost (an options record, section 5.8).</summary>
public sealed record CastTiming
{
    /// <summary>
    /// The time from one cast's start to when the next can go: 13 frames at 0% faster cast rate, about half a second (a
    /// cast within it is lost, the hop counted failed after 0.8 s, and a walk step taken: 2 to 3.6 s between hops).
    /// </summary>
    public TimeSpan Cast { get; init; } = TimeSpan.FromMilliseconds(550);
}
