using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Farming;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// Golden tests of the SampleBot's goal (<c>SampleBotServices</c>): its quests in order, with the gold farming and the
/// Countess runs where it places them, and the one it picks next over the recorded moments and quest states.
/// </summary>
public sealed class QuestRunnerGoldenTests
{
    // Every quest done up to (not including) the first of each act, then each of its quests in turn: the statuses the order is asked at.
    private static IEnumerable<(string Name, IReadOnlyDictionary<QuestId, QuestStatus> Quests)> QuestStates()
    {
        var all = Enum.GetValues<QuestId>().Where(q => q <= QuestId.Act5EveOfDestruction).ToList();
        foreach (var upTo in all.Append((QuestId)(-1)))
        {
            var done = upTo == (QuestId)(-1) ? all : all.Where(q => q < upTo).ToList();
            yield return ($"done before {(upTo == (QuestId)(-1) ? "none (all done)" : upTo.ToString())}",
                all.ToDictionary(q => q, q => done.Contains(q) ? QuestStatus.UpdateQuestLogCompleted | QuestStatus.RewardGranted : QuestStatus.None));
        }
    }

    /// <summary>
    /// The quest runner is made before a game is entered (GoalHost resolves it before the game's scope is opened), and since
    /// stage 69, step 16, the quests' services hold the roles the acts' quests ask from then on, not at each call: making
    /// them reads nothing of the game and sends it no input.
    /// </summary>
    [GoldenFact]
    public void QuestRunner_is_made_without_a_read_of_the_game()
    {
        var test = GoldenServices.At(GoldenMoments.All.First(m => m.Kind == "town"));
        test.Source.Reads.Clear();

        _ = test.Get<GameAgent>();
        _ = test.Get<QuestRunner>();

        Assert.Empty(test.Source.Reads);
        Assert.Empty(test.Input.Sent);
    }

    /// <summary>
    /// <c>QuestRunner.Next</c>: the quests in their order, the next one at each recorded town moment, and at a recorded
    /// moment with the quests done up to each quest of the game in turn.
    /// </summary>
    [GoldenFact]
    public void QuestRunner_next()
    {
        // (Stage 69: the list as the goal runner's activities, by what it reads of each: the quest it counts by (an IQuestActivity's,
        // else its log name), the title, the level, the reward givers and whether it waits for the guide's level.)
        var context = new ActivityContext(new ActivityReporter());
        var lines = GoldenServices.At(GoldenMoments.All.First(m => m.Kind == "town")).Get<QuestRunner>().Activities
            .Select((a, i) => $"{i}: {(a is IQuestActivity q ? q.Quest.ToString() : a.LogName)}, \"{a.Title}\", from level {a.MinimumLevel(context)}, "
                              + $"givers [{string.Join(", ", a.RewardGivers)}]{(a is IQuestActivity { WaitsForGuideLevel: true } ? "" : ", not waiting for the guide's level")}")
            .ToList();
        // The Countess runs keep when they are due next and their target (worked out again every 5 minutes): each question
        // starts from a quest list as a new run has it, the runs due or waiting for their next round. (Stage 69: their
        // state is the bot's, one a run. Step 20: the run is the library's QuestRunner, the bot's Quests.)
        string Next(GoldenServices test, bool countessWaiting)
        {
            // (Stage 52: the runs' state is the library BossRun's BossRunState.)
            var runner = test.Get<QuestRunner>();
            test.Get<BossRunState>().TargetAt = DateTimeOffset.MinValue;
            test.Get<BossRunState>().Target = null;
            test.Get<BossRunState>().NextRound = countessWaiting ? DateTimeOffset.MaxValue : DateTimeOffset.MinValue;
            return runner.Next()?.Title ?? "none";
        }

        foreach (var moment in GoldenMoments.All.Where(m => m.Kind == "town"))
            lines.Add($"{moment}: next {Next(GoldenServices.At(moment), false)}; with the Countess runs waiting {Next(GoldenServices.At(moment), true)}");

        var town = GoldenMoments.All.First(m => m.Kind == "town");
        foreach (var (name, quests) in QuestStates())
        {
            var test = GoldenServices.At(town);
            test.Source.Quests = quests;
            var due = Next(test, false);
            lines.Add($"{town}, {name}: next {due}; with the Countess runs waiting {Next(test, true)}");
        }

        GoldenFile.Verify("QuestRunner", lines);
    }

    /// <summary>
    /// Stage 51: the goal runner's selector (<c>PriorityActivitySelector</c> over the quests as activities, the gold farming
    /// answering the funds requests it reads) picks, at each recorded town moment and over the quest-state sequence (the
    /// quests of the game done one after another), the quest <c>QuestRunner.Next</c> picks (the first not done, asked twice
    /// over), with the Countess runs due and waiting; the reason names it. (Stage 69: both over the library's catalogue; the
    /// picks themselves are the QuestRunner golden file's.)
    /// </summary>
    [GoldenFact]
    public void GoalRunner_picks_in_QuestRunner_order()
    {
        QuestRunner Runner(GoldenServices test, bool countessWaiting)
        {
            var runner = test.Get<QuestRunner>();
            test.Get<BossRunState>().TargetAt = DateTimeOffset.MinValue;
            test.Get<BossRunState>().Target = null;
            test.Get<BossRunState>().NextRound = countessWaiting ? DateTimeOffset.MaxValue : DateTimeOffset.MinValue;
            return runner;
        }

        string Next(GoldenServices test, bool countessWaiting) => Runner(test, countessWaiting).Next()?.Title ?? "none";

        string Now(GoldenServices test, bool countessWaiting)
        {
            var runner = Runner(test, countessWaiting);
            var context = new ActivityContext(new ActivityReporter());
            var choice = new PriorityActivitySelector(test.Get<FundsRequests>()).Next(runner.Activities, context);
            if (choice is not null)
                Assert.Equal($"the next quest not done: {choice.Activity.Title}", choice.Reason);
            return choice?.Activity.Title ?? "none";
        }

        var asked = 0;
        foreach (var moment in GoldenMoments.All.Where(m => m.Kind == "town"))
        {
            foreach (var waiting in new[] { false, true })
            {
                Assert.Equal(Next(GoldenServices.At(moment), waiting), Now(GoldenServices.At(moment), waiting));
                asked++;
            }
        }

        var town = GoldenMoments.All.First(m => m.Kind == "town");
        var picked = new List<string>();
        foreach (var (name, quests) in QuestStates())
        {
            foreach (var waiting in new[] { false, true })
            {
                var before = GoldenServices.At(town);
                before.Source.Quests = quests;
                var now = GoldenServices.At(town);
                now.Source.Quests = quests;
                var expected = Next(before, waiting);
                Assert.Equal(expected, Now(now, waiting));
                if (!waiting)
                    picked.Add($"{name}: {expected}");
                asked++;
            }
        }

        Assert.True(asked > 2, "no recorded moment");
        // The sequence moves on through the game (each quest done takes the pick past it), as before.
        Assert.True(picked.Distinct().Count() > 10, string.Join(" / ", picked));
    }
}
