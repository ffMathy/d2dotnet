namespace D2Dotnet.Automation.Activities;

// Stage 37 of docs/architecture.md: one visit's context (section 5.4), the state the visit keeps between visits
// (TownVisitState, section 8.3: TownChores' statics of the mercenary's kind and death), and what a visit ran.

/// <summary>A step of a visit as it went: the task, what it did, and why it ran or not.</summary>
/// <param name="Task">The task's name.</param>
/// <param name="Result">What it did (<see cref="TownTaskResult.Skipped"/> when it did not run).</param>
/// <param name="Reason">Why it ran, or why not.</param>
/// <param name="Depth">0 for a step of the profile, 1 for a follow-up of one, and so on.</param>
public sealed record TownStepRun(string Task, TownTaskResult Result, string Reason, int Depth);

/// <summary>One town visit: its profile, the state kept between visits, and the steps run so far.</summary>
public sealed class TownContext
{
    private readonly List<TownStepRun> _ran = [];

    /// <summary>A visit of <paramref name="profile"/>, with the state kept between visits.</summary>
    public TownContext(TownVisitProfile profile, TownVisitState state)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(state);
        (Profile, State) = (profile, state);
    }

    /// <summary>The visit's profile (the full visit's when the quick one found her corpse in town).</summary>
    public TownVisitProfile Profile { get; }

    /// <summary>What the visits keep between them (the mercenary's kind, whether he is dead).</summary>
    public TownVisitState State { get; }

    /// <summary>The steps as they went, in order, follow-ups included; empty when the visit did not happen (not in town).</summary>
    public IReadOnlyList<TownStepRun> Ran => _ran;

    internal void Record(TownStepRun run) => _ran.Add(run);
}

/// <summary>
/// What the town visits and the field keep of the mercenary between visits: whether he is of the class's kind, since
/// when he stands beside her, the next entry of Greiz's list to hire, and whether he is dead.
/// </summary>
/// <remarks>
/// TownChores' statics <c>_rightKind</c>, <c>_besideSince</c>, <c>_nextEntry</c> and <c>MercenaryDead</c>, moved at
/// stage 37. They lived as long as the process; one instance a bot keeps that (section 8.3 makes it game-scoped once the
/// game scope exists, stage 40, a behaviour change of its own).
/// </remarks>
public sealed class TownVisitState
{
    /// <summary>What the field showed of the mercenary's kind (null: not looked at yet since he was hired or brought back).</summary>
    public bool? RightMercenaryKind { get; set; }

    /// <summary>Since when the mercenary stands beside her (<see cref="DateTime.MaxValue"/>: not beside her).</summary>
    public DateTime MercenaryBesideSince { get; set; } = DateTime.MaxValue;

    /// <summary>The next entry of Greiz's list to hire when the kind was wrong, and how many were tried (at most four).</summary>
    public int NextHireEntry { get; set; }

    /// <summary>
    /// Whether her mercenary is dead (null: not known yet), for the rows of a hireling's menu (Resurrect above Hire):
    /// set when he dies, when one is seen alive, when a resurrection fails or succeeds, and when the hireling's list
    /// opens on the Resurrect row's place (none dead).
    /// </summary>
    public bool? MercenaryDead { get; set; }
}
