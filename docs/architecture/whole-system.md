# 10. The whole system

The types as they are. The README and `docs/explanation/layers.md` show the same diagram; `DocsTests` keeps the three alike and
fails on a type that is not there.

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
        subgraph L5["L5 Goals: what she is after"]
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
            PS["Persistence<br/>IPersistentStore, JsonFileStore"]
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
