# 4. The public API a bot writer sees

> Built so far (stage 69): `AddD2Automation`, `AddCharacterProfile(s)`, `AddWindowsGameInput` (it takes the hook of an
> attached game), the `GameAgent`, the quests and every role interface. A role is replaced by registering one's own before
> `AddD2Automation` (all its registrations are `TryAdd`). Which registration to make depends on the role:
>
> - **By its interface.** Every role interface the library implements is registered (`RoleRegistrationTests` fails on one
>   left out), and reaches every consumer that takes it. The policies and strategies have no other name, so one's own is the
>   only one there is: `ISurvivalPolicy`, `IRestockPlan`, `IStashPolicy`, `IPickupPolicy`, `IImmunityPolicy`,
>   `ITargetSelector`, `IBuffStrategy`, `ISummonStrategy`, `ILevellingPlan`, `IRequiredLevelPolicy`, `IQuestPanels`,
>   `IWalkState`, `IPlayerGrid`, `IHopRest`, `ILevellingQuests` and the stores. So are, though their class is registered too, the ones nobody asks by
>   class: `IAttackStrategy`, `IHurtCheck`, `IMonsterFight`, `IBossFight`, `INearbyFight`, `IMovement`,
>   `ILevellingAreaSelector`, `IActivitySelector`, `IActivityPreparation`, `IObjectUse`, `INpcTalk`, `INpcDialogOpener`,
>   `ITownHealer`, `ITownVisits`, `ITransmuter`, `IWeaponSwap`, `IRewardAnvil`, `IPointSpender`, `ISpotDescriber`,
>   `IQuestLogProof`, `ICountessTargets`, `ISocketBases`, `IImbueBases`, `IActMap`, `ILevelPresets`, `IWalkableGround`, `IGameClock`,
>   `ICarriedItems`, `ICursorClearer`, `IRoomMaker`, `ICorpsePickup`, `IManaTopUp`, `INearbyObjects`, `IObjectReach`,
>   `IWaypointRegistry`, `IWaypointMenu`, `ICinematics`, `IAreaTransitionWaiter`, `ISkillHotkeys`, `ISkillCaster`.
>   (One class under two interfaces, such as the attack's `IAttackStrategy` and `IHurtCheck`, is replaced under both.)
> - **By its interface, in part.** A few services use more of a class than its interface has, and keep the library's own:
>   `IWalker` (not the walk's own `WalkMobility`, `WalkState` and the overlay's route), `ITraveler` (not `WalkState`),
>   `IStraightWalk` (not the `Walker`), `IWaypointActivation` (not the legs that travel by waypoint), `INewGames` (not the
>   run's preparation), `IItemEvaluator` (not what asks of the mercenary's gear, the sets, the bases or the strength aimed
>   at), `INpcMenu` (not the services that buy and sell), `IBeltRefill` (not the town's filling of the belt), `IPackOpener` (not
>   the attack's own Meteor), the pick-up's `INearbyLoot`, `IQuestLoot` and `IPickupReach`, `ITownPortalTrips` and
>   `ITownPortalHere`, `IMercenaryKindCheck`, `IRepairBudget`, `ILevellingProgress`, `ILevelExplorer`, `IFieldUpkeep`,
>   `IGameState` and `IHeartbeat`.
> - **By its concrete type.** To reach those services too, the class itself is registered first (`Walker`, `GearEvaluator`,
>   `ShopService`, `LootCollector`...), made with one's own parts: the interfaces are aliases of that one instance. The
>   services without a role interface (`FieldMode`, `MonsterQueries`, `StashService`, `SellPolicy`...) and the options
>   records have only this way. These classes are sealed, so it changes what they are made with, not what they do.
> - **As a list.** The mobilities (`IReadOnlyList<IMobility>`) and what is done around a new game
>   (`IReadOnlyList<IGameLifecycleHandler>`) are one registration each, replaced whole; an activity joins the goal as a
>   `PlacedActivity`, and the goal is an `IGoal` registration.
> - **Not from outside, yet.** Fixed lists inside the registrations: the walk's chores (`IInterjection`), the ways out of a
>   stall (`IStuckHandler`), the legs of a journey (`ITravelLeg`), what is in the way of a warp (`IWarpObstacleHandler`),
>   the fight tactics (`IFightTactic`), what comes beside an attack (`IAttackTactics`), the boss tactics (`IBossTactic`),
>   the heartbeat's guards (`IHeartbeatGuard`), the interrupt handlers (`IInterruptHandler`) and a visit's tasks
>   (`ITownTask`). Another list means registering the class that holds it (`Walker`, `Traveler`, `WarpTraveler`,
>   `FightEngine`, `SkillTableAttack`, `BossFighter`, `Heartbeat`, `GoalRunner`, `TownRoutine`). `IVisitedTown` is private to `TownTasks`:
>   the visit under way, which nothing but its own routine asks.
>
> The samples below are compiled (`docs/samples`; `DocsTests` holds this section to it). The `Add...<T>` helpers and `AddGoal`
> first planned here were not built: the registrations above do what they were for.

## 4.1 A whole bot for any class

```csharp
using var game = GameInstall.Open(@"C:\Program Files (x86)\Diablo II Resurrected");
using var log = new RunLog(Console.Out);
using var attached = GameAttachment.Attach(new() { InstanceName = "MyBot" }, game.Data,
    new DataFolder(DataFolder.DefaultPath()), log.Activity, log.Loggers);
if (attached is null)
    return 1; // (the console says why: another bot running, no game, no hook)

using var bot = new ServiceCollection()
    .AddRunLog(log).AddD2Dotnet(game).AddAttachedGame(attached)
    .AddSingleton(new ClockOptions { BeatOnWait = true })
    .AddD2Automation().AddCharacterProfiles().AddGameEntrance()
    .BuildServiceProvider();

if (await bot.GetRequiredService<GameEntrance>().EnterAsync(cancellationToken) is null)
    return 1;
bot.GetRequiredService<CurrentGame>().OpenGameScope();
using var safePoints = bot.GetRequiredService<IGameClock>().BeatOn(bot.GetRequiredService<WaitHeartbeat>());
try
{
    await bot.GetRequiredService<QuestRunner>().RunAsync(cancellationToken: cancellationToken);
}
catch (AutomationStoppedException stopped) // (End pressed, or the run gave up: it says why)
{
    Console.WriteLine(stopped.Message);
    return 2;
}
```

([Getting started](../getting-started.md) has the `using` lines and what each step does.) A bot that runs in a Generic Host wraps
this in a `BackgroundService`, as the SampleBot's `GoalHost` does (`src/SampleBot/GoalHost.cs`, section 9).

## 4.2 The easy methods: `GameAgent`

`GameAgent` is a facade grouped by noun, so the methods can be found by typing `agent.`. It is resolved from the
game's provider.

```csharp
GameAgent agent = bot.GetRequiredService<GameAgent>();             // (the provider of section 4.1)

await agent.Travel.ToAsync(AreaId.BlackMarsh, ct);                 // waypoint, portal, warps or walking
await agent.Travel.WalkToAsync(MonsterId.Akara, ct);               // an NPC, by who it is
await agent.Npcs.TalkToAsync(MonsterId.Akara, ct);                 // travels to her town if needed
await agent.Combat.ClearAreaAsync(radius: 20, ct);
await agent.Combat.KillAsync(MonsterId.BloodRaven, ct);            // the IBossTactic for this boss and build
await agent.Items.PickUpNearbyAsync(range: 15, ct);
await agent.Town.PortalHomeAsync(ct);
await agent.Town.VisitAsync(TownVisitProfile.Full, ct);            // heal, identify, sell, stash, restock...
await agent.Town.PortalBackAsync(ct);                              // through the portal she came home by
RunewordPlan? plan = agent.Runewords.Best();                       // best makeable for what she owns
await agent.Runewords.ObtainAsync("Insight", forMercenary: true, ct);
await agent.Runewords.ObtainBestAsync(ct);
await agent.Quests.CompleteAsync(QuestId.Act1SistersBurialGrounds, ct);
await agent.Acts.CompleteAsync(ActId.Act2, cancellationToken: ct); // every quest of the act, in order
await agent.Session.NewGameAsync(Difficulty.Nightmare, ct);
MainPlayer me = agent.State.Player;                                // pure read, no side effects
```

Each method is a thin call into an L3 service or an L4 activity, so it uses the same code the goal runner uses.
Every method may throw an `AutomationInterruptedException`. A caller outside a `GoalRunner` gets the same handlers
by calling `agent.RunAsync(activity, ct)`, which runs the interrupt chain (section 7).

## 4.3 Writing a quest

```csharp
/// <summary>Radament killed in the sewers, then Atma told.</summary>
public sealed class RadamentsLairMyWay(QuestServices services) : QuestActivity(services)
{
    public override QuestId Quest => QuestId.Act2RadamentsLair;

    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.Atma];

    public override int MinimumLevel(ActivityContext context) => 14;

    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) =>
        q.Steps
            .Travel(AreaId.SewersLevel3Act2)
            .KillBoss(MonsterId.Radament, required: true)
            .PickUp()
            .Proof("Radament dead")
            .DeliverTo(MonsterId.Atma, done: () => IsDone(q.Context))
            .RunAsync(cancellationToken);
}
```

The steps of `QuestSteps` replace the three copies of fetch-from-a-container (`FetchQuestItem`, `KhalimPartQuest`,
`Act3.FetchFrom`) and the hand-written visit-every-preset loops. A whole quest of a common shape is a class the library has:

```csharp
/// <summary>The Horadric Cube fetched from its chest in the Halls of the Dead: a shape the library has.</summary>
public sealed class TheCubeMyWay(QuestServices services)
    : FetchQuest(services, QuestId.Act2TheHoradricStaff, AreaId.HallsOfTheDeadLevel3, ObjectId.HoradricCubeChest, ItemId.HoradricCube)
{
    public override bool IsDone(ActivityContext context) => Services.HasItem(ItemId.HoradricCube);
}
```

## 4.4 Injecting a strategy

Everything is registered before `AddD2Automation`, which keeps what is there (a profile after `AddCharacterProfiles`):

```csharp
public static IServiceCollection AddMyChoices(this IServiceCollection services) => services
    .AddSingleton(new SurvivalOptions { HardestBlow = new(Normal: 15, Nightmare: 30, Hell: 40) })   // a policy's numbers
    .AddSingleton<ISurvivalPolicy, CarefulSurvival>()      // a role, by its interface
    .AddMyBossTactics()                                    // a list one class holds: the BossFighter, with yours in it
    .AddMyTownVisits()                                     // the town visits with a task of one's own
    .AddMyQuest()                                          // a PlacedActivity: a quest of one's own in the goal
    .AddD2Automation()                                     // the library's, for what is not registered yet
    .AddCharacterProfiles()
    .AddCharacterProfile(ClassProfiles.BlizzardSorceress); // a build: the last one of a class is the one played
```

A role of one's own takes what it needs in its constructor, the library's default included:

```csharp
/// <summary>The library's survival, and out of a game at half her life whatever it says.</summary>
public sealed class CarefulSurvival(SurvivalOptions options, GameDatabase data) : ISurvivalPolicy
{
    private readonly DefaultSurvivalPolicy _rules = new(options, data);

    public SurvivalDecision Evaluate(SurvivalContext context) => context.Life < 50 && context.Difficulty == Difficulty.Hell
        ? new SurvivalDecision(SurvivalAction.LeaveGame, "half her life gone in Hell")
        : _rules.Evaluate(context);
}
```
