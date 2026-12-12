using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Diagnostics;

/// <summary>
/// The process singletons of stage 14 of docs/architecture.md: the reporter keeps Bot.Step/Why/Because/Where's rules
/// (the reasons nested, the innermost and the outermost shown, a scope disposed takes the reasons after it), the input
/// counts and the event bus hold what they are given, Bot's static members forward to the instances the composition
/// root registers, and AddD2Automation keeps what was registered before it.
/// </summary>
public sealed class DiagnosticsTests
{
    private sealed class ManualTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void The_reporter_starts_as_the_bot_did()
    {
        var reporter = new ActivityReporter();
        Assert.Equal("starting", reporter.Step);
        Assert.Equal("", reporter.Where);
        Assert.Equal("", reporter.Why);
        Assert.Empty(reporter.Reasons);
    }

    [Fact]
    public void Why_is_the_innermost_reason_and_the_outermost()
    {
        var reporter = new ActivityReporter();
        using (reporter.Because("Den of Evil"))
        {
            Assert.Equal("Den of Evil", reporter.Why);
            using (reporter.Because("a town trip"))
            using (reporter.Because("selling"))
            {
                Assert.Equal("selling  ·  Den of Evil", reporter.Why);
                Assert.Equal(["Den of Evil", "a town trip", "selling"], reporter.Reasons);
            }

            Assert.Equal("Den of Evil", reporter.Why);
        }

        Assert.Equal("", reporter.Why);
    }

    [Fact]
    public void A_reason_disposed_takes_the_ones_after_it_and_twice_is_once()
    {
        var reporter = new ActivityReporter();
        var quest = reporter.Because("quest");
        var trip = reporter.Because("trip");
        reporter.Because("chore");
        trip.Dispose();
        Assert.Equal(["quest"], reporter.Reasons);
        var again = reporter.Because("trip");
        trip.Dispose();     // (already done: the new "trip" stays)
        Assert.Equal(["quest", "trip"], reporter.Reasons);
        again.Dispose();
        quest.Dispose();
        Assert.Empty(reporter.Reasons);
    }

    [Fact]
    public void The_last_log_time_comes_from_the_clock()
    {
        var time = new ManualTime(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero));
        var reporter = new ActivityReporter(time);
        Assert.Equal(time.Now.UtcDateTime, reporter.LastLogAt);
        time.Now = time.Now.AddSeconds(30);
        reporter.Logged();
        Assert.Equal(time.Now.UtcDateTime, reporter.LastLogAt);
        Assert.Equal(DateTimeKind.Utc, reporter.LastLogAt.Kind);
        var set = new DateTime(2026, 12, 11, 11, 0, 0, DateTimeKind.Utc);
        reporter.LastLogAt = set;
        Assert.Equal(set, reporter.LastLogAt);
    }

    [Fact]
    public void Input_stats_count_every_input_and_its_time()
    {
        var time = new ManualTime(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero));
        var inputs = new InputStats(time);
        Assert.Equal(0, inputs.Count);
        Assert.Equal(DateTime.MinValue, inputs.LastAt);
        inputs.Record();
        time.Now = time.Now.AddMilliseconds(250);
        inputs.Record();
        Assert.Equal(2, inputs.Count);
        Assert.Equal(time.Now.UtcDateTime, inputs.LastAt);
    }

    [Fact]
    public void Input_stats_lose_no_input_sent_from_many_threads()
    {
        var inputs = new InputStats();
        Parallel.For(0, 10_000, _ => inputs.Record());
        Assert.Equal(10_000, inputs.Count);
    }

    private sealed record Other(int Value) : AutomationEvent;

    [Fact]
    public void The_bus_hands_each_event_to_its_type_s_handlers_until_they_unsubscribe()
    {
        var bus = new AutomationEventBus();
        var lines = new List<string>();
        var all = new List<AutomationEvent>();
        var logged = bus.Subscribe<LogWritten>(e => lines.Add(e.Message));
        using var any = bus.Subscribe<AutomationEvent>(all.Add);
        bus.Publish(new LogWritten("one"));
        bus.Publish(new Other(2));
        logged.Dispose();
        bus.Publish(new LogWritten("three"));
        Assert.Equal(["one"], lines);
        Assert.Equal([new LogWritten("one"), new Other(2), new LogWritten("three")], all);
    }

    [Fact]
    public void A_handler_may_unsubscribe_while_it_runs()
    {
        var bus = new AutomationEventBus();
        var seen = 0;
        IDisposable? once = null;
        once = bus.Subscribe<LogWritten>(_ =>
        {
            seen++;
            once!.Dispose();
        });
        bus.Publish(new LogWritten("a"));
        bus.Publish(new LogWritten("b"));
        Assert.Equal(1, seen);
    }

    [Fact]
    public void Bot_s_statics_forward_to_the_registered_reporter_and_counts()
    {
        var where = $"test {Guid.NewGuid():N}";
        Bot.Where = where;
        Assert.Equal(where, BotDiagnostics.Reporter.Where);
        var before = BotDiagnostics.Inputs.Count;
        BotDiagnostics.Inputs.Record();
        Assert.True(Bot.InputCount > before);
        Assert.Equal(BotDiagnostics.Inputs.LastAt, Bot.LastInputAt);
    }

    [Fact]
    public void Bot_Log_publishes_the_line_and_notes_its_time()
    {
        var message = $"a line {Guid.NewGuid():N}";
        var seen = new List<string>();
        using var subscription = BotDiagnostics.Events.Subscribe<LogWritten>(e =>
        {
            if (e.Message == message)
                seen.Add(e.Message);
        });
        var before = DateTime.UtcNow;
        Bot.Log(message);
        Assert.Equal([message], seen);
        Assert.True(BotDiagnostics.Reporter.LastLogAt >= before);
    }

    [Fact]
    public void AddD2Automation_keeps_what_was_registered_and_adds_the_rest()
    {
        var folder = new DataFolder(Path.Combine(Path.GetTempPath(), "D2Dotnet-di", Guid.NewGuid().ToString("N")));
        var services = new ServiceCollection()
            .AddSingleton<IActivityReporter>(BotDiagnostics.Reporter)
            .AddSingleton(BotDiagnostics.Inputs)
            .AddSingleton(folder)
            .AddD2Automation();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        Assert.Same(BotDiagnostics.Reporter, provider.GetRequiredService<IActivityReporter>());
        Assert.Same(BotDiagnostics.Inputs, provider.GetRequiredService<InputStats>());
        Assert.Same(provider.GetRequiredService<AutomationEventBus>(), provider.GetRequiredService<IAutomationEvents>());
        Assert.Same(TimeProvider.System, provider.GetRequiredService<TimeProvider>());
        Assert.IsType<WaypointFileStore>(provider.GetRequiredService<IWaypointStore>());
        Assert.IsType<LearnedClickFileStore>(provider.GetRequiredService<ILearnedClickStore>());
        Assert.IsType<GameOffsetsFileStore>(provider.GetRequiredService<D2Dotnet.Memory.IGameOffsetsStore>());
        Assert.Same(folder, provider.GetRequiredService<DataFolder>());
    }
}
