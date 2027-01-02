using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Quests;

namespace D2Dotnet.Automation.Activities;

// Stage 54 of the architecture's migration: the SampleBot's WaypointsQuest (Quests.cs), moved verbatim onto QuestActivity: the
// bot's calls became the ILegacyQuestSteps and ILegacyActQuests seams' (the WaypointRegistry's WaypointsOf and HasWaypoint,
// the WaypointTraveler's ActivateWaypoint, Failure). The waypoints that could not be activated in the run are the set
// given, else this activity's own (as the quest's field was).

/// <summary>
/// Every waypoint of the act activated before going on to the next act: each one not on record is travelled to (from
/// another act through the towns' waypoints) and clicked.
/// </summary>
public sealed class CollectWaypointsActivity : QuestActivity
{
    private readonly ActId _act;

    // A waypoint that could not be activated in this run: not tried again (the quest would never end).
    private readonly ISet<AreaId> _failed;

    /// <summary>The waypoints of <paramref name="act"/>; those that could not be activated kept in <paramref name="failed"/>.</summary>
    public CollectWaypointsActivity(QuestServices services, ActId act, ISet<AreaId>? failed = null)
        : base(services)
    {
        (_act, _failed) = (act, failed ?? new HashSet<AreaId>());
    }

    /// <inheritdoc/>
    public override string Title => $"{Goals.Goals.ActName(_act)}: every waypoint";

    // The act's last quest, whose end it goes with.
    /// <inheritdoc/>
    public override QuestId Quest => Enum.GetValues<QuestId>().Last(q => q.Act() == _act);

    /// <inheritdoc/>
    public override string LogName => $"{_act}Waypoints";

    /// <inheritdoc/>
    public override bool IsErrand => true;

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) => Missing().Count == 0;

    private List<AreaId> Missing() =>
        Services.WaypointsOf(_act).Where(w => !Services.HasWaypoint(Services.Player(), w) && !_failed.Contains(w)).ToList();

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var missing = Missing();
        q.Log($"{_act}'s waypoints: {string.Join(", ", missing)} not activated yet.");
        // The nearest first (in the act's order, which is the way through it).
        foreach (var area in missing)
        {
            // (A game just started holds no save yet, so every waypoint looks missing until the first menu of one is open, which lists those they have: 34 of them, every one theirs,
            // set out for one after the other; run4681 14:03:46, 2 January 2027.)
            if (Services.HasWaypoint(Services.Player(), area))
                continue;
            await Services.TravelAsync(area, cancellationToken).ConfigureAwait(false);
            bool activated = default;
            activated = await Services.ActivateWaypointAsync(force: true, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!activated)
            {
                _failed.Add(area);
                Services.Failure($"The {area} waypoint could not be activated.");
                continue;
            }

            q.Log($"The {area} waypoint is activated.");
            Services.Proof($"{area} waypoint");
        }
    }
}
