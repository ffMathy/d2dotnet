using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;

namespace D2Dotnet.Automation.Tests.Steps;

/// <summary>Steps with awaited checkpoints (docs/architecture/supervisor.md 7.5): told, broken off, between steps, offered.</summary>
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
        }, () => stop ? "her life falling" : null);

        Assert.True(result.BrokenOff);
        Assert.False(after);
        Assert.Equal(["fighting the boss"], told);
    }

    [Fact]
    public async Task A_routine_s_until_ends_the_awaited_steps_inside_it_at_their_next_checkpoint()
    {
        var scope = new StepScope();
        var arrived = false;
        var after = false;
        var next = false;
        var walk = Routines.Do("", async ct =>
        {
            await scope.MarkAsync("walking", ct);
            arrived = true;
            await scope.MarkAsync("still walking", ct);
            after = true;
        }).Until(() => arrived).Then(Routines.Do("", _ => { next = true; return Task.CompletedTask; }));

        var marks = await scope.RunAsync(ct => scope.PullAsync(walk, ct));

        Assert.True(marks.Done);
        Assert.False(after);
        Assert.True(next);
    }

    [Fact]
    public async Task What_runs_between_steps_runs_at_each_checkpoint_and_not_inside_itself()
    {
        var done = new List<string>();
        StepScope? scope = null;
        var potion = new Between(async (point, ct) =>
        {
            done.Add($"potion before {point.Next.Doing}");
            // Its own checkpoint does not drink again.
            await scope!.MarkAsync("drinking", ct);
        });
        scope = new StepScope(null, [potion]);
        await scope.RunAsync(async ct =>
        {
            await scope.MarkAsync(new Checkpoint("casting") { Kind = StepKind.Attack }, ct);
            done.Add("cast");
        });
        Assert.Equal(["potion before casting", "cast"], done);
    }

    [Fact]
    public async Task An_offered_step_runs_at_the_next_checkpoint_or_after_its_task()
    {
        var done = new List<string>();
        var scope = new StepScope();
        await scope.RunAsync(async ct =>
        {
            using (scope.Task("walking to the boss"))
            {
                scope.Offer("opening the chest", _ => Add(done, "chest"), Urgency.AfterTask);
                scope.Offer("picking up the Ring", _ => Add(done, "ring"));
                await scope.MarkAsync("a stride", ct);
                done.Add("stride");
                await scope.MarkAsync("another stride", ct);
                done.Add("another");
            }

            await scope.MarkAsync("fighting the boss", ct);
            done.Add("fight");
        });
        Assert.Equal(["ring", "stride", "another", "chest", "fight"], done);
    }

    [Fact]
    public async Task A_yielded_routine_run_in_the_scope_breaks_off_from_a_checkpoint_awaited_inside_it()
    {
        var scope = new StepScope();
        var runner = new RoutineRunner { Scope = scope };
        var stop = false;
        var result = await runner.RunAsync(ct => Marks(scope, () => stop = true, ct), () => stop ? "a higher wish" : null);
        Assert.True(result.BrokenOff);
        Assert.Equal("a higher wish", result.Why);
    }

    private static async IAsyncEnumerable<RoutineMark> Marks(StepScope scope, Action wish, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        yield return new RoutineMark("walking");
        wish();
        // A step of the new kind inside the old routine: its checkpoint is the run's.
        await scope.MarkAsync("a stride", cancellationToken);
        yield return new RoutineMark("never reached");
        throw new InvalidOperationException("ran past the break-off");
    }

    private static Task Add(List<string> done, string what)
    {
        done.Add(what);
        return Task.CompletedTask;
    }

    private sealed class Between(Func<StepPoint, CancellationToken, Task> at) : IBetweenSteps
    {
        public int Order => 0;

        public async ValueTask AtAsync(StepPoint point, CancellationToken cancellationToken) => await at(point, cancellationToken);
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
