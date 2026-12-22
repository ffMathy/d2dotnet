using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Quests;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Goals;

// Stage 69 (step 20) of the architecture's migration: the SampleBot's QuestRunner (Quests.cs), what was left of it: the run a
// difficulty at a time (RunAsync), the next quest (Next) and the list, moved verbatim with their comments. Its history:
// stage 51 moved the loop of Run and NextAlive to the GoalRunner, the catch ladder to its interrupt handlers and Next to the
// PriorityActivitySelector; stage 52 the level wanted to the EscalatingLevelPolicy and the levelling to the
// LevellingActivity; stage 69 the quest list to the QuestCatalog and Goals.CompleteDifficulty with what is placed beside it
// (the gold farming first, the Countess runs after Akara's respec), and, at this step, what the loop did round each try to
// the ActivityPreparation. What it is made of (the farm runs, the levelling, the handlers) is the composition's.

/// <summary>Runs the registered goal: the quests in the order the bot does them, the first one that is not done first.</summary>
public sealed partial class QuestRunner
{
    private readonly GoalRunner _runner;
    private readonly IGoal _goal;
    private readonly IActivityPreparation _preparation;
    private readonly ActivityContext _context;
    private readonly ILogger _logger;

    /// <summary>A run of <paramref name="goal"/>.</summary>
    /// <param name="runner">Runs the goal's activities, with its interrupt handlers.</param>
    /// <param name="goal">What the character is after; with <see cref="Goals.CompleteEachDifficulty"/>, each difficulty in turn.</param>
    /// <param name="catalog">The quests, and the way on to the next difficulty.</param>
    /// <param name="activities">Every activity of the goal, in its order (the catalogue's with what is placed beside them).</param>
    /// <param name="preparation">What comes before each try: begun anew each difficulty; the last rewards collected.</param>
    /// <param name="context">The activities' context (the reporter).</param>
    /// <param name="logger">The log lines.</param>
    public QuestRunner(GoalRunner runner, IGoal goal, QuestCatalog catalog, IReadOnlyList<IActivity> activities,
        IActivityPreparation preparation, ActivityContext context, ILogger<QuestRunner>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(goal);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(activities);
        ArgumentNullException.ThrowIfNull(preparation);
        ArgumentNullException.ThrowIfNull(context);
        (_runner, _goal, Catalog, Activities, _preparation, _context) = (runner, goal, catalog, activities, preparation, context);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>
    /// Every quest the bot knows, in its order, as the goal runner's activities: the library's catalogue (Act 1 to 5, the
    /// rewards, the waypoints and the way on to the next act among them) with the gold farming first and the Countess runs
    /// right after Akara's respec.
    /// </summary>
    public IReadOnlyList<IActivity> Activities { get; }

    /// <summary>The library's catalogue of the quests (shared with the <see cref="GameAgent"/>).</summary>
    public QuestCatalog Catalog { get; }

    /// <summary>The first quest that is not done, or null when every quest the bot knows is.</summary>
    public IActivity? Next() => _runner.Next(_goal, _context)?.Activity;

    /// <summary>
    /// The quest an activity counts by (an <see cref="IQuestActivity"/>'s that is the quest, or a part of it), else its log
    /// name (an errand's, "Act4Waypoints"): for the log, the pictures and --plan.
    /// </summary>
    public static string IdOf(IActivity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        return activity is IQuestActivity { IsErrand: false } quest ? quest.Quest.ToString() : activity.LogName;
    }

    /// <summary>
    /// Runs the goal until nothing is left to do for it, and collects the rewards. Only a
    /// <see cref="Goals.CompleteEachDifficulty"/> goes on from there, to the next difficulty, until Hell's quests are done.
    /// A stop goes on.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        _preparation.BeginRun();
        await _runner.RunAsync(_goal, _context, cancellationToken: cancellationToken).ConfigureAwait(false);

        await _preparation.CollectRewardsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        // (A goal of the host's own ends here: CompleteAct's was followed by a Nightmare game.)
        if (_goal is not CompleteGameGoal { Next: { } next })
        {
            Log(_logger, $"Nothing is left to do for the goal: {_goal.Name}.");
            return;
        }

        Log(_logger, $"Every quest the bot knows is done ({string.Join(", ", Activities.Select(IdOf))}).");

        // The difficulty's end: Tyrael and their red portal, then the next difficulty (Normal, Nightmare, Hell), from its
        // first quest. (Stage 58: the library's Quests.Act5.NextDifficulty, moved verbatim; Hell's end returns. Stage 69:
        // the catalogue's.)
        if (!await next.AdvanceAsync(cancellationToken).ConfigureAwait(false))
            return;
        await RunAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
