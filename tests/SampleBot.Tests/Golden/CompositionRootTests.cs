using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Farming;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Extensions.DependencyInjection;
using D2Dotnet.Overlay;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// The composition root of stage 69's step 21 (.claude/rules/design.md): the registrations are factories, which
/// <c>ValidateOnBuild</c> does not look into, so each is resolved here; and what the Bot held once is held once still.
/// </summary>
public sealed class CompositionRootTests
{
    [GoldenFact]
    public async Task Every_registration_resolves()
    {
        // (What the GoalHost registers; the attached game's entrance is AttachedGameTests'.)
        var services = GoldenServices.RegistrationsAt(GoldenMoments.All[0]).AddGameWatchers().AddProofTrail(_ => { }).AddOverlay();
        // (Disposed asynchronously: the commands' bus is among what is made, and stops only so.)
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
        var failed = new List<string>();
        // (The scoped ones, the class's profile, from the scope of the game she is in.)
        var current = provider.GetRequiredService<CurrentGame>();
        current.OpenGameScope();
        Assert.NotNull(current.Profile);
        foreach (var service in services.Where(s => s.Lifetime == ServiceLifetime.Singleton && !s.ServiceType.IsGenericTypeDefinition))
        {
            try
            {
                Assert.NotNull(provider.GetRequiredService(service.ServiceType));
            }
            catch (Exception e)
            {
                failed.Add($"{service.ServiceType.Name}: {e.Message}");
            }
        }

        Assert.True(failed.Count == 0, string.Join('\n', failed));
    }

    /// <summary>Each role first alone in a provider of its own: no construction cycle, whatever is asked first.</summary>
    [GoldenFact]
    public async Task Any_role_may_be_the_first_resolved()
    {
        foreach (var type in GoldenServices.RegistrationsAt(GoldenMoments.All[0]).Where(s => s.Lifetime == ServiceLifetime.Singleton && !s.ServiceType.IsGenericTypeDefinition)
                     .Select(s => s.ServiceType).Distinct())
        {
            await using var provider = GoldenServices.RegistrationsAt(GoldenMoments.All[0]).BuildServiceProvider();
            // A cycle of factories is a stack overflow or a hang on the container's lock, not an exception: on a thread, with a limit.
            var asked = Task.Run(() => provider.GetRequiredService(type));
            if (await Task.WhenAny(asked, Task.Delay(TimeSpan.FromSeconds(30))) != asked)
                Assert.Fail($"{type.Name}: not made within 30 s (a construction cycle).");
        }
    }

    /// <summary>Fire is stepped out of at every step in the field, and every hop, leap and walk is kept off it.</summary>
    [GoldenFact]
    public void The_dangerous_ground_is_looked_at_by_the_upkeep_and_every_way_of_moving()
    {
        var bot = GoldenServices.At(GoldenMoments.All[0]);
        Assert.Same(bot.Get<HazardService>(), bot.Get<FieldUpkeep>().Hazards?.Invoke());
        Assert.NotNull(bot.Get<HazardService>().Monsters);
        Assert.NotNull(bot.Get<TeleportMobility>().ClearLanding);
        Assert.NotNull(bot.Get<BladeWarpMobility>().ClearLanding);
        Assert.NotNull(bot.Get<LeapMobility>().ClearLanding);
        Assert.NotNull(bot.Get<Walker>().Costs);
        Assert.NotNull(Assert.IsType<PlayerGrid>(bot.Get<IPlayerGrid>()).Costs);
    }

    [GoldenFact]
    public void What_the_bot_held_once_is_held_once()
    {
        var bot = GoldenServices.At(GoldenMoments.All[0]);
        Assert.Same(bot.Get<InventoryKeeper>(), bot.Get<ICarriedItems>());
        Assert.Same(bot.Get<InventoryKeeper>(), bot.Get<IRoomMaker>());
        Assert.Same(bot.Get<SkillTableAttack>(), bot.Get<IAttackStrategy>());
        Assert.Same(bot.Get<SkillTableAttack>(), bot.Get<IHurtCheck>());
        Assert.Same(bot.Get<Walker>(), bot.Get<IWalker>());
        Assert.Same(bot.Get<LootCollector>(), bot.Get<IQuestLoot>());
        Assert.Same(bot.Get<TownPortalService>(), bot.Get<ITownPortalTrips>());
        Assert.Same(bot.Get<FieldUpkeep>(), bot.Get<IFieldUpkeep>());
        Assert.Same(bot.Get<TownTasks>().Routine, bot.Get<TownRoutine>());
        Assert.Same(bot.Get<GameClock>(), bot.Get<IGameClock>());
        Assert.Same(bot.Get<ActivityReporter>(), bot.Get<IActivityReporter>());
        Assert.Same(bot.Get<AutomationEventBus>(), bot.Get<IAutomationEvents>());
        Assert.Same(bot.Get<VendorPanel>(), bot.Get<Func<GameUi, VendorPanel>>()(bot.Get<GameUi>()));
        Assert.NotSame(bot.Get<GameUi>(), bot.Get<Func<GameUi>>()());
        Assert.Same(bot.Get<FundsRequests>(), bot.Get<IFundsRequests>());
    }

    [GoldenFact]
    public void The_lifecycle_handlers_are_one_list_in_the_bot_s_order()
    {
        var bot = GoldenServices.At(GoldenMoments.All[0]);
        Assert.Equal([nameof(GameScopeOnEntry), nameof(PortalTracker), nameof(MercenaryService), nameof(RunewordPlanner), nameof(OutfitPlanner), nameof(SellPolicy), nameof(WishList), "OldGameForgotten", nameof(SkillKeyBinder), nameof(CorpsePickupHandler)],
            bot.Get<IReadOnlyList<IGameLifecycleHandler>>().Select(h => h.GetType().Name));
        Assert.Same(bot.Get<MercenaryService>(), bot.Get<IReadOnlyList<IGameLifecycleHandler>>()[2]);
    }

    [GoldenFact]
    public async Task The_watchers_are_the_survival_watch_the_watchdog_the_hang_probe_the_idle_log_and_the_trail()
    {
        await using var provider = GoldenServices.RegistrationsAt(GoldenMoments.All[0]).AddGameWatchers().AddProofTrail(o => o.Enabled = true).BuildServiceProvider();
        // (The survival watch first: its own thread looks at her life while the flow is busy, cfcfbab3.)
        Assert.Equal([typeof(D2Dotnet.Automation.Survival.SurvivalWatch), typeof(Watchdog), typeof(HangProbe), typeof(IdleMonitor), typeof(ProofTrailWatcher)],
            provider.GetRequiredService<GameWatchers>().Watchers.Select(w => w.GetType()));
        var options = provider.GetRequiredService<ProofTrailOptions>();
        Assert.Equal((true, 3), (options.Enabled, options.Seconds));
    }
}
