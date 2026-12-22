using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// Stage 37 of the architecture's migration: which town tasks a visit runs. At each recorded town moment (as recorded, with their
/// corpse lying in town, and out of town), each visit (full, quick, selling) runs the town tasks (the library's TownTasks,
/// their conditions asked of the replayed game) through a <see cref="TownRoutine"/>, the tasks' work not done: each
/// run returns what the mode says (nothing changing, or everything changing, which runs the follow-ups). The golden file
/// <c>TownVisits.txt</c> holds the steps in order, with the reason shown while each runs and why a skipped one was
/// skipped: a later stage that moves a task into a service (38, 39) or reorders the visit shows here.
/// </summary>
public sealed class TownVisitGoldenTests
{
    // The town's ends (stage 69, step 19: the library's TownVisitEnds), but the visit's close kept rather than made.
    private sealed class KeptTown(TownVisitEnds ends) : IVisitedTown
    {
        public bool InTown => ends.InTown;

        public bool CorpseInTown => ends.CorpseInTown;

        public Task EndVisitAsync(CancellationToken cancellationToken = default)
        {
            EndVisit();
            return Task.CompletedTask;
        }

        public void EndVisit()
        {
        }
    }

    // The bot's task, asked whether it runs; its work not done.
    private sealed class DryRun(ITownTask task, TownTaskResult result, IActivityReporter reporter, List<string> reasons) : ITownTask
    {
        public string Name => task.Name;

        public bool ShouldRun(TownContext context, out string reason) => task.ShouldRun(context, out reason);

        public Task<TownTaskResult> RunAsync(TownContext context, CancellationToken cancellationToken = default) => Task.FromResult(Run(context));

        public TownTaskResult Run(TownContext context)
        {
            reasons.Add(reporter.Reasons.Count > 0 ? reporter.Reasons[^1] : "");
            return result;
        }
    }

    [GoldenFact]
    public async Task The_same_tasks_run_on_the_same_visit()
    {
        var lines = new List<string>();
        foreach (var moment in GoldenMoments.All.Where(m => m.Kind == "town"))
        {
            var corpse = moment.Snapshot.Players.Where(p => p.IsMainPlayer)
                .Select(p => p with { IsMainPlayer = false, IsCorpse = true }).ToList();
            foreach (var variant in new[] { "as recorded", "their corpse in town", "out of town" })
            {
                foreach (var (profile, modes) in new[]
                         {
                             (TownVisitProfile.Full, new[] { TownTaskResult.Done, TownTaskResult.Changed }),
                             (TownVisitProfile.Quick, new[] { TownTaskResult.Done }),
                             (TownVisitProfile.Selling, new[] { TownTaskResult.Done }),
                         })
                {
                    foreach (var mode in modes)
                    {
                        var test = GoldenServices.At(moment);
                        if (variant == "their corpse in town")
                            test.Source.Players = [.. moment.Snapshot.Players, .. corpse];
                        if (variant == "out of town")
                            test.Source.Player = moment.Player with { Area = AreaId.BloodMoor };
                        var bot = test;
                        var reporter = new ActivityReporter();
                        var reasons = new List<string>();
                        var tasks = bot.Get<TownTasks>().All.Select(t => new DryRun(t, mode, reporter, reasons));
                        TownContext visit;
                        using (bot.Get<TownTasks>().Begin(bot.Get<GameUi>()))
                            visit = await new TownRoutine(tasks, new KeptTown(bot.Get<TownVisitEnds>()), reporter).RunAsync(profile);
                        var steps = new List<string>();
                        var ran = 0;
                        foreach (var step in visit.Ran)
                        {
                            var then = step.Depth > 0 ? "then " : "";
                            if (step.Result == TownTaskResult.Skipped)
                            {
                                steps.Add($"{then}not {step.Task} ({step.Reason})");
                                continue;
                            }

                            var because = reasons[ran++];
                            steps.Add($"{then}{step.Task}{(because.Length > 0 ? $" [{because}]" : "")}");
                        }

                        var made = visit.Profile == profile ? "" : $" (made {visit.Profile.Name})";
                        lines.Add($"{moment}, {variant}, the {profile.Name} visit{made}, {(mode == TownTaskResult.Changed ? "everything changing" : "nothing changing")}: "
                                  + (steps.Count == 0 ? "nothing" : string.Join("; ", steps)));
                    }
                }
            }
        }

        GoldenFile.Verify("TownVisits", lines);
    }

    // Stage 69 (step 18): the tasks are the library's; step 19: so are the chores, which a visit gives its panels.
    [GoldenFact]
    public void A_visit_has_panels_of_its_own_while_it_lasts()
    {
        var bot = GoldenServices.At(GoldenMoments.All.First(m => m.Kind == "town"));
        var tasks = bot.Get<TownTasks>();
        Assert.Throws<InvalidOperationException>(() => tasks.Current);
        using (tasks.Begin(bot.Get<GameUi>()))
        {
            var first = tasks.Current;
            Assert.Same(bot.Get<GameUi>(), first.Ui);
            var other = bot.Get<Func<GameUi>>()();
            using (tasks.Begin(other))
            {
                Assert.Same(other, tasks.Current.Ui);
                Assert.NotSame(first, tasks.Current);
            }

            Assert.Same(first, tasks.Current);
        }

        Assert.Throws<InvalidOperationException>(() => tasks.Current);
        Assert.Same(tasks.Routine.State, bot.Get<MercenaryService>().State);
    }
}
