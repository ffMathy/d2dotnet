using D2Dotnet.Automation.Town;

namespace D2Dotnet.Automation.Activities;

// Stage 37 of the architecture's migration: one visit's context (section 5.4), the state the visit keeps between visits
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

    /// <summary>The visit's profile (the full visit's when the quick one found their corpse in town).</summary>
    public TownVisitProfile Profile { get; }

    /// <summary>What the visits keep between them (the mercenary's kind, whether they are dead).</summary>
    public TownVisitState State { get; }

    /// <summary>The steps as they went, in order, follow-ups included; empty when the visit did not happen (not in town).</summary>
    public IReadOnlyList<TownStepRun> Ran => _ran;

    internal void Record(TownStepRun run) => _ran.Add(run);
}

/// <summary>
/// What the town visits and the field keep of the mercenary between visits: whether they are of the class's kind, since
/// when they stand beside them, the next entry of Greiz's list to hire, and whether they are dead.
/// </summary>
/// <remarks>
/// TownChores' statics <c>_rightKind</c>, <c>_besideSince</c>, <c>_nextEntry</c> and <c>MercenaryDead</c>, moved at
/// stage 37. They lived as long as the process, and the one instance registered still does, the town's services being
/// singletons (stage 69); section 8.3's game-scoped state would be a behaviour change of its own.
/// Stage 39: the members are the L3 Town.MercenaryState's, which the MercenaryService keeps; this is one, so the routine and the service share it.
/// </remarks>
public sealed class TownVisitState : MercenaryState;
