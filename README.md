![D2Dotnet: Diablo II: Resurrected for .NET](docs/images/cover.webp)

A .NET library that reads Diablo II: Resurrected's files, generates its maps, reads the running game, and plays it: every
quest of the five acts, in the background, while you keep your mouse and keyboard.

> [!CAUTION]
> Do not use this online. On Battle.net it will most likely get your account banned at once. Use it only offline, in
> single player, where no other player can be hurt or cheated.

## See it play

**A fight in Tal Rasha's Tomb:** Meteors on the pack, Teleports out of reach, and a word over their head for each decision.

<a href="docs/videos/fight.webm"><img src="docs/images/fight.webp" width="100%" alt="The character drops Meteors on the undead round them, teleports out of their reach, and fights on"></a>

**Two runewords made:** Hearth, then Lore, rune by rune. (Pictures a few seconds apart.)

<a href="docs/videos/runeword.webm"><img src="docs/images/runeword.webp" width="100%" alt="In the inventory, runes are put into a helm one by one until the runeword is made"></a>

<sub>The [SampleBot](src/SampleBot/README.md) playing a level 65 Sorceress in Nightmare, with the game's window in the
background. A click on a clip opens it as video.</sub>

## What the character does

- **Plays** every quest of the five acts in each difficulty, and levels where a minute gives the most experience of the
  places safe for them (Baal's waves, once the character reaches them; the Countess too, for their runes, where the character levels in the
  Tower Cellar).
- **Judges** every monster, pack and area against their own stats by the game's tables, learns from what packs really took,
  and leaves the monsters immune to them to their mercenary (after a Lower Resist from their wand, or fought with a skill of another
  element, where their build has one).
- **Fights** with the skill that does most to each target, area skills where a pack will be, cooldowns and cast times read
  from the game.
- **Stays alive**: their life looked at every 50 ms in every wait, potions by what the character loses a second, and any pick-up or
  chest broken off the moment their life falls fast or a danger comes near; a flight out of the game called off at the
  menu only when their life really is higher than when the character chose to leave.
- **Gears up**: one outfit planner for them and their mercenary, outfits taken from the stash whole (the stash lent as a
  buffer for the room), charms only as many as leave a 4x4 block of the bag free, the runewords the guides pick for
  their build first, cast speed weighed by the frames it saves, cube crafts, gambling, and stat points only where their
  gear needs them.

More in [How the character plays](docs/explanation/how-the-character-plays.md).

## The panel says why

![In Harrogath: what the character does and why, the bot's hotkeys, the map with the smith beside the character, their skills, their gear and their bag over the game](docs/images/town.webp)

![The bot's panels: what the character does and why, their figures and resistances, the bot's hotkeys, their skills, what they and the mercenary wear, their bag, the belt with the rows the game does not show, the wishlist, and the map](docs/images/panels.webp)

A card at the top of the screen's middle, under the name of the monster the character aims at, shows what the character is at as a tree of
tasks, up to ten levels deep (it grows downwards only, so the cards on the sides never move with it): the quest at the top, each task inside it a
step further in (a trip to level, a fight, a reason to turn back), joined by a line drawn down from each to the next,
and at the tip the step the character takes now. A task shows its headline only ("gold to spare", "levelling to 30"), wrapped rather
than cut off; the whole reason is in the log. Every picture on
it is the game's own, read from its files as it runs. Under a quest, the line of the game's own quest log for the step the character is on (“Kill Duriel”, “Talk to
Jerhyn”), for every quest.

Over the game itself: a line from them to each target the character aims at, one for their bolts, one for their blows and one for their
area skills, with the skill's own icon from the game at its end.

![The Jail, the minimap in the top right corner: the way ahead with the character at one end of it and the destination at the other, the monsters with their names, a champion among them, and the portal left standing](docs/images/minimap.webp)

In the top right corner of the game, see-through, the minimap: the whole level from the game's seed, its exits, waypoint,
shrines and chests, every monster as soon as it is read, each kind with its name, the character, and the way they walk
(white) or teleport (violet), as large as it goes with both the character and the way's end in sight.

## The maps, from the seed alone

![The Jail, Dry Hills, Lut Gholein and the Arcane Sanctuary, drawn from a map seed, with the way through and the waypoints](docs/images/maps.webp)

<sub>The Jail, Dry Hills, Lut Gholein and the Arcane Sanctuary, as generated from a seed: the way through (violet) and the
waypoints (blue). No game has to run for it.</sub>

```csharp
using var game = GameInstall.Open(@"C:\Program Files (x86)\Diablo II Resurrected");
GeneratedAct act = game.Maps.Generate(seed: 0x3607656c, Difficulty.Hell, ActId.Act2);
Console.WriteLine($"Tal Rasha's true tomb is {act.StaffTomb}.");
```

## Tell the bot what to do

```csharp
/// <summary>Three runs at Andariel, a new game each, sold up between them.</summary>
public static async Task AndarielRunsAsync(GameAgent agent, CancellationToken cancellationToken)
{
    for (var run = 0; run < 3; run++)
    {
        await agent.Town.VisitAsync(TownVisitProfile.Full, cancellationToken);
        await agent.Travel.ToAsync(AreaId.CatacombsLevel4, cancellationToken);
        await agent.Combat.KillAsync(MonsterId.Andariel, cancellationToken);
        await agent.Items.PickUpNearbyAsync(cancellationToken: cancellationToken);
        if (!await agent.Town.PortalHomeAsync(cancellationToken))
            await agent.Travel.ToAsync(agent.State.Town, cancellationToken);
        await agent.Session.NewGameAsync(agent.State.Difficulty, cancellationToken);
    }
}
```

The whole program around it, a bot that plays the quests by itself, is in [Getting started](docs/getting-started.md).
Or run the one that is here:

```bash
dotnet run -c Release --project src/SampleBot                  # plays; End stops it
dotnet run -c Release --project src/SampleBot -- --plan        # only lists the quests and their state
```

## Make it yours

| To change | Write | Guide |
| --- | --- | --- |
| How the character attacks | an `IAttackStrategy` | [Inject an attack strategy](docs/how-to/attack-strategy.md) |
| Their class and build | a `CharacterProfile` | [Add a class profile](docs/how-to/class-profile.md) |
| How a boss is beaten | an `IBossTactic` | [Add a boss tactic](docs/how-to/boss-tactic.md) |
| What the character does in town | an `ITownTask` | [Add a town task](docs/how-to/town-task.md) |
| What the character is after | a `QuestActivity` | [Write a quest](docs/how-to/quest.md) |

There are over a hundred such [roles](docs/explanation/layers.md#roles), each with a default. All eight classes have a
profile proven in play: each has played every quest of Normal, Baal killed at levels 30 to 35, and the Sorceress goes on
through Nightmare and into Hell (level 79).

## The whole system

A bot says *what* it wants; the library knows *how*. Each layer uses only the ones below it.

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

## Read on

**[The documentation site](https://ffmathy.github.io/d2dotnet/)** has the guides, the explanations and the API reference, with search. The same
pages here:

[Getting started](docs/getting-started.md) ·
[How the character plays](docs/explanation/how-the-character-plays.md) ·
[The layers](docs/explanation/layers.md) ·
[Safe points](docs/explanation/safe-points-and-interrupts.md) ·
[State](docs/explanation/scopes-and-state.md) ·
[Maps](docs/maps.md) ·
[Memory](docs/memory.md) ·
[Save files](docs/save-files.md) ·
[Game files](src/D2Dotnet/Files/README.md) ·
[Design](docs/design.md)

## Building

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) (pinned in [`global.json`](global.json)). The packages are
not on nuget.org yet: reference the projects, or pack them.

```bash
dotnet build D2Dotnet.slnx
dotnet test D2Dotnet.slnx
dotnet pack src/D2Dotnet -c Release
```

The solution needs Windows, as the input, the overlay and the SampleBot do; `D2Dotnet`, `D2Dotnet.Automation` and their
tests build anywhere. The whole test suite takes over twenty minutes, most of it the map generator's oracles;
`--filter "FullyQualifiedName!~D2Dotnet.Tests.Maps"` leaves those out.

## No game data in the repository

Nothing derived from Blizzard's files is committed: no excel files, texts, map tiles, or generated tables of names and stats.
The id enums are, because they are identifiers. Everything else is read from your own install at run time.

The tests build synthetic data. For the oracle tests, the build of `tests/D2Dotnet.Tests` downloads two pinned sources into the
gitignored `.cache/` folder ([`tests/Fixtures.targets`](tests/Fixtures.targets)):
[libd2](https://github.com/jaenster/libd2) at `00004e6` and [d2go](https://github.com/Farmith/d2go) at `1072577`. Without them
the tests that need them fail, never skip.

## Credits and licenses

D2Dotnet is MIT licensed, see [LICENSE](LICENSE). It contains code ported from other MIT projects, which keeps its
original copyright; [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) has their licenses, and the package carries them:

- [libd2](https://github.com/jaenster/libd2) by jaenster: the map generator (`Maps/`) and the excel reader's rules;
- d2go by Héctor Giménez (its repository is gone; here from [a fork](https://github.com/Farmith/d2go)): the memory layout and model (`Game/`,
  `Memory/`) and the id enums;
- [CascLib](https://github.com/ladislav-zezula/CascLib) by Ladislav Zezula: the CASC reader (`Files/Casc/`).

Diablo II and Diablo II: Resurrected are trademarks of Blizzard Entertainment, Inc. This project is not affiliated
with Blizzard and contains no game files.
