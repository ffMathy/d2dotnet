using System.Reflection;
using System.Text.RegularExpressions;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Goals;

namespace D2Dotnet.Automation.Tests.Architecture;

/// <summary>
/// Async all the way (stage 64 of docs/architecture.md): the activities, quests and goals are asynchronous, and the one
/// sync-over-async of stages 60 to 63 (<c>SyncBridge</c>) is gone: no type of that name, no call to it in the sources,
/// and the ban on blocking on a task (BannedSymbols.Waits.txt) no longer names an exception.
/// </summary>
public sealed class AsyncAllTheWayTests
{
    private static readonly string[] Projects =
        ["SampleBot", "D2Dotnet.Automation", "D2Dotnet.Automation.Windows", "D2Dotnet.Extensions.DependencyInjection"];

    [Fact]
    public void The_bridge_is_gone()
    {
        Assert.DoesNotContain(typeof(IActivity).Assembly.GetTypes(), t => t.Name == "SyncBridge");
        Assert.DoesNotContain(typeof(GoalHost).Assembly.GetTypes(), t => t.Name == "SyncBridge");
        var call = new Regex(@"\bSyncBridge\s*\.\s*Run\b");
        var offences = new List<string>();
        foreach (var file in ArchitectureRule.SourcesOf(Projects))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
                if (call.IsMatch(lines[i]))
                    offences.Add($"{Path.GetFileName(file)}:{i + 1}: {lines[i].Trim()}");
        }

        Assert.True(offences.Count == 0, string.Join(Environment.NewLine, offences));
    }

    [Fact]
    public void The_ban_on_blocking_on_a_task_names_no_exception()
    {
        var ban = File.ReadAllLines(Path.Combine(ArchitectureRule.RepositoryRoot(), "BannedSymbols.Waits.txt"));
        foreach (var id in new[]
                 {
                     "M:System.Runtime.CompilerServices.TaskAwaiter.GetResult", "M:System.Runtime.CompilerServices.TaskAwaiter`1.GetResult",
                     "M:System.Runtime.CompilerServices.ValueTaskAwaiter.GetResult", "M:System.Runtime.CompilerServices.ValueTaskAwaiter`1.GetResult",
                 })
        {
            var line = Assert.Single(ban, l => l.StartsWith(id + ";", StringComparison.Ordinal));
            Assert.DoesNotContain("allowed", line, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(typeof(IActivity), "RunAsync")]
    [InlineData(typeof(ITownTask), "RunAsync")]
    [InlineData(typeof(IInterruptHandler), "HandleAsync")]
    [InlineData(typeof(GoalRunner), "RunAsync")]
    public void The_runs_of_the_activities_and_goals_are_awaited_and_take_a_token(Type type, string name)
    {
        var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.Instance);
        Assert.NotNull(method);
        Assert.True(typeof(Task).IsAssignableFrom(method!.ReturnType), $"{type.Name}.{name} returns {method.ReturnType.Name}");
        Assert.Equal(typeof(CancellationToken), method.GetParameters()[^1].ParameterType);
    }

    [Fact]
    public void A_quest_of_the_SampleBot_is_run_asynchronously()
    {
        // (Stage 69: the SampleBot's IQuest went; its quests are the library's activities, run by the QuestRunner's goal. Step 20: the
        // QuestRunner is the library's.)
        Assert.Null(typeof(GoalHost).Assembly.GetType("IQuest"));
        var run = typeof(QuestRunner).GetMethod("RunAsync");
        Assert.NotNull(run);
        Assert.Equal(typeof(Task), run!.ReturnType);
        Assert.Equal(typeof(CancellationToken), run.GetParameters()[^1].ParameterType);
    }
}
