using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;

namespace D2Dotnet.Automation.Tests.Steps;

/// <summary>Steps with awaited checkpoints (.claude/rules/flow-and-interrupts.md): told, broken off, between steps, offered.</summary>
public sealed class StepScopeTests
{
    [Fact]
    public async Task A_step_returns_its_value_and_every_checkpoint_is_told()
    {
        var told = new List<string>();
        var scope = new StepScope(new Reporter(told));
        var run = await scope.RunForAsync(async ct =>
        {
            await scope.MarkAsync("walking to the chest", ct);
            await scope.MarkAsync("opening the chest", ct);
            return 42;
        });
        Assert.True(run.Result.Done);
        Assert.Equal(2, run.Result.Marks);
        Assert.Equal(42, run.Value);
        Assert.Equal(["walking to the chest", "opening the chest"], told);
    }

    [Fact]
    public async Task A_break_off_at_a_checkpoint_deep_in_a_nested_run_ends_the_run_that_asked_it()
    {
        var scope = new StepScope();
        var stop = false;
        var cleaned = false;
        var after = false;
        var run = await scope.RunAsync(async ct =>
        {
            // A run inside, with no break-off of its own: the outer one's is asked at its checkpoints.
            await scope.RunAsync(async inner =>
            {
                try
                {
                    await scope.MarkAsync("walking", inner);
                    stop = true;
                    await scope.MarkAsync("still walking", inner);
                    after = true;
                }
                finally
                {
                    cleaned = true;
                }
            }, cancellationToken: ct);
            after = true;
        }, () => stop ? "a danger near" : null);
        Assert.True(run.BrokenOff);
        Assert.Equal("a danger near", run.Why);
        Assert.True(cleaned);
        Assert.False(after);
    }

    // (The walk of a gold hunt, whose end came with the sale of a trip to town for a Lance; run4188 22:09:12, 26 December 2026.)
    [Fact]
    public async Task What_is_run_whole_goes_to_its_end_and_the_run_round_it_ends_after_it()
    {
        var scope = new StepScope();
        var other = new StepScope();
        var enough = false;
        var steps = new List<string>();
        var run = await scope.RunAsync(async ct =>
        {
            await scope.MarkAsync("walking", ct);
            steps.Add(await other.WholeAsync(async trip =>
            {
                await other.MarkAsync("selling", trip);
                enough = true;
                await scope.RunAsync(async deeper => await scope.MarkAsync("back through the portal", deeper), cancellationToken: trip);
                // One of its own inside it still ends itself.
                var own = await scope.RunAsync(async deeper => await scope.MarkAsync("a pick-up", deeper), () => "a danger near", trip);
                return own.BrokenOff ? "back" : "lost";
            }, ct));
            await scope.MarkAsync("walking on", ct);
            steps.Add("walked on");
        }, () => enough ? "the gold is there" : null);

        Assert.Equal(["back"], steps);
        Assert.Equal("the gold is there", run.Why);
    }

    [Fact]
    public async Task A_scope_of_its_own_inside_a_run_marks_in_that_run()
    {
        var told = new List<string>();
        var run = new StepScope(new Reporter(told));
        var own = new StepScope();
        var stop = false;
        var after = false;
        var result = await run.RunAsync(async ct =>
        {
            await own.MarkAsync("fighting the boss", ct);
            stop = true;
            await own.MarkAsync("still fighting", ct);
            after = true;
        }, () => stop ? "their life falling" : null);

        Assert.True(result.BrokenOff);
        Assert.False(after);
        Assert.Equal(["fighting the boss"], told);
    }

    [Fact]
    public async Task A_run_of_the_scope_breaks_off_from_a_checkpoint_of_another_scope_inside_it()
    {
        var scope = new StepScope();
        var stop = false;
        var result = await scope.RunAsync(ct => Marks(scope, () => stop = true, ct), () => stop ? "a higher wish" : null);
        Assert.True(result.BrokenOff);
        Assert.Equal("a higher wish", result.Why);
    }

    private static async Task Marks(StepScope scope, Action wish, CancellationToken cancellationToken)
    {
        await scope.MarkAsync("walking", cancellationToken);
        wish();
        // A scope of its own inside the run: its checkpoint is the run's.
        await new StepScope().MarkAsync("a stride", cancellationToken);
        throw new InvalidOperationException("ran past the break-off");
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
