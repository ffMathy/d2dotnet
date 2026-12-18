using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Quests;

namespace D2Dotnet.Automation.Goals;

// Stage 59 of the architecture's migration (.claude/rules/projects-and-layers.md): the goals a bot writer names. CompleteGame is the SampleBot's quest list as
// QuestRunner.Run ran it (the catalogue a difficulty at a time, then the next difficulty), CompleteDifficulty the same
// without the next difficulty, CompleteAct one act's part of the list, ReachLevel the levelling to a level, ObtainRuneword
// a runeword made with what helps it (the Countess runs for its runes) behind it. Departures from section 9's sketch, and
// why: the catalogue and what the bot adds are given to the goal (the activity context does not carry them: it is the
// reporter's still, stage 51); what is no quest is placed where the bot's list had it (PlacedActivity: the gold farming
// first, the Countess runs after Akara's respec), not all of it first, since the selector takes the first that is due; the
// respec, the rewards and the waypoints keep their places in the catalogue (see QuestCatalog).

/// <summary>
/// An activity a goal runs beside the catalogue's (the gold farming, the Countess runs), and where among them: first, or
/// right after the first catalogue activity <see cref="After"/> accepts (at the end when none does).
/// </summary>
/// <param name="Activity">The activity.</param>
/// <param name="After">The catalogue activity it comes right after; null for first of all.</param>
public sealed record PlacedActivity(IActivity Activity, Func<IActivity, bool>? After = null)
{
    /// <summary><paramref name="activity"/> before every quest (the gold farming while she is broke).</summary>
    public static PlacedActivity First(IActivity activity) => new(activity);

    /// <summary><paramref name="activity"/> right after the first catalogue activity <paramref name="after"/> accepts.</summary>
    public static PlacedActivity AfterActivity(IActivity activity, Func<IActivity, bool> after) => new(activity, after);

    /// <summary><paramref name="activities"/> with <paramref name="placed"/> put in their places, in order.</summary>
    public static IReadOnlyList<IActivity> Place(IReadOnlyList<IActivity> activities, IEnumerable<PlacedActivity>? placed)
    {
        ArgumentNullException.ThrowIfNull(activities);
        var extras = placed?.ToList() ?? [];
        var list = new List<IActivity>(extras.Where(p => p.After is null).Select(p => p.Activity));
        var after = extras.Where(p => p.After is not null).ToList();
        foreach (var activity in activities)
        {
            list.Add(activity);
            foreach (var extra in after.Where(p => p.After!(activity)).ToList())
            {
                list.Add(extra.Activity);
                after.Remove(extra);
            }
        }

        list.AddRange(after.Select(p => p.Activity));
        return list;
    }
}

/// <summary>The goals a bot is given: the whole game, a difficulty, an act, a level, a runeword.</summary>
public static class Goals
{
    /// <summary>
    /// Every quest of <paramref name="scope"/> on each difficulty up to <paramref name="upTo"/>: the catalogue's quests in
    /// order with <paramref name="extras"/> in their places, then the next difficulty once they are done.
    /// </summary>
    public static IGoal CompleteGame(Difficulty upTo, QuestScope scope, QuestCatalog catalog, IEnumerable<PlacedActivity>? extras = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return new CompleteGameGoal(upTo, scope, catalog, extras?.ToList() ?? []);
    }

    /// <summary>Every quest of <paramref name="scope"/> on the difficulty she plays, with <paramref name="extras"/> in their places.</summary>
    public static IGoal CompleteDifficulty(QuestScope scope, QuestCatalog catalog, IEnumerable<PlacedActivity>? extras = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return new CompleteGameGoal(null, scope, catalog, extras?.ToList() ?? []);
    }

    /// <summary>
    /// Every quest of <paramref name="scope"/> on the difficulty she plays, with <paramref name="extras"/> in their places,
    /// and then, run by a <see cref="QuestRunner"/>, the same on the next difficulty, until Hell's are done. The goal
    /// <c>AddD2Automation</c> registers when there is no other.
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="CompleteGame"/>, whose last candidate is the next difficulty, the run goes on when nothing more can be
    /// done on this one, its rewards collected and a new run begun on the next.
    /// </remarks>
    public static IGoal CompleteEachDifficulty(QuestScope scope, QuestCatalog catalog, IEnumerable<PlacedActivity>? extras = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return new CompleteGameGoal(null, scope, catalog, extras?.ToList() ?? [], onToNext: true);
    }

    /// <summary>
    /// Every quest of <paramref name="act"/> in <paramref name="scope"/>, in order (its rewards, its waypoints and the way on
    /// to the next act among them), with <paramref name="extras"/> in their places.
    /// </summary>
    public static IGoal CompleteAct(ActId act, QuestScope scope, QuestCatalog catalog, IEnumerable<PlacedActivity>? extras = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return new ActivitiesGoal($"Complete {(scope == QuestScope.AllQuests ? "every quest" : "the required quests")} of {ActName(act)}",
            PlacedActivity.Place(catalog.ForAct(act, scope), extras));
    }

    /// <summary>Her level up to <paramref name="level"/>, by the levelling of <paramref name="levelling"/>.</summary>
    public static IGoal ReachLevel(int level, LevellingActivity levelling)
    {
        ArgumentNullException.ThrowIfNull(levelling);
        ArgumentOutOfRangeException.ThrowIfLessThan(level, 1);
        var reach = new ReachLevelActivity(level, levelling);
        return new ActivitiesGoal(reach.Title, [reach]);
    }

    /// <summary>
    /// A runeword made by <paramref name="obtain"/>, with <paramref name="helpers"/> behind it (the Countess runs for the
    /// runes it misses, a base hunt): while it is not ready, the first of them that is due runs.
    /// </summary>
    public static IGoal ObtainRuneword(IActivity obtain, IEnumerable<IActivity>? helpers = null)
    {
        ArgumentNullException.ThrowIfNull(obtain);
        return new ActivitiesGoal(obtain.Title, [obtain, .. helpers ?? []], achieved: obtain);
    }

    /// <summary>
    /// <paramref name="activity"/> alone, until it is done or no longer ready: what a script runs through the goal runner
    /// to have the same interrupt handlers (<see cref="GameAgent.RunAsync(IActivity, CancellationToken)"/>).
    /// </summary>
    public static IGoal Only(IActivity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        return new ActivitiesGoal(activity.Title, [activity]);
    }

    /// <summary>An act as a player says it ("Act 2").</summary>
    internal static string ActName(ActId act) => $"Act {(int)act + 1}";
}

// Every quest of the scope on the difficulty she plays, the extras in their places; then the next difficulty, when there
// is one up to upTo (null: none, the difficulty alone). NextDifficulty's Readiness is Ready only when every quest of the
// scope is done (section 9: being last is not its guard).
internal sealed class CompleteGameGoal(Difficulty? upTo, QuestScope scope, QuestCatalog catalog, IReadOnlyList<PlacedActivity> extras, bool onToNext = false) : IGoal
{
    /// <summary>The way on to the next difficulty once the run has nothing left on this one; null when the goal ends there.</summary>
    public Quests.Act5.NextDifficulty? Next => onToNext ? catalog.NextDifficulty(scope) : null;

    public string Name => (scope == QuestScope.AllQuests ? "Complete every quest" : "Complete the required quests")
                          + (upTo is { } last ? $" up to {last}" : $" of {catalog.Difficulty}");

    public bool IsAchieved(ActivityContext context) =>
        (upTo is null || catalog.Difficulty >= upTo) && catalog.ForDifficulty(catalog.Difficulty, scope).All(q => q.IsDone(context));

    public IEnumerable<IActivity> Candidates(ActivityContext context)
    {
        foreach (var activity in PlacedActivity.Place(catalog.ForDifficulty(catalog.Difficulty, scope), extras))
            yield return activity;
        if (upTo is { } last && catalog.Difficulty < last)
            yield return catalog.NextDifficulty(scope);
    }
}

// A fixed list of activities, achieved when every one is done (or the one named is).
internal sealed class ActivitiesGoal(string name, IReadOnlyList<IActivity> activities, IActivity? achieved = null) : IGoal
{
    public string Name => name;

    public bool IsAchieved(ActivityContext context) =>
        achieved?.IsDone(context) ?? activities.All(a => a.IsDone(context));

    public IEnumerable<IActivity> Candidates(ActivityContext context) => activities;
}

// The levelling to a level as an activity of its own: done once she is at the level.
internal sealed class ReachLevelActivity(int level, LevellingActivity levelling) : IActivitySteps
{
    public string Title => $"Levelling to {level}";

    public string LogName => "Levelling";

    public IReadOnlyList<MonsterId> RewardGivers => [];

    public bool IsDone(ActivityContext context) => levelling.Reached(level);

    public Readiness Readiness(ActivityContext context) => Activities.Readiness.Ready;

    public int MinimumLevel(ActivityContext context) => 1;

    public Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default) => levelling.LevelUpAsync(level, cancellationToken);

    public Steps.Routines.Routine Run(ActivityContext context) => levelling.LevelUp(level);
}
