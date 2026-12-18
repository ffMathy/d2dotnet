using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Diagnostics;

/// <summary>
/// The process singletons of stage 14 of the architecture's migration: the reporter keeps Bot.Step/Why/Because/Where's rules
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
    public async Task The_registered_log_publishes_the_line_and_notes_its_time()
    {
        // (Stage 69, step 21: the SampleBot's Bot.Log went; its lines are the provider's ActivityLog's.)
        await using var provider = new ServiceCollection().AddD2Automation().BuildServiceProvider();
        var seen = new List<string>();
        using var subscription = provider.GetRequiredService<AutomationEventBus>().Subscribe<LogWritten>(e => seen.Add(e.Message));
        var before = DateTime.UtcNow;
        provider.GetRequiredService<ActivityLog>().Write("a line");
        Assert.Equal(["a line"], seen);
        Assert.True(provider.GetRequiredService<IActivityReporter>().LastLogAt >= before);
    }

    [Fact]
    public async Task AddD2Automation_keeps_what_was_registered_and_adds_the_rest()
    {
        var folder = new DataFolder(Path.Combine(Path.GetTempPath(), "D2Dotnet-di", Guid.NewGuid().ToString("N")));
        var (reporter, inputs) = (new ActivityReporter(), new InputStats());
        var services = new ServiceCollection()
            .AddSingleton<IActivityReporter>(reporter)
            .AddSingleton(inputs)
            .AddSingleton(folder)
            .AddD2Automation();
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        Assert.Same(reporter, provider.GetRequiredService<IActivityReporter>());
        Assert.Same(inputs, provider.GetRequiredService<InputStats>());
        Assert.Same(provider.GetRequiredService<AutomationEventBus>(), provider.GetRequiredService<IAutomationEvents>());
        Assert.Same(TimeProvider.System, provider.GetRequiredService<TimeProvider>());
        Assert.IsType<WaypointFileStore>(provider.GetRequiredService<IWaypointStore>());
        Assert.IsType<LearnedClickFileStore>(provider.GetRequiredService<ILearnedClickStore>());
        Assert.IsType<GameOffsetsFileStore>(provider.GetRequiredService<D2Dotnet.Memory.IGameOffsetsStore>());
        Assert.Same(folder, provider.GetRequiredService<DataFolder>());
    }

    /// <summary>
    /// The bus's "Invocation of ... failed!" is not written for an interrupt or a cancellation passing through a command (the
    /// flow, written once where it is taken); a real failure still is. (run3564 21:52:46: one flight to town, four "failed!".)
    /// </summary>
    [Fact]
    public void An_interrupt_through_a_command_is_not_written_as_a_failure()
    {
        using var output = new StringWriter();
        var log = new ActivityLog(new ActivityReporter(), new AutomationEventBus(), output);
        using var provider = new ActivityLoggerProvider(log);
        var logger = provider.CreateLogger("Wolverine");
        Microsoft.Extensions.Logging.LoggerExtensions.LogError(logger, new D2Dotnet.Automation.World.NeedTownException("no healing potion left"), "Invocation of {Message} failed!", "FightMonster");
        Microsoft.Extensions.Logging.LoggerExtensions.LogError(logger, new OperationCanceledException(), "Invocation of {Message} failed!", "WalkTo");
        Assert.Equal("", output.ToString());
        Microsoft.Extensions.Logging.LoggerExtensions.LogError(logger, new InvalidOperationException("broken"), "Invocation of {Message} failed!", "WalkTo");
        Assert.Contains("Invocation of WalkTo failed! broken", output.ToString(), StringComparison.Ordinal);
    }
}
