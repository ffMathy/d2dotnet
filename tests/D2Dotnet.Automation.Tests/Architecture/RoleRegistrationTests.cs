using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Farming;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Extensions.DependencyInjection;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Architecture;

/// <summary>
/// Every role with one implementation is registered by its interface (.claude/rules/roles-and-registration.md, and stage 69's
/// step 24): the interface is the one instance of its class, a role registered before <c>AddD2Automation</c> reaches every
/// consumer that takes the interface, and a role interface left out of the registrations is a failure here, unless it is
/// one of <see cref="NotRegistered"/>, with its reason.
/// </summary>
public sealed class RoleRegistrationTests
{
    /// <summary>The role interfaces the library implements and does not register under their own name, and why.</summary>
    private static readonly Dictionary<Type, string> NotRegistered = new()
    {
        // Lists and chains: their members are several, in an order the registrations fix.
        [typeof(IInterjection)] = "the walk's chores, a fixed list of the Walker's registration",
        [typeof(IStuckHandler)] = "the ways out of a stall, the fixed StuckChain of the Walker's registration",
        [typeof(ITravelLeg)] = "the legs of a journey, a fixed list of the Traveler's registration",
        [typeof(ITravelLegSteps)] = "the same legs as routines (ITravelLeg's, which shipped): the Traveler's fixed list, as ITravelLeg",
        [typeof(IInterjectionSteps)] = "the same errands as routines (IInterjection's, which shipped): the Walker's fixed list, as IInterjection",
        [typeof(IWalkerSteps)] = "the walk as a routine (IWalker's, which shipped): the Walker, registered as IWalker",
        [typeof(IObjectUseSteps)] = "the use of an object as a routine (IObjectUse's, which shipped): the ObjectInteractor, registered as IObjectUse",
        [typeof(IStuckHandlerSteps)] = "the same ways out of a stall as routines (IStuckHandler's, which shipped): the Walker's fixed list, as IStuckHandler",
        [typeof(IWarpObstacleHandlerSteps)] = "the same obstacles as routines (IWarpObstacleHandler's, which shipped): the WarpTraveler's fixed list, as IWarpObstacleHandler",
        [typeof(IMonsterFightSteps)] = "the fight as a routine (IMonsterFight's, which shipped): the FightEngine, registered as IMonsterFight",
        [typeof(IFightTacticSteps)] = "a tactic as a routine (IFightTactic's, which shipped): the tactics of steps, registered as IFightTactic",
        [typeof(D2Dotnet.Automation.Town.ITownPortalTripsSteps)] = "the portal trips as routines (ITownPortalTrips', which shipped): the TownPortalService, registered as ITownPortalTrips",
        [typeof(D2Dotnet.Automation.Town.ITownVisitsSteps)] = "the town visit as a routine (ITownVisits', which shipped): the TownTasks, registered as ITownVisits",
        [typeof(D2Dotnet.Automation.Goals.IActivityPreparationSteps)] = "the preparation as routines (IActivityPreparation's, which shipped): the ActivityPreparation, registered as IActivityPreparation",
        [typeof(D2Dotnet.Automation.Activities.ITownTaskSteps)] = "a town task as a routine (ITownTask's, which shipped): the tasks are TownTasks' list, not registered",
        [typeof(D2Dotnet.Automation.Navigation.IWaypointActivationSteps)] = "the waypoint's activation as a routine (IWaypointActivation's, which shipped): the WaypointTraveler, registered as IWaypointActivation",
        [typeof(D2Dotnet.Automation.Town.ITownHealerSteps)] = "the healing in town as a routine (ITownHealer's, which shipped): the TownHealer, registered as ITownHealer",
        [typeof(D2Dotnet.Automation.Combat.IBossFightSteps)] = "the boss fight as a routine (IBossFight's, which shipped): the BossFighter, registered as IBossFight",
        [typeof(D2Dotnet.Automation.Combat.IBossTacticSteps)] = "a boss tactic as a routine (IBossTactic's, which shipped): the tactics are the BossFighter's list, not registered",
        [typeof(D2Dotnet.Automation.Activities.IActivitySteps)] = "an activity as a routine (IActivity's, which shipped): each quest, registered as IActivity",
        [typeof(D2Dotnet.Automation.Navigation.ITravelerSteps)] = "the journey as a routine (ITraveler's, which shipped): the Traveler, registered as ITraveler",
        [typeof(D2Dotnet.Automation.Session.INewGamesSteps)] = "the new game as a routine (INewGames', which shipped): the GameSessionManager, registered as INewGames",
        [typeof(D2Dotnet.Automation.Interaction.INpcTalkSteps)] = "the talk as a routine (INpcTalk's, which shipped): the NpcInteractor, registered as INpcTalk",
        [typeof(D2Dotnet.Automation.Navigation.ILevelExplorerSteps)] = "the exploring as a routine (ILevelExplorer's, which shipped): the LevelExplorer, registered as ILevelExplorer",
        [typeof(INearbyFightSteps)] = "the fight nearby as a routine (INearbyFight's, which shipped): the AreaClearer, registered as INearbyFight",
        [typeof(IWarpObstacleHandler)] = "what is in the way of a warp, a fixed list of the WarpTraveler's registration",
        [typeof(IBossTactic)] = "the boss tactics, a fixed list of the BossFighter's registration (an act's own are its quests')",
        [typeof(IFightTactic)] = "the tactics of a fight, a fixed list of the FightEngine's registration",
        [typeof(IAttackTactics)] = "what comes beside an attack, the fixed AttackTacticsChain of the SkillTableAttack's registration",
        [typeof(IAttackPreference)] = "a capability of an IAttackTactics, asked of the same chain",
        [typeof(IAttackByTarget)] = "a capability of the IAttackStrategy, asked of the one registered",
        [typeof(IHurtShare)] = "a capability of the IHurtCheck, asked of the one registered",
        [typeof(D2Dotnet.Automation.Town.IBeltUse)] = "a capability of the IRestockPlan, asked of the one registered",
        [typeof(IObjectTouch)] = "a capability of the IObjectUse, asked of the one registered",
        [typeof(IKeysBeside)] = "a capability of the IGameInput, asked of the one registered",
        [typeof(D2Dotnet.Automation.Steps.Commands.ITellsPanel)] = "a marker of a command, for its middleware: implemented by commands, not registered",
        [typeof(D2Dotnet.Automation.Steps.Commands.ITimed)] = "a marker of a command, for its middleware: implemented by commands, not registered",
        [typeof(IHeartbeatGuard)] = "the heartbeat's guards, a fixed list of the Heartbeat's registration",
        [typeof(IInterruptHandler)] = "the goal runner's handlers, GoalRunner.DefaultHandlers",
        [typeof(IGameLifecycleHandler)] = "what is done around a new game: registered as an IReadOnlyList",
        [typeof(IMobility)] = "her ways of moving: registered as an IReadOnlyList",
        [typeof(ITownTask)] = "the tasks of a town visit, TownTasks' own list",
        // Markers and kinds of activity: many, each made by the catalogue or the host.
        [typeof(IActivity)] = "an activity joins the goal as a PlacedActivity",
        [typeof(IQuestActivity)] = "a marker: the activities of the QuestCatalog that are a quest",
        [typeof(IFundsActivity)] = "a marker: the activity that farms gold, the host's PlacedActivity",
        [typeof(IDeferrableActivity)] = "a farm the game does without, put off rather than levelled for: the host's PlacedActivity",
        // Chosen where they are used, or optional.
        [typeof(IPositioning)] = "chosen by the build's way of fighting: the tactics take the RangedPositioning, melee and hammer ones their own",
        [typeof(IVisitedTown)] = "private to TownTasks: the visit under way, nothing but its routine asks it",
        [typeof(IPersistentStore)] = "the files under the stores, made by each store over the DataFolder",
        [typeof(ITargetObserver)] = "optional: the input itself, when it records (--record)",
        // The host's.
        [typeof(IGameInput)] = "the host's: the attached game's input (the library's own are none, and wrappers of one)",
    };

    private static readonly Assembly Library = typeof(IWalker).Assembly;

    [Fact]
    public void Every_role_interface_the_library_implements_is_registered()
    {
        var registered = Registrations().Select(d => d.ServiceType).ToHashSet();
        var missing = Roles().Where(r => !registered.Contains(r) && !NotRegistered.ContainsKey(r))
            .Select(r => $"{r.FullName} (implemented by {string.Join(", ", Implementations(r).Select(t => t.Name))})").ToList();
        Assert.True(missing.Count == 0, "Register each by its interface in AddD2Automation (TryAddRole), or list it in NotRegistered with the reason:\n" + string.Join("\n", missing));
    }

    [Fact]
    public void The_exceptions_are_still_exceptions()
    {
        var registered = Registrations().Select(d => d.ServiceType).ToHashSet();
        // (The host registers its input; here a stand-in is.)
        Assert.Empty(NotRegistered.Keys.Where(r => r != typeof(IGameInput) && registered.Contains(r)).Select(r => r.Name));
        Assert.Empty(NotRegistered.Keys.Except(Roles()).Select(r => r.Name));
    }

    public static TheoryData<Type, Type> Aliases() => new()
    {
        { typeof(ILevelPresets), typeof(ActMapCache) }, { typeof(IActMap), typeof(ActMapCache) }, { typeof(IWalkableGround), typeof(WorldGrid) },
        { typeof(INpcMenu), typeof(ShopService) }, { typeof(IQuestLogProof), typeof(QuestLogProof) }, { typeof(IRewardAnvil), typeof(QuestWeapons) },
        { typeof(IWeaponSwap), typeof(QuestWeapons) }, { typeof(IBeltRefill), typeof(BeltRefiller) }, { typeof(ICountessTargets), typeof(RunewordPlanner) },
        { typeof(ISocketBases), typeof(RunewordPlanner) },
        { typeof(IWalker), typeof(Walker) }, { typeof(ITraveler), typeof(Traveler) }, { typeof(IStraightWalk), typeof(WalkMobility) },
        { typeof(IWaypointActivation), typeof(WaypointTraveler) }, { typeof(INewGames), typeof(GameSessionManager) }, { typeof(IItemEvaluator), typeof(GearEvaluator) },
        { typeof(INearbyLoot), typeof(LootCollector) }, { typeof(IQuestLoot), typeof(LootCollector) }, { typeof(IPickupReach), typeof(LootCollector) },
        { typeof(IObjectUse), typeof(ObjectInteractor) }, { typeof(INpcTalk), typeof(NpcInteractor) }, { typeof(INpcDialogOpener), typeof(NpcInteractor) },
        { typeof(ITransmuter), typeof(HoradricCube) }, { typeof(IItemTransmuter), typeof(HoradricCube) }, { typeof(ITownPortalTrips), typeof(TownPortalService) }, { typeof(ITownPortalHere), typeof(TownPortalService) },
        { typeof(ITownHealer), typeof(TownHealer) }, { typeof(IMercenaryKindCheck), typeof(MercenaryService) }, { typeof(INearbyFight), typeof(AreaClearer) },
        { typeof(IPointSpender), typeof(PointSpender) },
    };

    [Theory]
    [MemberData(nameof(Aliases))]
    public void An_interface_is_the_one_instance_of_its_class(Type role, Type implementation)
    {
        using var provider = Provider(Registrations());
        Assert.Same(provider.GetRequiredService(implementation), provider.GetRequiredService(role));
        Assert.Same(provider.GetRequiredService(role), provider.GetRequiredService(role));
    }

    [Fact]
    public void Every_role_whose_class_is_registered_too_is_that_one_instance()
    {
        var registrations = Registrations();
        var types = registrations.Select(d => d.ServiceType).ToHashSet();
        using var provider = Provider(registrations);
        foreach (var role in Roles().Where(types.Contains))
        {
            var made = provider.GetRequiredService(role);
            if (types.Contains(made.GetType()))
                Assert.Same(provider.GetRequiredService(made.GetType()), made);
        }
    }

    [Fact]
    public void The_quests_panels_and_the_immunity_s_policy_are_the_library_s_own()
    {
        using var provider = Provider(Registrations());
        Assert.IsType<QuestPanels>(provider.GetRequiredService<IQuestPanels>());
        Assert.IsType<ProfileImmunityPolicy>(provider.GetRequiredService<IImmunityPolicy>());
    }

    [Fact]
    public void A_walker_registered_first_reaches_every_consumer_of_the_interface()
    {
        var mine = new StandingWalker();
        using var provider = Provider(Registrations(s => s.AddSingleton<IWalker>(mine)));
        Type[] consumers =
        [
            typeof(LootCollector), typeof(ObjectInteractor), typeof(NpcInteractor), typeof(LevelExplorer), typeof(SeamCrosser), typeof(WarpTraveler), typeof(StandingOnWarpObstacle),
            typeof(WaypointTraveler), typeof(ArcaneSanctuaryLeg), typeof(Traveler), typeof(CorpsePickup), typeof(QuestServices),
        ];
        var held = Held<IWalker>(provider);
        Assert.All(held, h => Assert.Same(mine, h.Role));
        Assert.Empty(consumers.Except(held.Select(h => h.By)).Select(t => t.Name));
        // (The boss tactics' rounds, which the two share.)
        Assert.Equal(2, held.Count(h => h.By.Name == "BossRounds"));
        Assert.Same(mine, provider.GetRequiredService<Lazy<IWalker>>().Value);
    }

    [Fact]
    public void A_replaced_role_reaches_the_quests_and_the_fight()
    {
        var (panels, policy, presets, menu) = (Stand<IQuestPanels>(), Stand<IImmunityPolicy>(), Stand<ILevelPresets>(), Stand<INpcMenu>());
        using var provider = Provider(Registrations(s => s.AddSingleton(panels).AddSingleton(policy).AddSingleton(presets).AddSingleton(menu)));
        AssertOnly(panels, typeof(ActQuestRoles));
        AssertOnly(policy, typeof(ImmuneTarget));
        AssertOnly(presets, typeof(QuestServices));
        AssertOnly(menu, typeof(IdentifyService), typeof(ActQuestRoles));

        void AssertOnly<T>(T mine, params Type[] by)
            where T : class
        {
            var held = Held<T>(provider);
            Assert.All(held, h => Assert.Same(mine, h.Role));
            Assert.Empty(by.Except(held.Select(h => h.By)).Select(t => t.Name));
        }
    }

    // A unit id is another unit in the next game: an item ignored, or marked to be sold, in one game was ignored, or sold, in a
    // later one. Every set and table by unit id the registered roles hold, given one, is empty once a game is entered.
    [Fact]
    public async Task What_is_kept_by_unit_id_is_forgotten_on_entering_a_game()
    {
        using var provider = Provider(Registrations());
        var kept = new List<(string Name, Func<int> Units)>();
        foreach (var type in Registrations().Where(d => d.Lifetime == ServiceLifetime.Singleton).Select(d => d.ServiceType).Where(t => t.Assembly == Library && t is { IsClass: true, ContainsGenericParameters: false }).Distinct())
        {
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
            {
                // (A question asked by unit id, a Func, keeps nothing.)
                if (!field.FieldType.IsGenericType || typeof(Delegate).IsAssignableFrom(field.FieldType) || field.FieldType.GetGenericArguments()[0] != typeof(UnitId) || field.GetValue(provider.GetRequiredService(type)) is not { } held)
                    continue;
                var name = $"{type.Name}.{field.Name}";
                if (held is IDictionary table)
                    table.Add(new UnitId(57), field.FieldType.GetGenericArguments()[1] is { IsValueType: true } value ? Activator.CreateInstance(value) : null);
                else
                    Assert.True(Assert.IsType<HashSet<UnitId>>(held).Add(new UnitId(57)), name);
                kept.Add((name, () => held is HashSet<UnitId> set ? set.Count : ((ICollection)held).Count));
            }
        }

        Assert.True(kept.Count >= 14, $"Only {kept.Count} found: {string.Join(", ", kept.Select(k => k.Name))}");

        foreach (var handler in provider.GetRequiredService<IReadOnlyList<IGameLifecycleHandler>>().Where(h => h.Order == 0))
            await handler.AfterEnteringAsync(new GameLifecycleContext(GameEntryKind.NewGame, Difficulty.Normal));

        Assert.Empty(kept.Where(k => k.Units() > 0).Select(k => k.Name));
    }

    // ---- What the tests are written with ----

    // The library's role interfaces: the public ones some public class of it implements.
    private static IEnumerable<Type> Roles() => Library.GetExportedTypes().Where(t => t.IsInterface && Implementations(t).Any());

    private static IEnumerable<Type> Implementations(Type role) => Library.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false } && role.IsAssignableFrom(t));

    // AddD2Automation over a stand-in for what the host registers (the attached game, its window and its input).
    private static ServiceCollection Registrations(Action<IServiceCollection>? first = null)
    {
        var game = new FakeGame();
        var services = new ServiceCollection();
        first?.Invoke(services);
        services.AddSingleton(new ActivityLog(new ActivityReporter(), new AutomationEventBus(), TextWriter.Null));
        services.AddSingleton(game.Reader).AddSingleton(game.Reader.Database)
            // (No act is generated here, and a generator needs the game's tables: one that only stands for it.)
            .AddSingleton((MapGenerator)RuntimeHelpers.GetUninitializedObject(typeof(MapGenerator)));
        services.AddSingleton(Stand<IGameInput>()).AddSingleton(Stand<IClientArea>()).AddSingleton(Stand<IScreenAim>()).AddSingleton(Stand<IAimCalibration>())
            .AddSingleton(Stand<IUnitTargeter>()).AddSingleton(Stand<IUnitClicks>()).AddSingleton(Stand<ISkillSelection>()).AddSingleton(Stand<IStopKey>())
            .AddSingleton(Stand<IStallWatch>()).AddSingleton(Stand<IScreenshots>());
        services.AddD2Automation();
        return services;
    }

    private static ServiceProvider Provider(IServiceCollection services) =>
        services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });

    // Every field of the provider's roles, and of what they are made of, that is a TRole (a Lazy or a Func of one asked).
    private static List<(Type By, TRole Role)> Held<TRole>(ServiceProvider provider)
        where TRole : class
    {
        var found = new List<(Type, TRole)>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var next = new Queue<object>();
        foreach (var type in Registrations().Where(d => d.Lifetime == ServiceLifetime.Singleton).Select(d => d.ServiceType).Where(t => t.Assembly == Library && !t.ContainsGenericParameters).Distinct())
        {
            if (provider.GetService(type) is { } role)
                next.Enqueue(role);
        }

        while (next.TryDequeue(out var at))
        {
            if (!seen.Add(at))
                continue;
            if (at is IEnumerable several and not string)
            {
                foreach (var one in several)
                {
                    if (one is not null && one.GetType().Assembly == Library)
                        next.Enqueue(one);
                }
            }

            if (at.GetType().Assembly != Library)
                continue;
            for (var type = at.GetType(); type is not null && type != typeof(object); type = type.BaseType)
            {
                foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (field.FieldType.IsPrimitive || field.FieldType.IsPointer || field.GetValue(at) is not { } value)
                        continue;
                    var role = field.FieldType == typeof(TRole) ? (TRole)value
                        : value is Lazy<TRole> late ? late.Value
                        : value is Func<TRole> ask ? ask()
                        : null;
                    if (role is not null)
                        found.Add((at.GetType(), role));
                    if (value.GetType().Assembly == Library || (value is IEnumerable and not string && value.GetType() is { IsValueType: false }))
                        next.Enqueue(value);
                }
            }
        }

        return found;
    }

    private static T Stand<T>()
        where T : class => DispatchProxy.Create<T, Nothing>();

    // A role that does nothing: every member answers its default.
    public class Nothing : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod!.ReturnType is { IsValueType: true } type && type != typeof(void) ? Activator.CreateInstance(type) : null;
    }

    private sealed class StandingWalker : IWalker
    {
        public Task WalkToAsync(MapGrid grid, Point target, int arriveWithin, bool fight, Func<bool>? until = null, string? what = null,
            CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
