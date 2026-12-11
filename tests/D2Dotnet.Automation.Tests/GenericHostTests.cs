using System.Runtime.CompilerServices;
using Microsoft.Extensions.Configuration;

namespace D2Dotnet.Automation.Tests;

/// <summary>
/// The Generic Host of stage 65 (docs/architecture.md, section 9): the SampleBot's options are bound from the
/// configuration with the old flag names, and the watchers start with the bot in the order the host started them.
/// </summary>
public sealed class GenericHostTests
{
    private static BotOptions Bind(string[] args, Dictionary<string, string?>? environment = null) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(BotOptions.FromEnvironment(name => environment?.GetValueOrDefault(name)))
            .AddCommandLine(BotOptions.Arguments(args), BotOptions.Switches)
            .Build()
            .GetSection(BotOptions.Section)
            .Get<BotOptions>() ?? new BotOptions();

    [Fact]
    public void No_arguments_are_the_old_defaults()
    {
        var options = Bind([]);

        Assert.Equal(@"C:\Program Files (x86)\Diablo II Resurrected", options.InstallPath);
        Assert.False(options.Plan);
        Assert.False(options.Trail);
        Assert.Equal(3, options.TrailSeconds);
        Assert.Null(options.Run);
        Assert.Null(options.HangSeconds);
    }

    [Theory]
    [InlineData("--plan", nameof(BotOptions.Plan))]
    [InlineData("--check-input", nameof(BotOptions.CheckInput))]
    [InlineData("--spend-points", nameof(BotOptions.SpendPoints))]
    [InlineData("--probe-trade", nameof(BotOptions.ProbeTrade))]
    [InlineData("--new-game", nameof(BotOptions.NewGame))]
    [InlineData("--test-character-selection", nameof(BotOptions.TestCharacterSelection))]
    [InlineData("--screenshot", nameof(BotOptions.Screenshot))]
    [InlineData("--town", nameof(BotOptions.Town))]
    [InlineData("--walls", nameof(BotOptions.Walls))]
    [InlineData("--trail", nameof(BotOptions.Trail))]
    [InlineData("--quest-log", nameof(BotOptions.QuestLog))]
    [InlineData("--record", nameof(BotOptions.Record))]
    [InlineData("--ui-flags", nameof(BotOptions.UiFlags))]
    public void Each_old_flag_sets_its_option_alone(string flag, string option)
    {
        var options = Bind([flag]);

        foreach (var property in typeof(BotOptions).GetProperties().Where(p => p.PropertyType == typeof(bool)))
            Assert.Equal(property.Name == option, (bool)property.GetValue(options)!);
    }

    [Fact]
    public void Flags_side_by_side_never_take_each_other_as_their_value()
    {
        var options = Bind(["--plan", "--trail", "--record"]);

        Assert.True(options.Plan);
        Assert.True(options.Trail);
        Assert.True(options.Record);
        Assert.Equal(BotOptions.DefaultInstallPath, options.InstallPath);
    }

    [Fact]
    public void The_first_word_that_is_no_flag_is_the_games_folder_wherever_it_stands()
    {
        Assert.Equal(@"D:\Games\D2R", Bind(["--trail", @"D:\Games\D2R"]).InstallPath);
        Assert.Equal(@"D:\Games\D2R", Bind([@"D:\Games\D2R", "--trail", @"E:\Other"]).InstallPath);
        Assert.True(Bind([@"D:\Games\D2R", "--trail"]).Trail);
    }

    [Fact]
    public void A_word_the_bot_does_not_know_is_left_out()
    {
        var options = Bind(["--no-such-flag", "--trail"]);

        Assert.True(options.Trail);
        Assert.Equal(BotOptions.DefaultInstallPath, options.InstallPath);
    }

    [Fact]
    public void D2_RUN_and_a_whole_D2_HANG_come_from_the_environment()
    {
        var options = Bind([], new() { ["D2_RUN"] = "act 2", ["D2_HANG"] = "50" });

        Assert.Equal("act 2", options.Run);
        Assert.Equal(50, options.HangSeconds);
    }

    [Theory]
    [InlineData("")]
    [InlineData("soon")]
    public void A_D2_HANG_that_is_no_whole_number_is_ignored_as_before(string hang)
    {
        var options = Bind([], new() { ["D2_HANG"] = hang, ["D2_RUN"] = "" });

        Assert.Null(options.HangSeconds);
        Assert.Null(options.Run);
    }

    [Fact]
    public void The_watchers_start_with_the_bot_in_the_order_they_were_registered()
    {
        var running = new RunningBot();
        var started = new List<string>();
        running.OnStarted(_ => started.Add("watchdog"));
        running.OnStarted(_ => started.Add("hang probe"));
        Assert.Empty(started);

        var bot = (Bot)RuntimeHelpers.GetUninitializedObject(typeof(Bot));
        running.Started(bot);

        Assert.Equal(["watchdog", "hang probe"], started);
        Assert.Same(bot, running.Bot);
    }

    [Fact]
    public void A_watcher_registered_once_the_bot_plays_starts_at_once_on_the_callers_thread()
    {
        var running = new RunningBot();
        var bot = (Bot)RuntimeHelpers.GetUninitializedObject(typeof(Bot));
        running.Started(bot);

        Bot? seen = null;
        var thread = -1;
        running.OnStarted(b => (seen, thread) = (b, Environment.CurrentManagedThreadId));

        Assert.Same(bot, seen);
        Assert.Equal(Environment.CurrentManagedThreadId, thread);
    }

    [Fact]
    public void The_idle_monitor_takes_the_thread_that_starts_the_bot_as_the_bots()
    {
        // RunningBot.Started runs each start on the caller's flow, so the idle log's "bot thread" is the GoalHost's,
        // where the bot's clock waits are its safe points (Clock.BeatOn on the same thread just before).
        var running = new RunningBot();
        var thread = -1;
        running.OnStarted(_ => thread = Environment.CurrentManagedThreadId);
        var caller = -2;
        var starter = new Thread(() =>
        {
            caller = Environment.CurrentManagedThreadId;
            running.Started((Bot)RuntimeHelpers.GetUninitializedObject(typeof(Bot)));
        });
        starter.Start();
        starter.Join();

        Assert.Equal(caller, thread);
    }
}
