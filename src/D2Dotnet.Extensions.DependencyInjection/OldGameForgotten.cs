using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Quests.Act4;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Extensions.DependencyInjection;

/// <summary>
/// What the process' roles keep by unit id, or for a map, forgotten on entering a new game (order 0): an item left lying or
/// marked to be sold in one game hid, or sold, the one with its id in a later one.
/// </summary>
/// <param name="services">The game's provider: each role is asked for when a game is entered, as some of them lead to the new games.</param>
internal sealed class OldGameForgotten(IServiceProvider services) : IGameLifecycleHandler
{
    /// <inheritdoc/>
    public int Order => 0;

    /// <inheritdoc/>
    public ValueTask BeforeLeavingAsync(GameLifecycleContext context, CancellationToken cancellationToken = default) => default;

    /// <inheritdoc/>
    public ValueTask AfterEnteringAsync(GameLifecycleContext context, CancellationToken cancellationToken = default)
    {
        services.GetRequiredService<LootCollector>().ForgetGame();
        services.GetRequiredService<ShrineUser>().ForgetGame();
        services.GetRequiredService<GoldHunt>().ForgetGame();
        services.GetRequiredService<TownTripCheck>().ForgetGame();
        services.GetRequiredService<StashService>().ForgetGame();
        services.GetRequiredService<ItemCrafter>().ForgetGame();
        services.GetRequiredService<WantedGuard>().ForgetGame();
        services.GetRequiredService<MercenaryTender>().ForgetGame();
        services.GetRequiredService<TargetBlacklist>().ForgetGame();
        services.GetRequiredService<Runaways>().ForgetGame();
        services.GetRequiredService<LifeShare>().ForgetGame();
        services.GetRequiredService<ShotsInFlight>().ForgetGame();
        services.GetRequiredService<ThreatTracker>().ForgetGame();
        services.GetRequiredService<MonsterMotionTracker>().ForgetGame();
        services.GetRequiredService<MonsterSightings>().ForgetGame();
        services.GetRequiredService<RaiserReach>().ForgetGame();
        services.GetRequiredService<CurseMarks>().ForgetGame();
        services.GetRequiredService<CorpseExplosionFollowUp>().ForgetGame();
        services.GetRequiredService<DeathTraps>().ForgetGame();
        services.GetRequiredService<NavigationMemory>().ForgetGame();
        services.GetRequiredService<DoorService>().ForgetGame();
        services.GetRequiredService<LevelExplorer>().ForgetGame();
        services.GetRequiredService<ChaosSanctuaryProgress>().ForgetGame();
        services.GetRequiredService<WalkedGround>().ForgetGame();
        services.GetRequiredService<EquipmentService>().ForgetGame();
        services.GetRequiredService<GearWearer>().ForgetGame();
        services.GetRequiredService<QuestServices>().BossLoot.ForgetGame();
        services.GetRequiredService<QuestServices>().BaalWaves.ForgetGame();
        services.GetRequiredService<BaseHunter>().ForgetGame();
        services.GetRequiredService<RestockService>().ForgetGame();
        services.GetRequiredService<DrainersInTheWay>().ForgetGame();
        services.GetRequiredService<D2Dotnet.Automation.Combat.StandInVain>().ForgetGame();
        services.GetRequiredService<StuckWatchdog>().ForgetGame();
        return default;
    }
}
