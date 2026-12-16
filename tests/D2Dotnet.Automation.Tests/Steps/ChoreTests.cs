using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Chores;

namespace D2Dotnet.Automation.Tests.Steps;

/// <summary>Chores as sequences (docs/architecture/supervisor.md 7.4): composed, run, broken off at a mark, cleaned up.</summary>
public sealed class ChoreTests
{
    [Fact]
    public async Task Composed_chores_run_in_order_and_every_mark_is_told()
    {
        var done = new List<string>();
        var told = new List<string>();
        var chore = Chores.Do("walking to the chest", _ => Add(done, "walk"))
            .Then(Chores.Each(["Ring", "Amulet"], item => Chores.Do($"picking up the {item}", _ => Add(done, item))));
        var result = await new ChoreRunner(new Reporter(told)).RunAsync(chore);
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
        async IAsyncEnumerable<ChoreMark> PickUp([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            try
            {
                yield return new ChoreMark("walking to the Ring");
                done.Add("walk");
                life = 50; // (struck on the way)
                yield return new ChoreMark("clicking the Ring");
                done.Add("click");
                await Task.CompletedTask;
            }
            finally
            {
                cleaned = true;
            }
        }

        var result = await new ChoreRunner().RunAsync(ct => PickUp(ct), () => life < 80 ? "her life fell" : null);
        Assert.True(result.BrokenOff);
        Assert.Equal("her life fell", result.Why);
        Assert.Equal(["walk"], done);
        Assert.True(cleaned);
    }

    [Fact]
    public async Task Until_stops_once_done_holds()
    {
        var picked = 0;
        var chore = Chores.Each(Enumerable.Range(0, 10), _ => Chores.Do("picking up gold", _ => { picked++; return Task.CompletedTask; }))
            .Until(() => picked >= 3);
        var result = await new ChoreRunner().RunAsync(chore);
        Assert.True(result.Done);
        Assert.Equal(3, picked);
    }

    private static Task Add(List<string> done, string what)
    {
        done.Add(what);
        return Task.CompletedTask;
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
