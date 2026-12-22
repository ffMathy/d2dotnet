using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Tests.Diagnostics;

/// <summary>
/// The foundations AddD2Automation registers at stage 69 of the architecture's migration: <see cref="Lazy{T}"/> of a service
/// (a construction cycle closed with it) resolves the service once, on first use; the log (Bot.Log's body) notes the
/// line, publishes it and writes "[HH:mm:ss] message"; the library's ILogger lines go to it, Information and up, an
/// exception's message appended.
/// </summary>
public sealed class FoundationServicesTests
{
    private sealed class Counted;

    private static ServiceProvider Provider(TextWriter output, Action<IServiceCollection>? more = null)
    {
        var services = new ServiceCollection();
        more?.Invoke(services);
        services.AddSingleton(sp => new ActivityLog(sp.GetRequiredService<IActivityReporter>(), sp.GetRequiredService<IAutomationEvents>(), output));
        return services.AddD2Automation().BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    [Fact]
    public async Task A_lazy_service_resolves_it_once_on_first_use()
    {
        var made = 0;
        await using var provider = Provider(TextWriter.Null, s => s.AddTransient(_ =>
        {
            made++;
            return new Counted();
        }));
        var lazy = provider.GetRequiredService<Lazy<Counted>>();
        Assert.False(lazy.IsValueCreated);
        Assert.Equal(0, made);
        var first = lazy.Value;
        Assert.Same(first, lazy.Value);
        Assert.Equal(1, made);
    }

    [Fact]
    public async Task The_log_notes_publishes_and_writes_each_line()
    {
        var output = new StringWriter();
        await using var provider = Provider(output);
        var seen = new List<string>();
        using var _ = provider.GetRequiredService<IAutomationEvents>().Subscribe<LogWritten>(e => seen.Add(e.Message));
        var before = DateTime.UtcNow;
        provider.GetRequiredService<ActivityLog>().Write("walking to Akara");
        Assert.Equal(["walking to Akara"], seen);
        Assert.True(provider.GetRequiredService<ActivityReporter>().LastLogAt >= before);
        Assert.Matches(@"^\[\d\d:\d\d:\d\d\] walking to Akara\r?\n$", output.ToString());
    }

    [Theory]
    [InlineData(Game.CharacterClass.Druid, "he drank his potion, the Fallen at him")]
    [InlineData(Game.CharacterClass.Assassin, "she drank her potion, the Fallen at her")]
    public void The_log_speaks_of_the_character_by_its_class(Game.CharacterClass @class, string written)
    {
        var output = new StringWriter();
        var log = new ActivityLog(new ActivityReporter(), new AutomationEventBus(), output) { About = () => @class };
        log.Write("she drank her potion, the Fallen at her");
        Assert.EndsWith(written, output.ToString().TrimEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_library_loggers_write_to_the_log_from_Information_up()
    {
        var output = new StringWriter();
        await using var provider = Provider(output);
        var logger = provider.GetRequiredService<ILogger<FoundationServicesTests>>();
        logger.LogDebug("not this");
        logger.LogInformation("Bound {Skill} to slot {Slot}.", "Teleport", 3);
        logger.LogWarning(new InvalidOperationException("the reason"), "It failed:");
        var lines = output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.EndsWith("] Bound Teleport to slot 3.", lines[0]);
        Assert.EndsWith("] It failed: the reason", lines[1]);
    }

    [Fact]
    public async Task Her_life_seen_is_one_a_provider()
    {
        // (Stage 69, step 7: was Bot.Vitals, one a bot.)
        await using var provider = Provider(new StringWriter());
        Assert.Same(provider.GetRequiredService<D2Dotnet.Automation.Survival.VitalsHistory>(), provider.GetRequiredService<D2Dotnet.Automation.Survival.VitalsHistory>());
    }

    [Fact]
    public async Task Her_curses_and_the_monsters_given_up_on_are_one_a_provider()
    {
        // (Stage 69, step 9: were Bot.CurseMarks and Bot.Blacklist, one a bot.)
        await using var provider = Provider(new StringWriter());
        Assert.Same(provider.GetRequiredService<D2Dotnet.Automation.World.CurseMarks>(), provider.GetRequiredService<D2Dotnet.Automation.World.CurseMarks>());
        Assert.Same(provider.GetRequiredService<D2Dotnet.Automation.World.TargetBlacklist>(),
            provider.GetRequiredService<D2Dotnet.Automation.World.TargetBlacklist>());
    }

    [Fact]
    public async Task Her_flinches_the_monsters_motion_and_her_weapon_s_skills_are_one_a_provider()
    {
        // (Stage 69, step 10: were Bot.Flinches, the attack's one motion tracker and Bot.WeaponSkills, one a bot; the
        // weapon's skills over the game's reader and data.)
        var game = new D2Dotnet.Automation.Tests.Session.FakeGame();
        await using var provider = Provider(new StringWriter(), s => s.AddSingleton(game.Reader).AddSingleton(game.Reader.Database));
        Assert.Same(provider.GetRequiredService<D2Dotnet.Automation.Combat.FlinchWatch>(), provider.GetRequiredService<D2Dotnet.Automation.Combat.FlinchWatch>());
        Assert.Same(provider.GetRequiredService<D2Dotnet.Automation.Combat.MonsterMotionTracker>(),
            provider.GetRequiredService<D2Dotnet.Automation.Combat.MonsterMotionTracker>());
        Assert.Same(provider.GetRequiredService<D2Dotnet.Automation.Items.WeaponSkills>(), provider.GetRequiredService<D2Dotnet.Automation.Items.WeaponSkills>());
    }

    [Fact]
    public async Task The_navigation_s_memory_and_the_waits_between_areas_are_one_a_provider()
    {
        // (Stage 69, step 12: were Bot.NavigationMemory and Bot.Transitions, one a bot; the waits over the game's reader.)
        var game = new D2Dotnet.Automation.Tests.Session.FakeGame();
        await using var provider = Provider(new StringWriter(), s => s.AddSingleton(game.Reader).AddSingleton(game.Reader.Database));
        Assert.Same(provider.GetRequiredService<D2Dotnet.Automation.Navigation.NavigationMemory>(),
            provider.GetRequiredService<D2Dotnet.Automation.Navigation.NavigationMemory>());
        Assert.Same(provider.GetRequiredService<D2Dotnet.Automation.Navigation.AreaTransitionWaiter>(),
            provider.GetRequiredService<D2Dotnet.Automation.Navigation.AreaTransitionWaiter>());
    }

    [Fact]
    public async Task The_portal_left_standing_is_remembered_once_a_provider()
    {
        // (Stage 69, step 13: was Bot.Portals, one a bot; forgotten with every new game, as the session's handlers take it.)
        await using var provider = Provider(new StringWriter());
        var tracker = provider.GetRequiredService<D2Dotnet.Automation.Town.PortalTracker>();
        Assert.Same(tracker, provider.GetRequiredService<D2Dotnet.Automation.Town.PortalTracker>());
        Assert.Null(tracker.Area);
    }
}
