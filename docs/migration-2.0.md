# Moving to 2.0

In 2.0 her actions are commands sent through Wolverine's `IMessageBus` (see
[Her actions as commands](explanation/safe-points-and-interrupts.md#her-actions-as-commands)), and the routines they
replace are gone. An action is its command: send it (`await bus.InvokeAsync(new HealInTown(90), cancellationToken)`, or
`InvokeAsync<bool>` for one with an answer). A class or role that only sent a command is gone with it. What an action
needs around it (the panel's words, timing, where she must be, a tidy cursor, the open stash) is done by the bus's
middleware, chosen by markers on the command.

## What is gone, and what to use instead

| Gone | Instead |
|---|---|
| `ICommands`, `CommandRuns.SendOr`/`SendOrDo`, `Done`, the bus's wrapper | Wolverine's `IMessageBus` (`InvokeAsync`, `InvokeAsync<T>`); the host starts it once with `StartCommandsAsync`, and a provider that made it is disposed with `await using` |
| `IBreakable<T>`, `IRetried` | a breakable command's handler runs its work in `StepScope.RunForAsync`; a retried one throws for Wolverine's own retry policy |
| `ITownHealer`, `TownHealer` (`HealInTownAsync`), `ITownHealerSteps.Heal`, `TownHealer.Heal`, `TownHeals.Of` | `await bus.InvokeAsync(new HealInTown(below), cancellationToken)` |
| `ITownPortalTrips.TownPortalHomeAsync`/`TakePortalBackAsync`, `ITownPortalTripsSteps.Home`/`Back`, `TownPortalService.Home`/`Back`, `PortalTrips.Home`/`Back` | `await bus.InvokeAsync<bool>(new TakePortalHome(why), cancellationToken)`, `await bus.InvokeAsync<bool>(new TakePortalBack(destination), cancellationToken)`; `ITownPortalTrips` keeps `ScrollsCarried` and `ForgetPortal` |
| `ITownVisits` (`VisitAsync`), `ITownVisitsSteps.Visit`, `TownTasks.Visit`, `TownVisits.Of`, `TownRoutine.Of` | `await bus.InvokeAsync(new VisitTown(profile), cancellationToken)`; `TownRoutine.RunAsync` |
| `Retreat`, `DeathRecovery`, `GameSessionManager`, `GoldFarmRun`, `TownTripCheck`, the travel legs and `GameAgent` taking `ITownHealer`, `ITownVisits` or the portal trips | they take `IMessageBus` |
| `StashService.OpenAsync`/`OpenStashAsync`, `StashService.Bus`, `OpenStashHandler` | `await bus.InvokeAsync<bool>(new OpenStash(), cancellationToken)`; the handler is `StashHandler` |
| `StashService.TakeAsync`, `TakeUpgradesAsync`, `StoreTreasuresAsync`, `ClearBagAsync`, `ParkForAsync`, `ReturnParkedAsync` | the commands `TakeFromStash(items, why)`, `TakeStashedUpgrades`, `StoreTreasures`, `StoreTreasuresBut(keep)`, `ClearBag`, `ParkInStash(incoming, keep)`, `ReturnParked`; `StashService` keeps its reads (`ToSell`, `FreePlace`, `WorthLeast`) |
| `GearWearer`, `ItemCrafter`, `RunewordCrafter`, `CubeUpgrades`, `RestockService` (its `Stash`) and `TownTaskRoles` taking `StashService` | they take `IMessageBus` |
| `ActivityPreparationRoles.Healer`, `.Visits`, `.Portals` | `ActivityPreparationRoles.Bus` |
| `GearWearer.WearUpgradesAsync`, `WearPairAsync`, `WearSetGroupAsync`, `WearOnSwapAsync` | `WearUpgrades`, `InvokeAsync<bool>` of `WearPair`, `WearSetGroup`, `WearOnSwap` |
| `InventoryPacker.PackInventoryAsync`, `MergeKeysAsync`, `KeepReserveAsync` | `PackInventory`, `MergeKeys`, `KeepReserve` |
| `RunewordCrafter.MakeAllAsync`, `MakeAsync(plan)`, `SocketInCubeAsync(plan)`; `ItemCrafter.CraftAsync` | `InvokeAsync<bool>` of `MakeRunewords`, `MakeRuneword(plan)`, `SocketInCube(plan)`, `CraftItems` |
| `BaseHunter.InspectShopsAsync`, `HuntBasesAsync`; `BeltRefiller.RefillBeltAsync` | `InvokeAsync<bool>` of `InspectShops(now)`, `HuntBases`; `InvokeAsync<int>(new RefillBelt())` |
| `GameAgent`'s `crafter`, `ObtainRunewordActivity` taking `RunewordCrafter` | the agent's runewords and the activity send through the bus |
| `ITownTaskSteps`, `TownTaskRuns`; the routine twins `MercenaryService.HireMercenary`/`HireWithSaleGold`, `BaseHunter.HuntBases` | an `ITownTask`'s `RunAsync` only; `HireMercenary`, `HireWithSaleGold`, `HuntBases` commands |
| `QuestServices.TravelToAsync`, `WalkToAsync`, `WalkWithoutFightingAsync`, `GoToAsync`, `ExploreLevelAsync` | `bot.Bus.InvokeAsync(new TravelTo(area))`, `new WalkTo(bot.Grid.GridHere(), target, within, Fight: true/false)`, `new GoTo(target, within)`, `new ExploreLevel(until)` |
| `QuestServices.UseObjectAsync`, `UseObjectUnitAsync`, `TouchObjectAsync`, `StrikeObjectAsync` | `InvokeAsync<bool>` of `UseObject(kind, until, only)`, `TouchObject(kind, until)`, `StrikeObject(kind, done)` |
| `QuestServices.TalkToAsync`, `PickUpNearbyAsync`, `ActivateWaypointAsync`, `ActivateWaypointHereAsync` | `InvokeAsync<bool>(new TalkTo(npc, speech))`, `new PickUpNearby(range)`, `InvokeAsync<bool>(new ActivateWaypoint(force))`, `new ActivateWaypointHere()` |
| `LevellingRoles`, `FarmRoles`, `TownPortalRoles` without a bus | each has a required `Bus`, on which its journeys, exploring, pick-up and object use are sent |
| The constructors of `DoorService`, `SeamCrosser`, `LevelExplorer`, `WarpTraveler`, `WaypointTraveler`, `ArcaneSanctuaryLeg`, `RedPortalLeg`, `LeverWarpObstacle`, `CoverWarpObstacle`, `StandingOnWarpObstacle`, `ObjectInteractor`, `NpcInteractor`, `CorpsePickup` taking `IWalker` or `Lazy<IObjectUse>`; `LootCollector` taking both a bus and an `IWalker` | an `IMessageBus` in their place: they send `WalkTo` and `UseObject`, whose handlers take the `IWalker` and `IObjectUse` the container has |
| `QuestServices.FightNearbyAsync`, `FightBossAsync`, `FightAsync(UnitId, int)` | `bot.Bus.InvokeAsync(new ClearAround(range, worth))`, `InvokeAsync<bool>(new FightBoss(isBoss, name))`, `InvokeAsync(new FightMonster(id, seconds))` (`D2Dotnet.Automation.Combat`) |
| `BossRun`'s `IBossFight` parameter; `TownPortalRoles`' `objects`, `fight` and `walker` and their properties | gone: the boss is fought by `FightBoss` on `FarmRoles.Bus`, the portal's way and fights are sent on `TownPortalRoles.Bus` |
| `WalkerRoles.Fight`, and the `Lazy<INearbyFight>` / `Func<INearbyFight>` / `IMonsterFight` / `IWalker` parameters of `OncomingThreatInterjection`, `AroundClearer`, `LevelExplorer`, `FieldUpkeep`, `AreaClearer`, `PlainBossTactic`, `PortalFirstBossTactic`, `MercenaryBossFight` | `WalkerRoles.Bus` and an `IMessageBus`: they send `ClearAround`, `FightMonster` and `WalkTo`, whose handlers take the fight roles and the walker the container has |
| `IRoomMaker` (`MakeRoomForAsync`), `InventoryKeeper.MakeRoomForAsync`, `ActQuestRoles.Room`, `TownTripCheck.Room` | `await bus.InvokeAsync(new MakeRoom(width, height, DropKept, KeepPotions), cancellationToken)`; what goes first stays `InventoryKeeper.GivenUpFor`; `ActQuestRoles.Bus`; `LootCollector` and `QuestWeapons` take `IMessageBus`; `TownServiceRoles.Room` is the `InventoryKeeper` |
| `TownSeller.SellAsync`, `SellForReserveAsync`, `IdentifyLeftoversAsync` | `SellLoot`, `SellForReserve`, `IdentifyLeftovers` |
| `LootSale.SellLootToSmithAsync`, `SellInOpenShopAsync` | `InvokeAsync<int>(new SellLootToSmith())`, `SellItems(items)` |
| `IdentifyService.IdentifyAsync`, `RepairService.RepairAsync` | `IdentifyItems`, `RepairGear` |
| `GoldService.BringWithinReachAsync`, `StashGoldAsync`, `WithdrawGoldAsync`, `WithdrawForPotionsAsync` | `BringGoldWithinReach(wanted)`, `StashGold`, `WithdrawGold(amount)`, `WithdrawForPotions` |
| `GearShopper.BuyMissingGearAsync`, `SeeToAmmunitionAsync`, `GambleService.GambleAsync` | `InvokeAsync<bool>` of `BuyMissingGear`, `SeeToAmmunition`, `Gamble` |
| `RestockService.BuyPotionsAsync`, `BuyKeysAtKeyVendorAsync`, `CubeRejuvenationsAsync`; `BeltStocker.TopUpPotionsAsync`, `FreeBeltForHealingAsync` | `BuyPotions`, `BuyKeys`, `CubeRejuvenations`, `TopUpPotions`, `FreeBeltForHealing` |
| `MercenaryService.HireMercenaryAsync`/`HireMercenary`, `HireWithSaleGoldAsync`/`HireWithSaleGold`, `GearMercenaryAsync` | `InvokeAsync<bool>` of `HireMercenary`, `HireWithSaleGold` (true: no mercenary for want of gold), `GearMercenary` |
| `CubeUpgrades.RunAsync`, `TownVisitEnds.PickUpCorpseInTownAsync` | `UpgradeInCube`, `PickUpCorpseInTown` |
| `GearWearer.SellLoot` | the wearer sends `SellLoot` itself |
| `BeltStocker` taking `RestockService`; `TownServiceRoles` | `BeltStocker` takes `IMessageBus`; `TownServiceRoles` takes and gives it (`Bus`) |
| `Routine`, `RoutineRunner`, `RoutineResult`, `Routines` (`Do`, `Then`, `Each`, `Until`, `Under`, `Catching`), `StepScope.PullAsync` | plain async code that awaits `StepScope.MarkAsync` where it may be stopped; `StepScope.RunAsync`/`RunForAsync` for a run with a break-off (its end is a `RunResult`), `StepScope.StepAsync` for one step, `using (steps.Task("..."))` for a task of the panel's tree, `try`/`catch` for a caught interrupt |
| `IBetweenSteps`, `StepPoint`, `StepScope.Offer`, `Urgency`; `StepScope`'s `between` parameter | gone: what runs between steps is the walk's interjections and the fight's tactics; a command's middleware for what runs around an action |
| The `...Steps` twins: `IActivitySteps` (`ActivityRuns`), `IActivityPreparationSteps` (`Preparations`), `ITravelerSteps`, `ITravelLegSteps`, `IWaypointActivationSteps`, `ILevelExplorerSteps`, `INewGamesSteps` (`NewGames.Of`), `INpcTalkSteps`, `IObjectUseSteps`, `IMonsterFightSteps`, `INearbyFightSteps`, `IBossFightSteps`, `IBossTacticSteps`, `IFightTacticSteps` (`TacticTries`), `IInterjectionSteps`, `IStuckHandlerSteps` (`StuckHandlerSteps`), `IWarpObstacleHandlerSteps` (`WarpObstacleSteps`) | the interface they doubled: its `...Async` method, which marks its own checkpoints in the run it is awaited in |
| Every `Routine` member (`LevellingActivity.Run`/`LevelUp`/`Rounds`, `BossRun.Run`, `GoldFarmRun.Run`, `LowerDifficultyBases.Run`, `TownRoutine.Visit`, `TownTripCheck.EmptyTheBag`, `InventoryKeeper.MakeRoomFor`, `Retreat.ToTown`, `DeathRecovery.Respawn`/`RecoverAtStart`, `DefaultMovement.Move`, `WalkMobility.FollowPath`, `InterjectionRunner.Run`, `StuckChain.Resolve`, `QuestSteps.Run`, the quest services' routines) | its `...Async` method (`TownRoutine.VisitAsync`, `Retreat.ToTownAsync`, `WalkMobility.FollowPathAsync`, `StuckChain.ResolveAsync`...) |
| The `Runner` property (`RoutineRunner`) of every role, `FarmRoles.Runner` | `Steps` (`StepScope`), the one of dependency injection |
| `LevellingRoles.EmptyTheBag` as a `Routine` | a `Func<CancellationToken, Task>` |
| `StrongBox<double>` of `CastBlinkMobility.TimedHopAsync` and `TeleportMobility.TimedTeleportAsync` | `TripCastTime` |
| `Traveler.GoToAsync(Point, int, string, ...)` | `Traveler.GoToNamedAsync` (one `GoToAsync` overload with optional parameters) |
| `CommandMiddleware.TaskTree.Before(command, RoutineRunner)` | `Before(command, StepScope)` |

## The baseline

`PublicAPI.Shipped.txt` of `D2Dotnet.Automation` is the 2.0 surface; from here the promise of the architecture holds
again: a new capability is a new command, and nothing gains a twin.
