using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Tests.Architecture;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests;

/// <summary>
/// The SampleBot's own choices (<c>SampleBotServices</c>; its goal is <c>QuestRunnerGoldenTests</c>'), and that nothing of
/// the library's work is left in it (stage 69 of the architecture's migration).
/// </summary>
public sealed class SampleBotServicesTests
{
    [Fact]
    public async Task Its_clock_beats_at_waits()
    {
        await using var provider = new ServiceCollection().AddSampleBot().BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        var clock = provider.GetRequiredService<GameClock>();
        Assert.True(clock.Options.BeatOnWait);
        Assert.Equal(TimeSpan.FromMilliseconds(50), clock.Options.BeatEvery);
        Assert.Same(clock.Options, provider.GetRequiredService<ClockOptions>());
    }

    // (A reset of their points cannot be undone: it is the user's to allow. Nightmare's, to the guides' build, the user asked for on
    // 25 December 2026: "Do whatever is mentioned in recommended guides for the sorceress online." Hell's stays behind its flag.)
    [Fact]
    public void The_character_is_reset_in_Hell_only_when_asked()
    {
        static CharacterProfile Played(bool hellRespec)
        {
            using var provider = new ServiceCollection().AddSampleBot(hellRespec).BuildServiceProvider();
            return provider.GetRequiredService<ICharacterProfileProvider>().For(CharacterClass.Sorceress);
        }

        Assert.False(new BotOptions().HellRespec);
        var usual = Played(new BotOptions().HellRespec);
        Assert.Same(Profiles.BlizzardSorceress, usual);
        Assert.Equal(Difficulty.Nightmare, usual.Plan!.Respec!.OnlyOn);
        Assert.Same(Profiles.OrbFireSorceress, Played(hellRespec: true));
    }

    [Fact]
    public async Task Its_click_points_start_with_Akara_s_Trade_height()
    {
        var empty = Path.Combine(Path.GetTempPath(), $"nothing-learned-{Guid.NewGuid():N}");
        await using var provider = new ServiceCollection().AddSingleton(new DataFolder(empty)).AddSampleBot().BuildServiceProvider();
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

    /// <summary>Nor a new one of its own under another name: no input, no window, and the overlay reached only by <c>AddOverlay</c>.</summary>
    [Fact]
    public void It_has_no_input_and_no_window_of_its_own()
    {
        Assert.DoesNotContain(typeof(GoalHost).Assembly.GetTypes(),
            t => typeof(IGameInput).IsAssignableFrom(t) || typeof(IInputHook).IsAssignableFrom(t) || typeof(System.Windows.Forms.Control).IsAssignableFrom(t));
        var sources = ArchitectureRule.SourcesOf("SampleBot").ToList();
        Assert.NotEmpty(sources);
        foreach (var file in sources)
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("Overlay.Quest =", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Overlay.Start(", text, StringComparison.Ordinal);
            Assert.DoesNotContain("System.Windows.Forms", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_walls_and_ui_flags_probes_are_the_tool_s_and_no_flags_of_its_own()
    {
        Assert.Null(typeof(BotOptions).GetProperty("Walls"));
        Assert.Null(typeof(BotOptions).GetProperty("UiFlags"));
        Assert.DoesNotContain("--walls", BotOptions.Switches.Keys);
        Assert.DoesNotContain("--ui-flags", BotOptions.Switches.Keys);
    }

    // (A watched try of one quest: the level gates let it through for that run only, and only it.)
    [Fact]
    public void The_quest_let_through_wraps_the_level_policy_and_nothing_without_one()
    {
        // (JasperFx, under Wolverine, adds the configuring of its options only at the process's first registration: one made
        // before, so the counts compared are of registrations made alike, whichever test ran first.)
        _ = new ServiceCollection().AddSampleBot();
        var plain = new ServiceCollection().AddSampleBot();
        var count = plain.Count;
        Assert.Equal(count, plain.LetThrough(null).Count);
        var through = new ServiceCollection().AddSampleBot().LetThrough("Act4TerrorsEnd");
        Assert.Equal(count, through.Count);
        var policy = Assert.Single(through, d => d.ServiceType == typeof(D2Dotnet.Automation.Goals.IRequiredLevelPolicy));
        Assert.Contains(nameof(LetThroughServices), policy.ImplementationFactory!.Method.DeclaringType!.FullName, StringComparison.Ordinal);
    }
}
