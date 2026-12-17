using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;

namespace D2Dotnet.Automation.Tests.Steps;

/// <summary>Routines as sequences (docs/architecture/supervisor.md 7.4): composed, run, broken off at a mark, cleaned up.</summary>
public sealed class RoutineTests
{
    [Fact]
    public async Task Composed_chores_run_in_order_and_every_mark_is_told()
    {
        var done = new List<string>();
        var told = new List<string>();
        var routine = Routines.Do("walking to the chest", _ => Add(done, "walk"))
            .Then(Routines.Each(["Ring", "Amulet"], item => Routines.Do($"picking up the {item}", _ => Add(done, item))));
        var result = await new RoutineRunner(new Reporter(told)).RunAsync(routine);
        Assert.True(result.Done);
        Assert.Equal(3, result.Marks);
        Assert.Equal(["walk", "Ring", "Amulet"], done);
        Assert.Equal(["walking to the chest", "picking up the Ring", "picking up the Amulet"], told);
    }

    [Fact]
    public async Task Broken_off_at_a_mark_the_rest_is_not_done_and_its_finally_runs()
    {
        var done = new List<string>();
        var cleaned = false;
        var life = 100;
        async IAsyncEnumerable<RoutineMark> PickUp([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            try
            {
                yield return new RoutineMark("walking to the Ring");
                done.Add("walk");
                life = 50; // (struck on the way)
                yield return new RoutineMark("clicking the Ring");
                done.Add("click");
                await Task.CompletedTask;
            }
            finally
            {
                cleaned = true;
            }
        }

        var result = await new RoutineRunner().RunAsync(ct => PickUp(ct), () => life < 80 ? "her life fell" : null);
        Assert.True(result.BrokenOff);
        Assert.Equal("her life fell", result.Why);
        Assert.Equal(["walk"], done);
        Assert.True(cleaned);
    }

    [Fact]
    public async Task Until_stops_once_done_holds()
    {
        var picked = 0;
        var routine = Routines.Each(Enumerable.Range(0, 10), _ => Routines.Do("picking up gold", _ => { picked++; return Task.CompletedTask; }))
            .Until(() => picked >= 3);
        var result = await new RoutineRunner().RunAsync(routine);
        Assert.True(result.Done);
        Assert.Equal(3, picked);
    }

    private static Task Add(List<string> done, string what)
    {
        done.Add(what);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task A_task_under_another_is_a_level_of_the_reasons_from_its_start_to_its_end()
    {
        // (The user, 17 December 2026: "a dynamic tree of tasks instead of the current why".)
        var reporter = new D2Dotnet.Automation.Diagnostics.ActivityReporter();
        var seen = new List<string>();
        Routine Look(string doing) => Routines.Do(doing, _ =>
        {
            seen.Add($"{string.Join(" > ", reporter.Reasons)} : {doing}");
            return Task.CompletedTask;
        });
        var trip = Routines.Under("levelling in the Pit", Look("on the way").Then(Routines.Under("clearing it", Look("a room").Then(Look("another")))))
            .Then(Look("spending points"));
        using (reporter.Because("the quest"))
        {
            var result = await new RoutineRunner(reporter).RunAsync(trip);
            Assert.True(result.Done);
            Assert.Equal(["the quest"], reporter.Reasons);
        }

        Assert.Equal(
        [
            "the quest > levelling in the Pit : on the way",
            "the quest > levelling in the Pit > clearing it : a room",
            "the quest > levelling in the Pit > clearing it : another",
            "the quest : spending points",
        ], seen);
    }

    [Fact]
    public async Task A_routine_broken_off_inside_a_task_leaves_no_level_open()
    {
        var reporter = new D2Dotnet.Automation.Diagnostics.ActivityReporter();
        var stop = false;
        var routine = Routines.Under("opening the chest", Routines.Do("the lid", _ =>
        {
            stop = true;
            return Task.CompletedTask;
        }).Then(Routines.Do("the drop", _ => Task.CompletedTask)));
        var result = await new RoutineRunner(reporter).RunAsync(routine, () => stop ? "her life fell" : null);
        Assert.True(result.BrokenOff);
        Assert.Empty(reporter.Reasons);
    }

    private sealed class Reporter(List<string> told) : D2Dotnet.Automation.Diagnostics.IActivityReporter
    {
        public string Step { get => told.LastOrDefault() ?? ""; set => told.Add(value); }
        public string Where { get; set; } = "";
        public IDisposable Because(string reason) => new Nothing();
        public IReadOnlyList<string> Reasons => [];
        public string Why => "";
        public DateTime LastLogAt { get; set; }
        public void Logged() { }
    }

    private sealed class Nothing : IDisposable
    {
        public void Dispose() { }
    }
}
