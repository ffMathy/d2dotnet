using D2Dotnet;
using D2Dotnet.Automation.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace D2Dotnet.Automation.Tests;

/// <summary>
/// The Generic Host of stage 65 (.claude/rules/projects-and-layers.md): the SampleBot's options are bound from the
/// configuration with the old flag names, the run's exit codes, and (the library's since stage 69, step 22) the watchers
/// started with the bot in their order. And its size.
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
    [InlineData("--spend-points", nameof(BotOptions.SpendPoints))]
    [InlineData("--new-game", nameof(BotOptions.NewGame))]
    [InlineData("--hell-respec", nameof(BotOptions.HellRespec))]
    [InlineData("--allow-sleep", nameof(BotOptions.AllowSleep))]
    [InlineData("--this-difficulty-only", nameof(BotOptions.ThisDifficultyOnly))]
    [InlineData("--screenshot", nameof(BotOptions.Screenshot))]
    [InlineData("--town", nameof(BotOptions.Town))]
    [InlineData("--trail", nameof(BotOptions.Trail))]
    [InlineData("--quest-log", nameof(BotOptions.QuestLog))]
    [InlineData("--record", nameof(BotOptions.Record))]
    public void Each_old_flag_sets_its_option_alone(string flag, string option)
    {
        var options = Bind([flag]);

        foreach (var property in typeof(BotOptions).GetProperties().Where(p => p.PropertyType == typeof(bool)))
            Assert.Equal(property.Name == option, (bool)property.GetValue(options)!);
    }

    [Fact]
    public void The_character_and_the_difficulty_are_given_with_their_values()
    {
        var options = Bind(["--character=Ayla", "--difficulty=Nightmare", "--trail"]);

        Assert.Equal(("Ayla", Difficulty.Nightmare, true), (options.Character, options.Difficulty, options.Trail));
        Assert.Null(Bind(["--trail"]).Difficulty);
        Assert.Equal("Hell's Forge,The Search for Cain", Bind(["--last=Hell's Forge,The Search for Cain", "--trail"]).Last);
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

    private sealed class FakeWatcher(string name, List<string> seen) : GameWatcher
    {
        public CancellationToken Token => Stopping;

        public int Thread { get; private set; }

        public override void Start()
        {
            Thread = Environment.CurrentManagedThreadId;
            seen.Add(name);
        }
    }

    [Fact]
    public void The_watchers_start_in_the_order_they_were_registered_on_the_callers_thread()
    {
        // (The idle log takes the thread that starts it for the bot's: the GoalHost's flow, where the bot's clock waits are its
        // safe points, GameClock.BeatOn on the same thread just before.)
        var seen = new List<string>();
        var (first, second) = (new FakeWatcher("watchdog", seen), new FakeWatcher("hang probe", seen));
        var watchers = new GameWatchers([first, second]);
        Assert.Empty(seen);

        watchers.Start();

        Assert.Equal(["watchdog", "hang probe"], seen);
        Assert.Equal(Environment.CurrentManagedThreadId, first.Thread);
        Assert.Equal(Environment.CurrentManagedThreadId, second.Thread);
    }

    [Fact]
    public void The_watchers_stop_as_the_games_provider_is_disposed()
    {
        var watcher = (FakeWatcher?)null;
        var provider = new ServiceCollection().AddSingleton<GameWatcher>(_ => watcher = new FakeWatcher("watchdog", []))
            .AddSingleton<GameWatchers>().BuildServiceProvider();
        provider.GetRequiredService<GameWatchers>().Start();
        Assert.False(watcher!.Token.IsCancellationRequested);

        provider.Dispose();

        Assert.True(watcher.Token.IsCancellationRequested);
    }

    private sealed class FakeLifetime : IHostApplicationLifetime
    {
        public bool Stopped { get; private set; }

        public CancellationToken ApplicationStarted => default;

        public CancellationToken ApplicationStopping => default;

        public CancellationToken ApplicationStopped => default;

        public void StopApplication() => Stopped = true;
    }

    [Fact]
    public async Task A_host_stopped_before_the_run_began_exits_with_1()
    {
        using var host = new GoalHost(new BotOptions(), new FakeLifetime());
        Assert.Equal(1, await host.ExitCodeAsync());
    }

    [Fact]
    public async Task A_run_that_fails_stops_the_host_and_its_exception_is_the_processs()
    {
        // No game in that folder: the run fails as it opens the install, before it looks for a game's process.
        var lifetime = new FakeLifetime();
        using var host = new GoalHost(new BotOptions { InstallPath = Path.Combine(Path.GetTempPath(), $"no-game-{Guid.NewGuid():N}") }, lifetime);
        await host.StartAsync(default);
        await Assert.ThrowsAnyAsync<IOException>(() => host.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(30)));

        Assert.True(lifetime.Stopped);
        await Assert.ThrowsAnyAsync<IOException>(host.ExitCodeAsync);
    }

    /// <summary>The SampleBot holds what it wants, and nothing about how: its options, its host and its choices only.</summary>
    [Fact]
    public void The_SampleBot_is_its_options_host_and_choices()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "D2Dotnet.slnx")))
            root = root.Parent;
        Assert.NotNull(root);
        var files = new DirectoryInfo(Path.Combine(root.FullName, "src", "SampleBot")).EnumerateFiles("*.cs", SearchOption.AllDirectories)
            .Where(f => !f.FullName.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.FullName.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(f => f.Name).OrderBy(f => f, StringComparer.Ordinal).ToList();
        Assert.Equal(["BotOptions.cs", "GoalHost.cs", "Program.cs", "SampleBotServices.cs"], files);
    }
}
