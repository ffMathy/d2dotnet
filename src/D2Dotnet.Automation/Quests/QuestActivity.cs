using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Quests;

// Stage 53 of docs/architecture.md, section 4.3: the quest as an activity, by template method. The SampleBot's IQuest
// (Quests.cs) had an Id, a MinimumLevel, IsDone, RewardGivers, Title and Run, and each quest added its quest items to
// bot.QuestItems at the start of Run; QuestActivity keeps the same defaults (level 1, no reward givers, done once the quest
// log says the goal is met as ClearAreaQuest asked it) and does the quest items itself before the quest's own steps.
// Departures from section 4.3's sketch, and why: the context carries no token (RunQuestAsync takes it beside the context);
// asynchronous since stage 64 (RunAsync, RunQuestAsync), as IActivity is;
// the context carries the steps' services through QuestServices (the ILegacyQuestSteps seam, the clock, the equipment)
// until the GameAgent of stage 59 is its Agent. Act 1's quests are on it since stage 54 (Quests.Act1).

/// <summary>What a quest's steps are taken with.</summary>
public sealed class QuestServices
{
    /// <summary>Steps taken through <paramref name="bot"/>, waiting on <paramref name="clock"/>; quest weapons worn through <paramref name="equipment"/>.</summary>
    public QuestServices(ILegacyQuestSteps bot, IGameClock clock, EquipmentService? equipment = null, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(bot);
        ArgumentNullException.ThrowIfNull(clock);
        (Bot, Clock, Equipment) = (bot, clock, equipment);
        Logger = logger ?? NullLogger.Instance;
    }

    /// <summary>The steps not yet in the library (the travel, the walk, the clicks, the fights...).</summary>
    public ILegacyQuestSteps Bot { get; }

    /// <summary>The one wait.</summary>
    public IGameClock Clock { get; }

    /// <summary>Quest weapons worn for a moment; null when the quests need none.</summary>
    public EquipmentService? Equipment { get; }

    /// <summary>Where the quests' lines go.</summary>
    public ILogger Logger { get; }
}

/// <summary>A quest's run: the quest, the activity's context and the steps.</summary>
public sealed class QuestContext
{
    private readonly QuestServices _services;

    internal QuestContext(QuestActivity activity, ActivityContext context, QuestServices services) =>
        (Activity, Context, _services) = (activity, context, services);

    /// <summary>The quest being run.</summary>
    public QuestActivity Activity { get; }

    /// <summary>The goal runner's context (the reporter).</summary>
    public ActivityContext Context { get; }

    /// <summary>The quest's id.</summary>
    public QuestId Quest => Activity.Quest;

    /// <summary>The steps not yet in the library, for what the shapes of <see cref="Steps"/> do not cover.</summary>
    public ILegacyQuestSteps Bot => _services.Bot;

    /// <summary>A new chain of steps, run in order by <see cref="QuestSteps.RunAsync"/>; its lines start with the quest's log name.</summary>
    public QuestSteps Steps => new(_services, Activity.LogName);

    /// <summary>What the quest log says of the quest now.</summary>
    public QuestStatus Status => _services.Bot.QuestState(Quest);

    /// <summary>Writes <paramref name="line"/> to the log.</summary>
    public void Log(string line) => QuestSteps.Log(_services.Logger, line);
}

/// <summary>
/// A quest the goal runner can choose (template method): <see cref="RunAsync"/> keeps the quest's items, then runs
/// <see cref="RunQuestAsync"/>. A quest says which it is, its items and its steps; the rest has the old IQuest's defaults.
/// </summary>
public abstract class QuestActivity : IQuestActivity
{
    /// <summary>A quest whose steps are taken with <paramref name="services"/>.</summary>
    protected QuestActivity(QuestServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        Services = services;
    }

    /// <summary>What the steps are taken with.</summary>
    protected QuestServices Services { get; }

    /// <inheritdoc/>
    public abstract QuestId Quest { get; }

    /// <summary>The quest's name as the quest log shows it, for the panel.</summary>
    public virtual string Title => QuestTitles.Of(Quest);

    /// <summary>The quest's id, for the log's lines ("Trying Act1DenOfEvil again.").</summary>
    public virtual string LogName => Quest.ToString();

    /// <inheritdoc/>
    public virtual bool WaitsForGuideLevel => true;

    /// <inheritdoc/>
    public virtual IReadOnlyList<MonsterId> RewardGivers => [];

    /// <summary>The quest items it fetches or carries: picked up wherever they lie, never sold or dropped.</summary>
    protected virtual IReadOnlyList<ItemId> QuestItems => [];

    /// <inheritdoc/>
    public virtual int MinimumLevel(ActivityContext context) => 1;

    /// <inheritdoc/>
    public virtual Readiness Readiness(ActivityContext context) => Activities.Readiness.Ready;

    /// <summary>True once the quest log says the goal is met (only the reward, if any, is left).</summary>
    public virtual bool IsDone(ActivityContext context) => Services.Bot.QuestState(Quest).IsGoalMet();

    /// <summary>Keeps the quest's items, then runs its steps.</summary>
    public async Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        foreach (var item in QuestItems)
            Services.Bot.KeepQuestItem(item);
        await RunQuestAsync(new QuestContext(this, context, Services), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The quest's own steps. May throw an <see cref="AutomationInterruptedException"/>.</summary>
    protected abstract Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken);
}
