# The layers

The automation is five layers in one package. Each uses the ones below it and never the ones above; a test
(`LayeringTests`) keeps it so.

```mermaid
flowchart TD
    G["Goals: what she is after"] --> A["Activities: quests, town visits, levelling, farming"]
    A --> X["Actions: moving, fighting, surviving, shopping"]
    X --> S["Steps: one click, key or cast"]
    S --> W["World: the game as read, the clock, the heartbeat"]
    W --> L["D2Dotnet: files, maps, memory"]
```

| Layer | Namespaces | Examples |
| --- | --- | --- |
| Goals | `Goals` | [`GoalRunner`](xref:D2Dotnet.Automation.Goals.GoalRunner), [`IGoal`](xref:D2Dotnet.Automation.Goals.IGoal), [`IActivitySelector`](xref:D2Dotnet.Automation.Goals.IActivitySelector) |
| Activities | `Activities`, `Quests`, `Farming` | [`IActivity`](xref:D2Dotnet.Automation.Activities.IActivity), [`QuestActivity`](xref:D2Dotnet.Automation.Quests.QuestActivity), [`TownRoutine`](xref:D2Dotnet.Automation.Activities.TownRoutine) |
| Actions | `Movement`, `Navigation`, `Interaction`, `Combat`, `Survival`, `Town`, `Items`, `Session`, `Build` | [`IWalker`](xref:D2Dotnet.Automation.Navigation.IWalker), [`FightEngine`](xref:D2Dotnet.Automation.Combat.FightEngine), [`ISurvivalPolicy`](xref:D2Dotnet.Automation.Survival.ISurvivalPolicy) |
| Steps | `Steps`, `Steps.Panels` | [`IUnitTargeter`](xref:D2Dotnet.Automation.Steps.IUnitTargeter), [`ISkillCaster`](xref:D2Dotnet.Automation.Steps.ISkillCaster), [`IGameInput`](xref:D2Dotnet.Automation.Steps.IGameInput) |
| World | `World` | [`IGameState`](xref:D2Dotnet.Automation.World.IGameState), [`IGameClock`](xref:D2Dotnet.Automation.World.IGameClock), [`IHeartbeat`](xref:D2Dotnet.Automation.World.IHeartbeat) |

`Characters` (the profiles), `Diagnostics` and `Persistence` serve every layer, and [`GameAgent`](xref:D2Dotnet.Automation.GameAgent) stands on top of them all.

## The whole system

The packages, the layers with their main types, and how they reach the game:

```mermaid
flowchart TB
    subgraph SB["SampleBot (WHAT)"]
        P["Program, GoalHost<br/>composition root"]
        G["SampleBotServices<br/>the goal: every quest of the difficulty, then the next<br/>GoldFarmRun when broke, BossRun at the Countess"]
        O["BotOptions"]
    end

    subgraph DI["D2Dotnet.Extensions.DependencyInjection"]
        ADD["AddD2Automation, AddCharacterProfiles,<br/>AddGameEntrance, AddGameWatchers, AddProofTrail"]
        SC["CurrentGame, GameScopeFactory:<br/>one GameScope per game"]
    end

    subgraph AUTO["D2Dotnet.Automation (HOW)"]
        direction TB
        AG["GameAgent: every method behind one object, for scripts"]
        subgraph L5["L5 Goals"]
            GR["QuestRunner, GoalRunner"] --> GL["IGoal, made by Goals"]
            GR --> SEL["IActivitySelector"]
            GR --> IH["IInterruptHandler chain"]
            GR --> LVL["IRequiredLevelPolicy"]
        end
        subgraph L4["L4 Activities"]
            Q["Quests, Act1 to Act5:<br/>QuestActivity, QuestSteps, the act's IBossTactic"]
            TR["TownRoutine, ITownTask"]
            LV["LevellingActivity, RespecActivity, RewardsActivity,<br/>CollectWaypointsActivity, ObtainRunewordActivity"]
            FR["Farming: GoldFarmRun, BossRun, IFundsRequests"]
        end
        subgraph L3["L3 Actions"]
            NAV["Navigation: ITraveler, IWalker, IInterjection,<br/>IStuckHandler, WarpTraveler"]
            MOV["Movement: IMobility<br/>WalkMobility, TeleportMobility, BladeWarpMobility, LeapMobility"]
            CMB["Combat: FightEngine, IFightTactic, IAttackStrategy, ITargetSelector,<br/>IPositioning, BossFighter, IBuffStrategy, ISummonStrategy"]
            SUR["Survival: ISurvivalPolicy, PotionDrinker, Retreat, DeathRecovery"]
            TWN["Town and Items: ShopService, StashService, RepairService,<br/>MercenaryService, HoradricCube, IItemEvaluator, RunewordPlanner"]
            SES["Session: GameSessionManager, GameEntrance<br/>Build: PointSpender, Interaction: NpcInteractor, LootCollector"]
        end
        subgraph L2["L2 Steps"]
            IN["IGameInput, IUnitTargeter, IInputHook"]
            SK["ISkillCaster, ISkillHotkeys"]
            PN["Panels: InventoryPanel, StashPanel, VendorPanel,<br/>WaypointPanel, CubePanel, NpcDialog"]
        end
        subgraph L1["L1 World"]
            GS["IGameState: pure reads"]
            HB["IHeartbeat, IHeartbeatGuard"]
            CK["IGameClock: every wait"]
            WG["WorldGrid, ActMapCache,<br/>IWaypointRegistry, ThreatTracker"]
        end
        CH["Characters: CharacterProfile, one per class"]
        DG["Diagnostics: IAutomationEvents, IActivityReporter,<br/>ProofTrail, Watchdog, HangProbe, IdleMonitor"]
        PS["Persistence: IPersistentStore, JsonFileStore"]
        AG --> L5
        L5 --> L4 --> L3 --> L2 --> L1
    end

    subgraph WIN["D2Dotnet.Automation.Windows"]
        GA["GameAttachment: the game found or started, and hooked"]
        HK["InputHook: hooks inside the game"]
        WM["WindowMessageInput"]
        MT["MemoryUnitTargeter, HoveredUnitOverride"]
        GW["GameWindow, ProcessMemoryWriter, ProcessTuning"]
    end

    subgraph CORE["D2Dotnet (facts, no dependencies)"]
        F["Files and Data: GameInstall, GameDatabase, Localization,<br/>TownNpcs, CubeRecipes, SkillTraits, RunewordCatalog"]
        M["Maps: MapGenerator, GeneratedAct, MapGrid"]
        R["Memory: GameProcess, GameReader, GameOffsets"]
        GM["Game: GameSnapshot, ItemGrid, MonsterTraits, GearValue"]
    end

    OV["D2Dotnet.Overlay<br/>OverlayHost, IOverlayContributor"]
    TL["D2Dotnet.Tools<br/>d2dotnet data, map, probe, re, run"]
    GAME[("Diablo II: Resurrected<br/>process and window")]

    O --> P
    P --> ADD
    P --> GA
    G --> GL
    G --> FR
    ADD -- registers --> AUTO
    SC -- picks --> CH
    CMB -. reads .-> CH
    MOV -. reads .-> CH
    DG --> OV
    IN -. implemented by .-> WIN
    GS --> R
    WG --> M
    TWN --> GM
    L1 --> CORE
    GA --> HK
    HK --> GAME
    WM --> GAME
    MT --> GAME
    R --> GAME
    TL --> WIN
    TL --> AUTO
```

## Asking upward

Sometimes a lower layer needs what a higher one does: a panel needs an NPC's dialog open, a walk needs a pack fought. It
does not reach up. It declares a small interface in its own layer ([`INpcDialogOpener`](xref:D2Dotnet.Automation.Steps.Panels.INpcDialogOpener), [`INearbyFight`](xref:D2Dotnet.Automation.Combat.INearbyFight)), which the higher one
implements. That is why many role interfaces have one or two members: each is exactly what one consumer asks.

## Roles

A *role* is an interface with a default. `AddD2Automation` registers every default with `TryAdd`, so a registration made
before it wins. How far that reaches depends on the role, and each interface's remarks say it:

- **Most are replaced by their interface**, and every consumer takes yours: the policies, the strategies, the stores.
- **Some only in part**: a few services use more of a class than its interface has and keep the library's. Registering the
  class itself, made with your parts, reaches those too.
- **Two are lists**, replaced whole: her ways of moving (`IReadOnlyList<IMobility>`) and what is done round a new game
  (`IReadOnlyList<IGameLifecycleHandler>`).
- **Fixed lists live inside one class**: the rules of a fight, the ways out of a stall, the boss tactics, the tasks of a
  town visit. To add to one, register the class that holds it ([`FightEngine`](xref:D2Dotnet.Automation.Combat.FightEngine), [`Walker`](xref:D2Dotnet.Automation.Navigation.Walker), [`BossFighter`](xref:D2Dotnet.Automation.Combat.BossFighter), [`TownRoutine`](xref:D2Dotnet.Automation.Activities.TownRoutine)) with
  your list.
- **An activity** joins the goal as a [`PlacedActivity`](xref:D2Dotnet.Automation.Goals.PlacedActivity), and the goal itself is an [`IGoal`](xref:D2Dotnet.Automation.Goals.IGoal).

## Why the input is its own package

`D2Dotnet.Automation` runs on any system: it sends input only through [`IGameInput`](xref:D2Dotnet.Automation.Steps.IGameInput) and [`IUnitTargeter`](xref:D2Dotnet.Automation.Steps.IUnitTargeter). The Windows package
implements them with window messages and a hook inside the game, so the game plays in the background while you keep the mouse
and keyboard. No code in the repository may call an API that moves the real pointer, types or takes the focus; an analyzer
fails the build on it.

Units are never searched for on the screen. The unit she acts on is written into the game as the one under the cursor while
the click goes, so the click lands wherever the cursor is.
