# The layers

The automation is five layers in one package. Each uses the ones below it and never the ones above; a test
(`LayeringTests`) keeps it so.

```mermaid
flowchart TD
    G["Goals: what the character is after"] --> A["Activities: quests, town visits, levelling, farming"]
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

`Characters` (the profiles), `Diagnostics` and `Learned` (what the bot found out while it runs) serve every layer, and [`GameAgent`](xref:D2Dotnet.Automation.GameAgent) stands on top of them all.

## The whole system

The packages, the layers with their main types, and how they reach the game:

```mermaid
%%{init: {"flowchart": {"wrappingWidth": 420, "nodeSpacing": 25, "rankSpacing": 35, "subGraphTitleMargin": {"top": 5, "bottom": 20}}}}%%
flowchart TB
    subgraph SB["SampleBot (WHAT)"]
        P["Program, GoalHost<br/>the composition root"]
        G["SampleBotServices, BotOptions<br/>every quest of each difficulty in turn<br/>GoldFarmRun when broke, BossRun at the Countess"]
    end

    subgraph DI["D2Dotnet.Extensions.DependencyInjection"]
        ADD["AddD2Automation, AddCharacterProfiles,<br/>AddGameEntrance, AddGameWatchers"]
        SC["CurrentGame, GameScopeFactory:<br/>one GameScope per game"]
    end

    subgraph AUTO["D2Dotnet.Automation (HOW)"]
        AG["GameAgent: the library behind one object, for scripts"]
        subgraph L5["L5 Goals: what the character is after"]
            GR["QuestRunner, GoalRunner"]
            GR --> GL["IGoal,<br/>made by Goals"]
            GR --> SEL["IActivitySelector,<br/>IRequiredLevelPolicy"]
            GR --> IH["IInterruptHandler<br/>chain"]
        end
        subgraph L4["L4 Activities: one thing to do"]
            Q["Quests, Act1 to Act5<br/>QuestActivity, QuestSteps,<br/>each act's IBossTactic"]
            TR["Town visits<br/>TownRoutine, ITownTask"]
            LV["LevellingActivity, RespecActivity,<br/>RewardsActivity, CollectWaypointsActivity,<br/>ObtainRunewordActivity"]
            FR["Farming<br/>GoldFarmRun, BossRun,<br/>IFundsRequests"]
            Q ~~~ LV
            TR ~~~ FR
        end
        subgraph L3["L3 Actions: how it is done"]
            CMB["Combat<br/>FightEngine, IFightTactic, IAttackStrategy,<br/>ITargetSelector, IPositioning, BossFighter,<br/>IBuffStrategy, ISummonStrategy"]
            MOV["Movement: IMobility<br/>WalkMobility, TeleportMobility,<br/>BladeWarpMobility, LeapMobility"]
            NAV["Navigation<br/>ITraveler, IWalker, IInterjection,<br/>IStuckHandler, WarpTraveler"]
            SUR["Survival<br/>ISurvivalPolicy, PotionDrinker,<br/>PerilWatch, SurvivalWatch, Retreat, DeathRecovery"]
            TWN["Town and Items<br/>ShopService, StashService, MercenaryService,<br/>HoradricCube, IItemEvaluator, RunewordPlanner"]
            SES["Session, Build, Interaction<br/>GameSessionManager, PointSpender,<br/>NpcInteractor, LootCollector"]
            CMB ~~~ SUR
            MOV ~~~ TWN
            NAV ~~~ SES
        end
        subgraph L2["L2 Steps: one click, key or cast"]
            IN["IGameInput, IUnitTargeter,<br/>IInputHook"]
            SK["ISkillCaster,<br/>ISkillHotkeys"]
            PN["Panels: InventoryPanel, StashPanel,<br/>VendorPanel, WaypointPanel, NpcDialog"]
        end
        subgraph L1["L1 World: the game as read"]
            GS["IGameState:<br/>pure reads"]
            HB["IHeartbeat,<br/>IHeartbeatGuard"]
            CK["IGameClock:<br/>every wait"]
            WG["WorldGrid, ActMapCache,<br/>IWaypointRegistry, ThreatTracker"]
        end
        subgraph X["Beside every layer"]
            CH["Characters<br/>CharacterProfile, one per class"]
            DG["Diagnostics<br/>IAutomationEvents, IActivityReporter,<br/>ProofTrail, Watchdog, HangProbe, IdleMonitor"]
            PS["Learned<br/>FoughtKinds, StrikeShares,<br/>QuestProgress, LearnedClicks"]
            CH ~~~ DG ~~~ PS
        end
        AG --> L5
        L5 --> L4 --> L3 --> L2 --> L1
        L3 -. reads .-> CH
    end

    subgraph WIN["D2Dotnet.Automation.Windows"]
        GA["GameAttachment:<br/>the game found or started, and hooked"]
        MT["MemoryUnitTargeter,<br/>HoveredUnitOverride"]
        WM["WindowMessageInput,<br/>GameWindow"]
        HK["InputHook:<br/>hooks inside the game"]
        GA --> HK
        MT ~~~ WM
    end

    subgraph CORE["D2Dotnet (facts, no dependencies)"]
        F["Files and Data<br/>GameInstall, GameDatabase,<br/>SkillTraits, RunewordCatalog"]
        M["Maps<br/>MapGenerator,<br/>GeneratedAct, MapGrid"]
        R["Memory<br/>GameProcess, GameReader,<br/>GameOffsets"]
        GM["Game<br/>GameSnapshot, ItemGrid,<br/>MonsterTraits, GearValue"]
        F ~~~ R
        M ~~~ GM
    end

    OV["D2Dotnet.Overlay<br/>OverlayHost, IOverlayContributor"]
    TL["D2Dotnet.Tools<br/>d2dotnet data, map, probe, re, run"]
    GAME[("Diablo II: Resurrected<br/>process and window")]

    G --> P
    P --> DI
    DI -- registers --> AUTO
    DG --> OV
    L1 --> CORE
    L2 -. implemented by .-> WIN
    TL --> WIN
    R -- reads --> GAME
    WIN -- plays --> GAME
```

## Asking upward

Sometimes a lower layer needs what a higher one does: a panel needs an NPC's dialog open, a walk needs a pack fought. It
does not reach up. It declares a small interface in its own layer ([`INpcDialogOpener`](xref:D2Dotnet.Automation.Steps.Panels.INpcDialogOpener), [`INearbyFight`](xref:D2Dotnet.Automation.Combat.INearbyFight)), which the higher one
implements. That is why many role interfaces have one or two members: each is exactly what one consumer asks.

## Roles

A *role* is an interface with a default. `AddD2Automation` registers every default with `TryAdd`, so a registration made
before it wins. How far that reaches depends on the role, and each interface's remarks say it:

- **Most are replaced by their interface**, and every consumer takes yours: the policies, the strategies.
- **Some only in part**: a few services use more of a class than its interface has and keep the library's. Registering the
  class itself, made with your parts, reaches those too.
- **Two are lists**, replaced whole: their ways of moving (`IReadOnlyList<IMobility>`) and what is done round a new game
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

Units are never searched for on the screen. The unit the character acts on is written into the game as the one under the cursor while
the click goes, so the click lands wherever the cursor is.
