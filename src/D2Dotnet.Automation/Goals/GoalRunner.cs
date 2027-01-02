using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Goals;

// Stage 51 of the architecture's migration (.claude/rules/roles-and-registration.md): the SampleBot's QuestRunner.Run loop and NextAlive (Quests.cs),
// moved verbatim. The pick is the selector's (QuestRunner.Next), the catch ladder the interrupt handlers' (in its order),
// the reasons go to the reporter. What the loop did round each try (the first look at the game,
// the town chores, the levelling, the proofs, the ways out) was the ILegacyGoalRunner seam's, and is the
// IActivityPreparation's since stage 69's step 20; the end of a difficulty (the rewards, Tyrael's portal, the next
// difficulty) is the QuestRunner's, which calls this once a difficulty.
// Stage 64: asynchronous (RunAsync): the preparation's steps, the activity, the handlers and the come-back awaited in the same
// order, the token handed to each.

/// <summary>
/// Runs a goal: asks it for its activities, picks the next through the selector with a reason, runs it, and hands an
/// interrupt to the first handler that claims it; until no activity is left.
/// </summary>
public sealed partial class GoalRunner
{
    private readonly IActivitySelector _selector;
    private readonly IReadOnlyList<IInterruptHandler> _handlers;
    private readonly UnexpectedErrorHandler _unexpected;
    private readonly IRequiredLevelPolicy _levels;
    private readonly IActivityReporter _reporter;
    private readonly IActivityPreparation _preparation;
    private readonly ILogger _logger;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private StepScope? _steps;

    /// <summary>A runner picking with <paramref name="selector"/> and handling interrupts with <paramref name="handlers"/>, in order.</summary>
    /// <param name="selector">Picks the next activity.</param>
    /// <param name="handlers">The interrupt handlers, the first that claims an interrupt handles it (see <see cref="DefaultHandlers"/>).</param>
    /// <param name="unexpected">What an error that is no interrupt gets.</param>
    /// <param name="levels">The level an activity needs.</param>
    /// <param name="reporter">Where the reasons go.</param>
    /// <param name="preparation">What comes before each try, its proofs and the ways out of it.</param>
    /// <param name="logger">The log lines.</param>
    public GoalRunner(IActivitySelector selector, IReadOnlyList<IInterruptHandler> handlers, UnexpectedErrorHandler unexpected,
        IRequiredLevelPolicy levels, IActivityReporter reporter, IActivityPreparation preparation, ILogger<GoalRunner>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(handlers);
        ArgumentNullException.ThrowIfNull(unexpected);
        ArgumentNullException.ThrowIfNull(levels);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(preparation);
        (_selector, _handlers, _unexpected, _levels, _reporter, _preparation) = (selector, handlers, unexpected, levels, reporter, preparation);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>
    /// The handlers in QuestRunner.Run's order: low life or too dangerous, an errand in town, a death, stuck, a stop.
    /// </summary>
    public static IReadOnlyList<IInterruptHandler> DefaultHandlers(IActivityPreparation preparation, IRequiredLevelPolicy levels,
        ILogger<NeedTownInterruptHandler>? needTownLogger = null, ILogger<StuckInterruptHandler>? stuckLogger = null,
        Town.PortalTracker? portal = null, DrainersInTheWay? drainers = null) =>
    [
        new DangerInterruptHandler(preparation, levels),
        new NeedTownInterruptHandler(preparation, levels, needTownLogger) { Portal = portal, Drainers = drainers },
        new DiedInterruptHandler(levels),
        new StuckInterruptHandler(preparation, stuckLogger),
        new StoppedInterruptHandler(),
    ];

    /// <summary>The next activity of <paramref name="goal"/>, with its reason, or null when none is left.</summary>
    public ActivityChoice? Next(IGoal goal, ActivityContext context)
    {
        ArgumentNullException.ThrowIfNull(goal);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var candidates = goal.Candidates(context).ToList();
        var listed = watch.ElapsedMilliseconds;
        var handed = HandedOver(candidates, context);
        var (asked, picked) = (watch.ElapsedMilliseconds, 0L);
        var choice = handed;
        if (handed is null && _selector.Next(candidates, context) is { } next)
        {
            picked = watch.ElapsedMilliseconds;
            choice = BeforeLevelling(next, candidates, context);
        }

        _choiceParts = (listed, asked - listed, picked > 0 ? picked - asked : 0, picked > 0 ? watch.ElapsedMilliseconds - picked : 0);
        return choice;
    }

    // How long the parts of the last choice took, in milliseconds: for the line that tells of a slow one.
    private (long Listing, long HandedOver, long Picking, long GivingWay) _choiceParts;

    // What is handed over right here comes before all else.
    private static ActivityChoice? HandedOver(IReadOnlyList<IActivity> candidates, ActivityContext context) =>
        candidates.OfType<Quests.QuestActivity>().FirstOrDefault(q => q.OnlyHandsOver && !q.IsDone(context) && q.Readiness(context).IsReady) is { } quest
            ? new ActivityChoice(quest, "all that is left of it is handed over in this town")
            : null;

    // Driven out of one so often, another open quest of the act is tried first.
    private const int TurnsToAnother = 2;

    // Whether it was asked for after all the others: nothing gives way to it.
    // (Diablo, driven out of twice, gave way to the Hellforge the bot was started with as the last; run4492 04:20:14, 30 December 2026.)
    private bool ComesLast(IActivity activity) => (_selector as PriorityActivitySelector)?.Last?.Invoke(activity) == true;

    private int DrivenOut(IActivity activity) => (_levels as ICountsTries)?.DrivenOut(activity) ?? 0;

    // One the character was driven out of twice, or that asks for more levels than they have, comes after the others of its act that need nothing of it: they give
    // the same experience and get the game on.
    // (Kessra at the Staff of Kings, the Maggot Lair full of what no trap hurts, a mercenary lost at each try, with the Tainted Sun untouched: run4425-4435, 29 December 2026.)
    private ActivityChoice BeforeLevelling(ActivityChoice next, IReadOnlyList<IActivity> candidates, ActivityContext context)
    {
        if (next.Activity is not Quests.QuestActivity { IsErrand: false } hard)
            return next;
        var level = _preparation.Level();
        var (drivenOut, tooLow) = (DrivenOut(hard), level < _levels.RequiredLevel(hard, context));
        if (!tooLow && drivenOut < TurnsToAnother)
            return next;
        IActivity? other = candidates.OfType<Quests.QuestActivity>().FirstOrDefault(q => !ReferenceEquals(q, hard) && !ComesLast(q) && q.NeedsNoOther && q.Quest.Act() == hard.Quest.Act()
            && !q.IsDone(context) && q.Readiness(context).IsReady && level >= _levels.RequiredLevel(q, context)
            && (tooLow || DrivenOut(q) < drivenOut)) ?? (tooLow && !Quests.QuestCatalog.IsRequired(hard.Quest) ? GoingOn(hard, level, candidates, context) : null);
        if (other is null)
            return next;
        var why = $"{hard.Title} proved too hard at level {level}; {other.Title} {(other is Quests.QuestActivity { NeedsNoOther: true } ? "needs nothing of it" : "is on the way on, which does not wait for it")}";
        if (_saidBefore != why)
            Log(_logger, $"{_saidBefore = why}: that first.");
        return new ActivityChoice(other, why);
    }

    // What the game goes on with past a side quest that asks for more levels than the character has: the first thing after it in the goal's order that is due at their level, up to the
    // first quest the way on cannot do without that is not. The side quest is the first choice again at the level it asks for, and levelled for once nothing else is left.
    // (Hell's Forge asked for level 76 after six flights from its guards, Diablo and Act 5 untried, whose monsters give more than any hunt for a level: run4479 01:33:24,
    // 30 December 2026.)
    private IActivity? GoingOn(IActivity side, int level, IReadOnlyList<IActivity> candidates, ActivityContext context)
    {
        foreach (var on in candidates.SkipWhile(a => !ReferenceEquals(a, side)).Skip(1).Where(a => !a.IsDone(context)))
        {
            var readiness = on.Readiness(context);
            if (readiness.IsReady && !ComesLast(on) && level >= _levels.RequiredLevel(on, context))
                return on;
            if (on is Quests.QuestActivity { IsErrand: false } quest && Quests.QuestCatalog.IsRequired(quest.Quest) && readiness.Kind != ReadinessKind.PutOff)
                return null;
        }

        return null;
    }

    private string? _saidBefore;

    // The quests of the goal before the one chosen that were passed over, and why: done, or not ready and the reason (17
    // December 2026: Duriel killed but Tyrael not talked to, the Seven Tombs were passed over for Meshif's way east, which
    // will not sail before, and nothing said why).
    private static string PassedOver(IGoal goal, ActivityContext context, IActivity chosen)
    {
        var passed = new List<string>();
        foreach (var candidate in goal.Candidates(context))
        {
            if (ReferenceEquals(candidate, chosen))
                break;
            if (candidate is not IQuestActivity { IsErrand: false })
                continue;
            if (candidate.IsDone(context))
                passed.Add($"{candidate.Title} (done)");
            else if (candidate.Readiness(context) is { IsReady: false } readiness)
                passed.Add($"{candidate.Title} ({readiness.Kind}: {readiness.Reason})");
        }

        // (Only those of the act the character is in, the last few: the earlier acts' are done.)
        return passed.Count == 0 ? "" : $"; passed over: {string.Join(", ", passed.TakeLast(4))}";
    }

    // The next quest, with the character alive: dead when it is looked for (a run stopped in a fight), back to life
    // first (the quest checks read the player). Any other interrupt while choosing is handled as during an activity
    // (the one tried last, or the choosing itself): the checks read them, and a read beats the survival guard. (A start
    // among 19 monsters in the River of Flame threw "to town to heal" out of the choice, unhandled: the bot ended and
    // started again in the same place, 90 times in half an hour, 18 December 2026.)
    private async Task<ActivityChoice?> NextAliveAsync(IGoal goal, ActivityContext context, IActivity? last, GoalRunState state,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            CharacterDiedException? died = null;
            try
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var next = Next(goal, context);
                if (watch.ElapsedMilliseconds > SlowChoice)
                    Log(_logger, $"Slow: choosing the next activity took {watch.ElapsedMilliseconds} ms: listing {_choiceParts.Listing} ms, what is handed over here {_choiceParts.HandedOver} ms, picking {_choiceParts.Picking} ms, whether it gives way to another {_choiceParts.GivingWay} ms; {(_selector is PriorityActivitySelector priority
                        ? $"its {priority.Checks.Count} checks {priority.Checks.Sum(c => c.Milliseconds)} ms, the slowest: {string.Join(", ", priority.Checks.GroupBy(c => c.Title).Select(g => (Title: g.Key, Ms: g.Sum(c => c.Milliseconds))).OrderByDescending(c => c.Ms).Take(4).Select(c => $"{c.Title} {c.Ms} ms"))}"
                        : SlowestChecks(goal, context))}."); // (the default selector times its own: asked all over again, they took another 130 ms)
                return next;
            }
            catch (CharacterDiedException death) when (attempt < 3)
            {
                died = death;
            }
            catch (AutomationInterruptedException interrupt) when (attempt < 3 && _handlers.FirstOrDefault(h => h.CanHandle(interrupt)) is { } handler)
            {
                var resolution = await handler.HandleAsync(interrupt, new InterruptContext(last ?? ChoosingActivity.Instance, context, state), cancellationToken)
                    .ConfigureAwait(false);
                if (resolution.Kind == InterruptResolutionKind.Stop)
                    throw;
                died = resolution.Died;
            }

            if (died is null)
                continue;
            try
            {
                await _preparation.RespawnAsync(died, cancellationToken).ConfigureAwait(false);
            }
            catch (CharacterDiedException)
            {
            }
        }
    }

    // Choosing the next activity stood them still for 1.2 to 3 s between activities (run3818, 21 December 2026: "No heartbeat
    // for 2.3 s in Step \"starting\"" after the Guardian was met, and after Alkor's reward): more than 200 ms is a delay to cut.
    private const int SlowChoice = 200;

    // The candidates' checks timed one by one, the slowest three, to find what makes the choice slow (asked only when it was).
    private static string SlowestChecks(IGoal goal, ActivityContext context)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var candidates = goal.Candidates(context).ToList();
        var listing = watch.ElapsedMilliseconds;
        var timed = new List<(string Title, long Done, long Ready)>();
        foreach (var candidate in candidates)
        {
            watch.Restart();
            var done = candidate.IsDone(context);
            var doneMs = watch.ElapsedMilliseconds;
            watch.Restart();
            if (!done)
                _ = candidate.Readiness(context);
            timed.Add((candidate.Title, doneMs, watch.ElapsedMilliseconds));
        }

        return $"listing {candidates.Count} candidates {listing} ms, the checks {timed.Sum(t => t.Done + t.Ready)} ms, the slowest: "
               + string.Join(", ", timed.OrderByDescending(t => t.Done + t.Ready).Take(3).Select(t => $"{t.Title} (done {t.Done} ms, ready {t.Ready} ms)"));
    }

    // What an interrupt while choosing counts against when no activity was tried yet.
    private sealed class ChoosingActivity : IActivity
    {
        public static readonly ChoosingActivity Instance = new();

        public string Title => "choosing what to do next";

        public string LogName => "ChoosingNext";

        public IReadOnlyList<MonsterId> RewardGivers => [];

        public bool IsDone(ActivityContext context) => false;

        public Readiness Readiness(ActivityContext context) => Activities.Readiness.Ready;

        public int MinimumLevel(ActivityContext context) => 1;

        public Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    /// <summary>Runs <paramref name="goal"/>'s activities until none is left. A stop (and a fifth error in ten minutes) goes on.</summary>
    public async Task RunAsync(IGoal goal, ActivityContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(goal);
        ArgumentNullException.ThrowIfNull(context);
        var tries = 0;
        var deaths = 0;
        CharacterDiedException? died = null;
        IActivity? last = null;
        var state = new GoalRunState();
        // The town chores just run for a quest they put another before (below): not run again for that one.
        var choresDone = false;
        // (From one activity's end to the next one's start, step by step: 1.1 and 1.5 s with no heartbeat went by there in the
        // field, 1.5 s of it beside Endugu's Soul Killers, and none of the parts timed so far said so; run3863 18:12:02,
        // run3865 18:35:55, 22 December 2026.)
        var between = System.Diagnostics.Stopwatch.StartNew();
        var laps = new List<(string Part, long Until)>();
        void FromHere()
        {
            laps.Clear();
            between.Restart();
        }

        while (await NextAliveAsync(goal, context, last, state, cancellationToken).ConfigureAwait(false) is { } choice)
        {
            var activity = choice.Activity;
            laps.Add(("choosing", between.ElapsedMilliseconds));
            // Levelling first only below an act boss's guide level (LevellingGuide); otherwise the quest is tried again and
            // again, leaving the game when it is too much; every try is experience. (A cap only against a quest the bot
            // cannot do at all.)
            tries = activity == last ? tries + 1 : 1;
            last = activity;
            if (tries > 300)
                throw new AutomationStoppedException($"{activity.LogName} is still not done after {tries - 1} tries.");
            var passedWatch = System.Diagnostics.Stopwatch.StartNew();
            var passedOver = PassedOver(goal, context, activity);
            if (passedWatch.ElapsedMilliseconds > SlowChoice)
                Log(_logger, $"Slow: naming the quests passed over took {passedWatch.ElapsedMilliseconds} ms.");
            Log(_logger, $"{activity.Title}: try {tries} since the bot started, at level {_preparation.ReadLevel()}{passedOver}.");
            // ("since the bot started": the count starts again with each start, the tries that ask for levels are the level
            // policy's, kept across starts: "try 1" read as a first try at Lam Esen's Tome after six, 17 December 2026.) // (a death shows in the try below)
            laps.Add(("naming what is passed over", between.ElapsedMilliseconds));
            _preparation.Trying(activity);
            laps.Add(("telling of it", between.ElapsedMilliseconds));

            try
            {
                await Steps.RunAsync(ct => _preparation.PrepareAsync(activity, choresDone, ct), cancellationToken: cancellationToken).ConfigureAwait(false);
                choresDone = false;
                laps.Add(("preparing", between.ElapsedMilliseconds));
                // The chores can put something first (gold farming for the mercenary's resurrection): that, not the quest
                // picked before them (run2254 at 02:30 and run2403 at 03:04: "Gold farming first: a mercenary", then
                // Khalim's Will all the same, and a death at the High Council). (Their round is not walked again for it:
                // run2449's second took 95 s, two more failed repairs among them.)
                // Nor one the game has counted while they ran, with nothing left after it to put first: Baal dead and the quest log some
                // seconds behind, a fourth try walked to an empty chamber (run3885 00:28:53-00:31, 23 December 2026).
                var first = Next(goal, context);
                if (first is null ? activity.IsDone(context) : first.Activity != activity)
                {
                    // (A gold hunt's chores buy no potion to speak of: they are done for another hunt only. The hunt's own visit made the gold full,
                    // and the character went to the Chaos Sanctuary with 24,126 gold and six Minor Mana Potions, home without mana 48 s in;
                    // run4002 13:17:05-13:18:20, 24 December 2026.)
                    choresDone = activity is not Farming.IFundsActivity || first?.Activity is Farming.IFundsActivity;
                    continue;
                }
                laps.Add(("choosing again", between.ElapsedMilliseconds));
                // An act boss only at the level the levelling guides reach it at (LevellingGuide): below it, levelling first.
                var wanted = _levels.RequiredLevel(activity, context);
                if (_preparation.Level() < wanted && activity is IDeferrableActivity deferrable)
                {
                    // (Levelling for what the game does without is time taken from what it needs: on with that.)
                    deferrable.PutOff($"level {_preparation.Level()} is below the {wanted} it asks for");
                    continue;
                }

                if (_preparation.Level() < wanted)
                {
                    // (Told in the log too: "Level 8: levelling to 10 in Tristram" stood there with no why, run3659 20:48:03.)
                    var why = ((_levels as IWaitReason)?.Why(activity) ?? $"level {_preparation.Level()} is below the {wanted} wanted for {activity.Title}") + ": levelling first";
                    Log(_logger, $"{activity.Title}: {why}.");
                    using (_reporter.Because(why))
                        await Steps.RunAsync(async ct =>
                        {
                            await Steps.MarkAsync($"levelling to {wanted}", ct).ConfigureAwait(false);
                            await _preparation.LevelUpAsync(wanted, ct).ConfigureAwait(false);
                        }, cancellationToken: cancellationToken).ConfigureAwait(false);
                    FromHere();
                    continue;
                }

                laps.Add(("the level it asks for", between.ElapsedMilliseconds));
                _preparation.Starting(activity);
                laps.Add(("starting it", between.ElapsedMilliseconds));
                // (The town's chores are work, not a delay: a visit has lines of its own.)
                if (between.ElapsedMilliseconds > SlowChoice && between.ElapsedMilliseconds < 10_000)
                    Log(_logger, $"Slow: from one activity to the next took {between.ElapsedMilliseconds} ms: {string.Join(", ", laps.Select((l, i) => $"{l.Part} {l.Until - (i == 0 ? 0 : laps[i - 1].Until)} ms"))}.");
                // (In a run of its own: each journey, walk, fight and talk it awaits shows under it, and marks in it.)
                using (_reporter.Because(choice.Reason))
                    await Steps.RunAsync(ct => activity.RunAsync(context, ct), cancellationToken: cancellationToken).ConfigureAwait(false);
                FromHere();
                state.StuckInRow = 0;
                if (activity.IsDone(context))
                    await _preparation.CompletedAsync(activity, cancellationToken).ConfigureAwait(false);
                laps.Add(("the last one's end", between.ElapsedMilliseconds));
            }
            catch (AutomationInterruptedException interrupt)
            {
                var interrupted = new InterruptContext(activity, context, state);
                // (An interrupt raised while one is handled, a death on the flight to town above all, is handed on in its turn:
                // it once ended the run from inside the handler, and every restart met them dead, run3564 21:55:24.)
                var resolution = await HandleAsync(interrupt, interrupted, cancellationToken).ConfigureAwait(false);
                if (resolution.Kind == InterruptResolutionKind.Stop)
                    throw;
                died = resolution.Died;
                FromHere();
            }
            // (Not the run's own cancellation, Ctrl+C: it was taken for a bug, with a picture and a new game begun.)
            catch (Exception unexpected) when (unexpected is not AutomationInterruptedException
                                               && !(unexpected is OperationCanceledException && cancellationToken.IsCancellationRequested))
            {
                var resolution = await _unexpected.HandleAsync(unexpected, new InterruptContext(activity, context, state), cancellationToken).ConfigureAwait(false);
                if (resolution.Kind == InterruptResolutionKind.Stop)
                    throw;
                died = resolution.Died;
                FromHere();
            }

            // Back to life in town and to the corpse; dying on the way there starts that again.
            while (died is { } death)
            {
                died = null;
                if (++deaths > 30)
                    throw new AutomationStoppedException("The character died 30 times; stopping.");
                try
                {
                    await _preparation.RespawnAsync(death, cancellationToken).ConfigureAwait(false);
                }
                catch (CharacterDiedException again)
                {
                    died = again;
                }
                catch (NavigationStuckException stuck)
                {
                    Log(_logger, $"{stuck.Message} (going for the corpse) Trying again later.");
                }
                catch (AutomationInterruptedException danger) when (danger is LowLifeException or TooDangerousException)
                {
                    // Hurt again after coming back: out of the game; the corpse waits in town (unless their life came back
                    // before Save and Exit).
                    await _preparation.LeaveForAsync(danger, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);

    // The first handler that claims it answers it; one raised while it does is handed on the same way (at most ten in a row),
    // so a handler's own flight that meets a death or a new danger is answered as any other.
    private async Task<InterruptResolution> HandleAsync(AutomationInterruptedException interrupt, InterruptContext interrupted, CancellationToken cancellationToken)
    {
        for (var raised = 0; ; raised++)
        {
            var handler = _handlers.FirstOrDefault(h => h.CanHandle(interrupt));
            if (handler is null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(interrupt);
            try
            {
                return await handler.HandleAsync(interrupt, interrupted, cancellationToken).ConfigureAwait(false);
            }
            catch (AutomationInterruptedException next) when (raised < 10)
            {
                interrupt = next;
            }
        }
    }
}
