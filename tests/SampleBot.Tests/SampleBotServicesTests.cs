using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests;

/// <summary>
/// The SampleBot's own choices (<c>SampleBotServices</c>; its goal is <c>QuestRunnerGoldenTests</c>'), and that nothing of
/// the library's work is left in it (stage 69 of docs/architecture.md).
/// </summary>
public sealed class SampleBotServicesTests
{
    [Fact]
    public void Its_clock_beats_at_waits()
    {
        using var provider = new ServiceCollection().AddSampleBot().BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        var clock = provider.GetRequiredService<GameClock>();
        Assert.True(clock.Options.BeatOnWait);
        Assert.Equal(TimeSpan.FromMilliseconds(100), clock.Options.BeatEvery);
        Assert.Same(clock.Options, provider.GetRequiredService<ClockOptions>());
    }

    [Fact]
    public void Its_click_points_start_with_Akara_s_Trade_height()
    {
        var empty = Path.Combine(Path.GetTempPath(), $"nothing-learned-{Guid.NewGuid():N}");
        using var provider = new ServiceCollection().AddSingleton(new DataFolder(empty)).AddSampleBot().BuildServiceProvider();
        Assert.True(provider.GetRequiredService<ILearnedClickStore>().TryGetTradeHeight(MonsterId.Akara, out var height));
        Assert.Equal(166, height);
    }

    /// <summary>What moved into the library stays there: the input stack, the panels, the town's services, the quests, the bot.</summary>
    [Fact]
    public void It_keeps_none_of_the_types_that_moved()
    {
        var names = typeof(GoalHost).Assembly.GetTypes().Select(t => t.Name).ToHashSet();
        foreach (var old in new[]
                 {
                     "IGameInput", "NoInput", "BackgroundInput", "InputHook", "HoverOverride", "Native", "GameWindow", "InstrumentedGameInput",
                     "GameUi", "WaypointPanel", "Shop", "StashPanel", "HoradricCube", "TownChores", "Overlay",
                     "Bot", "IQuest", "QuestRunner", "ClickTargets", "SyncBridge", "HostedCommands",
                 })
            Assert.DoesNotContain(old, names);
    }

    [Fact]
    public void The_walls_and_ui_flags_probes_are_the_tool_s_and_no_flags_of_its_own()
    {
        Assert.Null(typeof(BotOptions).GetProperty("Walls"));
        Assert.Null(typeof(BotOptions).GetProperty("UiFlags"));
        Assert.DoesNotContain("--walls", BotOptions.Switches.Keys);
        Assert.DoesNotContain("--ui-flags", BotOptions.Switches.Keys);
    }
}
