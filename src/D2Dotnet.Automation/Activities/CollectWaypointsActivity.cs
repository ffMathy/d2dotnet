using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Quests;

namespace D2Dotnet.Automation.Activities;

// Stage 54 of docs/architecture.md: the SampleBot's WaypointsQuest (Quests.cs), moved verbatim onto QuestActivity: the
// bot's calls are the ILegacyQuestSteps and ILegacyActQuests seams' (the WaypointRegistry's WaypointsOf and HasWaypoint,
// the WaypointTraveler's ActivateWaypoint, Failure). The waypoints that could not be activated in the run are the set
// given (the forwarder keeps it, as the quest's field was).

/// <summary>
/// Every waypoint of the act activated before going on to the next act: each one not on record is travelled to (from
/// another act through the towns' waypoints) and clicked.
/// </summary>
public sealed class CollectWaypointsActivity : QuestActivity
{
    private readonly ILegacyActQuests _acts;
    private readonly ActId _act;

    // A waypoint that could not be activated in this run: not tried again (the quest would never end).
    private readonly ISet<AreaId> _failed;

    /// <summary>The waypoints of <paramref name="act"/>; those that could not be activated kept in <paramref name="failed"/>.</summary>
    public CollectWaypointsActivity(QuestServices services, ILegacyActQuests acts, ActId act, ISet<AreaId>? failed = null)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(acts);
        (_acts, _act, _failed) = (acts, act, failed ?? new HashSet<AreaId>());
    }

    /// <inheritdoc/>
    public override string Title => $"{_act}: every waypoint";

    // Logged as the act's last quest.
    /// <inheritdoc/>
    public override QuestId Quest => Enum.GetValues<QuestId>().Last(q => q.Act() == _act);

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) => Missing().Count == 0;

    private List<AreaId> Missing() =>
        _acts.WaypointsOf(_act).Where(w => !_acts.HasWaypoint(Services.Bot.Player(), w) && !_failed.Contains(w)).ToList();

    /// <inheritdoc/>
    protected override async Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var missing = Missing();
        q.Log($"{_act}'s waypoints: {string.Join(", ", missing)} not activated yet.");
        // The nearest first (in the act's order, which is the way through it).
        foreach (var area in missing)
        {
            await Services.Bot.TravelToAsync(area, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!await _acts.ActivateWaypointAsync(force: true, cancellationToken: cancellationToken).ConfigureAwait(false))
            {
                _failed.Add(area);
                _acts.Failure($"The {area} waypoint could not be activated.");
                continue;
            }

            q.Log($"The {area} waypoint is activated.");
            Services.Bot.Proof($"{area} waypoint");
        }
    }
}
