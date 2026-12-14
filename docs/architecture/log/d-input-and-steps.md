# Phase D: input and steps

(Each stage as it was planned, then what was done. Where one says *scoped*, section 7.3 has what came of it.)


## Stage 17: Input stack, verbatim

Move `InputHook.cs` (same file name), `GameInput.cs`'s `BackgroundInput` (as
`WindowMessageInput`), `HoverOverride.cs` (as `HoveredUnitOverride`), `Native.cs` (as `Interop`),
`GameWindow.cs` and `InputCheck.cs` into `D2Dotnet.Automation.Windows`, and `IGameInput` into
`D2Dotnet.Automation.Steps`. Namespaces and visibility only; `IGameInput.Hook` stays for now.

*Working:* SampleBot uses the moved types. *Verify:* `NoRealInputTests` green; live, with the user on the mouse:
a warp, an NPC, a chest, a waypoint destination, a shop buy and sell, the stash tabs, the cube, a skill bind.

*Done.* `D2Dotnet.Automation.Steps` holds `IGameInput` and `NoInput` (from `GameInput.cs`) and
`InstrumentedGameInput` (from stage 16); `D2Dotnet.Automation.Windows` holds `InputHook` (in `InputHook.cs`, the
same file name), `WindowMessageInput` (was `BackgroundInput`), `HoveredUnitOverride` (was `HoverOverride`),
`Interop` (was `Native`) and `GameWindow`, all public, the comments moved with the code. Departures from the text,
and why: `IGameInput.Hook` stays, typed as a new `IInputHook` in `Steps` whose members are `InputHook`'s public ones
unchanged (`Aim`, `Shift`, `WriteGame`, `Release`, `Blocked()`, `AimOn`, `Calls()`), since the OS-neutral project
cannot name the Windows type; stage 19 narrows it to section 5.2's shape. What the moved code reached through the
bot's statics is given to it: the clock (`IGameClock`, the wait names unchanged, so the idle log compares), the
reporter for `Bot.Step` and the `InputStats` (`WindowMessageInput`), and an `ILogger` for `Bot.Log`
(`InputHook.Install`, `WindowMessageInput`, `GameWindow.Of`), the lines in the same words through `[LoggerMessage]`
at Information, which the SampleBot's `BotLogger` writes to `Bot.Log` as before; `GameWindow` gains `FromHandle`
for the golden tests' hidden window (they reached the private constructor by reflection). The input counts stay
in `WindowMessageInput.Borrowed`, where they were taken, rather than moving to `InstrumentedGameInput` (which would
stop counting `LetGoOfHeld` and change what the hang probe and idle log see). `InputCheck.cs` stays in the
SampleBot: it walks, travels and fights through `Bot` (`MoveTo`, `TravelTo`, `Enemies`, `Calibrate`), which the
Windows layer may not call; it is one of the `D2_*`-style checks that move to `D2Dotnet.Tools` with the others.
The two `GameWindow.ToScreen` overloads of three parameters keep their shape (RS0027 suppressed there, a 0.x
preview). The SampleBot and the tests take `D2Dotnet.Automation.Steps` and `.Windows` as global usings.
`InputStackTests` pin where each type lives, that the SampleBot keeps none of the old ones, that `InputHook.cs` is
the one file of that name (the exemption of `NoRealInputTests`), `NoInput`'s refusals and the hook's forward
through `InstrumentedGameInput`; `NoRealInputTests` and `LayeringTests` pass. Built and unit-tested only, as this
run asked; no live run yet.
Deferred live check: a `--trail` run with the user on the mouse the whole time (the pointer never moves, the game
never takes the focus): "Input hook: installed in the game at 0x..." or "found from an earlier run" at the start;
a warp taken, an NPC talked to, a chest opened, a waypoint destination chosen, a shop buy and sell, the stash tabs
switched, the cube used, a skill bound ("Bound <skill> to slot N"); the hover override holds a monster for casts;
no "The game did not take message" line; no new Idle or Slow line against the baseline (the waits keep their names).

## Stage 18: Memory targeting

`ClickTargets.Interact` becomes `MemoryUnitTargeter : IUnitTargeter`; `ClickTargets.Click`'s
screen search becomes `ScreenSearchTargeter`, registered only when no hook is installed. `ClickTargets.Learned`
and `Shop.TradeHeights` become `ILearnedClickStore` (same files).

*Working:* forwarders. *Verify:* the live click list of stage 17; a test asserts `ScreenSearchTargeter` cannot be
resolved when a hook is present.

*Done.* `D2Dotnet.Automation.Steps` holds `IUnitTargeter` (`Interact(UnitRef, MouseButton, aim)` and
`Hold(UnitRef)`), `UnitRef` (type, id, position, and for the screen search the kind, the data point and where the
search starts) and `MouseButton`. `D2Dotnet.Automation.Windows` holds `MemoryUnitTargeter` (`ClickTargets.Interact`
verbatim: the record written in a loop, 40 ms, the aim, the click, 200 ms, the waits keeping their name
`ClickTargets.Interact`; its `Hold` and `Override` are the `HoveredUnitOverride` that `Bot.Hover` now forwards to, so
one override serves clicks and casts), `ScreenSearchTargeter` (`ClickTargets.Click`'s search verbatim, its three
log lines in the same words through `[LoggerMessage]`; `Hold` holds nothing, as `Bot.Hover` was null without the
hook) and `AddUnitTargeting(services, hook, playerPosition)`, which registers `MemoryUnitTargeter` and the
`IInputHook` when a hook is given and `ScreenSearchTargeter` only when none is. `Program.cs` calls it with the
hook and `Bot.Player()`'s position, and gives the bot the provider's `IUnitTargeter`; the bots made outside the
provider (title screen, character selection) make theirs the same way (`Bot.Targeter`). `ClickTargets` keeps
`Click` and `Interact` as forwarders (the `--record` "Target" line still written before the click).
`ClickTargets.Learned` and `Shop.TradeHeights` were already `ILearnedClickStore` (stage 13), so nothing more there.
Departures, and why: the interface is synchronous (`Interact`, not `InteractAsync`), like every step round it until
the steps turn asynchronous; and with the hook in, the corpse's last try (`Click(..., onScreen: true)`, Bot.Survival)
still searches the screen, through a `ScreenSearchTargeter` `ClickTargets` makes for that alone (never registered
in the provider): it was added because the hooked click left a corpse lying five times over, and removing it
without finding why that click failed would be a behaviour change without its root cause, so it waits for its own
`behaviour:` commit with the evidence. `UnitTargetingTests` pin that `ScreenSearchTargeter` cannot be resolved (nor
is registered) with a hook, that only it is without one, the provider's choice of each (with the installed game),
the memory click's record, aim and button, the screen search's learning, its give-up and its points against the
old `Candidates`. Built and unit-tested only, as this run asked; no live run yet.
Deferred live check: a `--trail` run with the hook in: a warp taken, a door opened (Andariel's), an NPC talked to,
a chest opened, an item picked up, a town portal taken, each through the memory click (no "Learned where to click"
or "Searching the screen" line unless the corpse's last try came); casts on a monster still hold the hover
(`Bot.Hover` now the targeter's override); a corpse picked up; no new Idle or Slow line against the baseline (the
waits named `ClickTargets.Interact` as before).

## Stage 19: No hook leak

Remove `IGameInput.Hook`. Code that needs the hover takes `IUnitTargeter`; code that needs the
aim or Shift takes `IInputHook`.

*Working:* a pure refactor, kept apart from the move of stage 17. *Verify:* the live click list of stage 17.

*Done.* `IGameInput.Hook` is gone (from the interface, `InstrumentedGameInput`, `WindowMessageInput` and the
SampleBot's `RecordedGameInput`). `IInputHook` is section 5.2's shape: `Aim`, `Shift` and `Blocked` (a property,
the new `BlockedCalls` record struct in `Steps`, compared by value as `Quests`' log line needs). The writes into the
game go through `IProcessMemoryWriter` (`D2Dotnet.Memory`, the facts project, as section 3 places it), implemented
by `ProcessMemoryWriter` in `D2Dotnet.Automation.Windows`, which the hook makes over its own process handle
(`InputHook.Memory`: the same `WriteProcessMemory` and the same exception `InputHook.WriteGame` had, which is gone).
`HoveredUnitOverride` and `MemoryUnitTargeter` take the writer instead of the hook; `WindowMessageInput` takes
`IInputHook` (it needs only the aim and Shift); `AddUnitTargeting(services, hook, memory, playerPosition)` registers
the writer beside the hook and refuses a hook without one. In the SampleBot, `Bot` is given the installed hook
(`InputHook?`, after the targeter; `Program.cs` passes it to the provider's bot and to the title and selection
bots) and offers `Hook` (`IInputHook?`, for the blocked calls) and `Memory` (`IProcessMemoryWriter?`, for
`SkillBinder`'s writes, still none without the hook); its own targeter is made from it as before; `ClickTargets.Click`
clicks through memory when the targeter is the `MemoryUnitTargeter` (which it is exactly when the hook is in).
Departures, and why: `Release`, `AimOn` and `Calls()` leave the interface but stay public on `InputHook`: `Release`
has no caller outside the hook, and `AimOn`/`Calls()` are diagnostics (the hang probe's step stall line, `D2_HOOK`)
that belong to the Windows type, which the SampleBot keeps privately in `Bot`. The aim keeps its `(int X, int Y)`
tuple rather than section 5.2's `ScreenPoint`, which does not exist yet (it comes with the steps' own types, as for
`IGameInput`). `NoHookLeakTests` pin that no input has a `Hook`, `IInputHook`'s three members, that the hook writes
only through its writer (no `WriteGame`; `ProcessMemoryWriter` made by the hook alone), that no source reaches a
hook through an input, that `AddUnitTargeting` refuses a hook without its writer, the override's write of the held
unit through the writer, and `BlockedCalls`' value equality; `InputStackTests`, `UnitTargetingTests` and
`HeartbeatTests` follow. Built and unit-tested only, as this run asked; no live run yet.
Deferred live check: a `--trail` run with the user on the mouse (the pointer never moves, the game never takes the
focus): stage 17's click list (a warp, an NPC, a chest, a waypoint destination, a shop buy and sell, the stash tabs,
the cube, a skill bind: "Bound <skill> to slot N", now written through `InputHook.Memory`); casts on a monster hold
the hover; Andariel's door opened through the memory click; the "Input hook: the game asked N times to move the
cursor..." line when the counts change; a stall's hang-probe line still with the game's reads and "aim told"; no new
Idle or Slow line against the baseline.

## Stage 20: Casting and binding

`SkillCaster` from the select-and-cast of `TeleportTo` and `CastTownPortal`
(1878-1942, 3480-3529) and `Combat.Select/KeyFor` (186-203); `SkillBinder` becomes `SkillHotkeys` over
`IProcessMemoryWriter`; one bind list (the `SkillsToBind` union) replaces Bot.cs:70, Quests.cs:916 and
Program.cs:1746; `Press/KeyOf` become `VirtualKey` extensions.

*Working:* for the Sorceress the union equals today's list (test). *Verify:* live: a rebind after a new game, a
town portal, a teleport hop.

*Done.* `D2Dotnet.Automation.Steps` holds `ISkillCaster`/`SkillCaster`, `ISkillHotkeys`/`SkillHotkeys` and
`VirtualKeys`. `SkillCaster.KeyFor` is `ClassCombat.KeyFor`; `SelectRight(player, skill, timing, why)` is the select
of `ClassCombat.Select` (`SkillSelectTiming.InFight`: 150 ms from before the press, the key again at each 15 ms poll
of the last 75 ms) and of `TeleportTo` (`SkillSelectTiming.Travel`: 500 ms from the press, the key again at 330 to
300 ms left), returning `Selected`, `NoKey` or `NotSelected`, so the callers keep their log lines and the rebind
(`Bot.SkillKeyFailed`) in the same order; `PressOrCast` is `CastTownPortal`'s key-or-click step (20 and 40 ms).
`SkillHotkeys.EnsureBound` is `SkillBinder.Bind` verbatim, writing through `IProcessMemoryWriter` (nothing bound
without the hook), given the bot's reader, player, clock, `ClosePanels`, `RefreshKeys` and `Failure`; its "Bound
<skill> to slot N." line through `[LoggerMessage]`. `SkillHotkeys.BindList(cast, mobility)` is the union (the cast
skills, the mobility skills, the Tome of Town Portal, each once); `ClassCombat.SkillsToBind(class)` gives it the
attack skills and Teleport and replaces the three lists (`Bot.BindSkillKeys`, the quests' town visit, `D2_BIND`).
`KeyBinding.VirtualKey()` and `IGameInput.Press(binding)` are `Bot.KeyOf` and `Bot.Press`. `Bot` offers `Hotkeys` and
`Caster` (made on first use); `SkillBinder.Bind`, `Bot.KeyOf`, `Bot.Press` and `ClassCombat.KeyFor` stay as
forwarders. Departures, and why: the steps stay synchronous (`SelectRight`, not section 5.2's `SelectRightAsync`, as
for `IUnitTargeter`); the casts' aim stays with the callers (`TeleportTo`'s aim, hover read and click are travel
telemetry, and the screen projection is the Windows `GameWindow`'s), so `CastAtAsync`/`CastAtUnitAsync` wait for the
actions; `CanCast`/`ManaCostOf` stay on `Bot` (they read the fight's mana reserve rules, which move with combat);
`SetLeftSkillAsync` stays in the SampleBot as `SkillBinder.MakeLeftAttack` (it clicks icons found in pictures of the
window, which the OS-neutral project cannot take); the profile and the mobilities do not exist yet, so the union's
inputs are `ClassCombat.AttackSkillsOf` and Teleport. In a fight's select the time is read before the player, so the
player is read once a poll before the last 75 ms rather than twice (only the heartbeat's cadence differs). One
behaviour commit: `D2_BIND` binds the one list, so Teleport too (its list alone lacked it). `SkillCastingTests` pin
that for the Sorceress the union equals the list bound before (and D2_BIND's differs by Teleport alone), each class's
list, the keys of a binding, an unbound press stopping the bot, and the presses of both timings on a fake clock (6 in
a fight, 3 travelling). Built and unit-tested only, as this run asked; no live run yet.
Deferred live check: a `--trail` run: after a new game (the saved hotkeys loaded), "Bound <skill> to slot N." lines
for Teleport, the attack skills and the tome, and no "key did not select it" loop after; a town portal cast from the
tome's key ("Town portal open N ms after the first key"); teleport hops along a level with no "No Teleport: its key
did not make it the right skill" line and the hop telemetry as the baseline; in a fight the skill switches
(Meteor, Fire Ball) as before; `D2_BIND=1` binds Teleport too; no new Idle or Slow line against the baseline.

## Stage 21: Panels I

`GameUi` (HD layout clicks, stat and skill spending), `InventoryPanel`, `StashPanel`'s geometry,
tabs and stacked slots, and `GoldDialog` into `Steps.Panels`, laid out from `HdLayout`/`StashLayout` singletons.

*Working:* TownChores calls the panels through forwarders. *Verify:* live: stash, take, stacked tabs, gold in
and out, spending a stat point.

*Done.* `D2Dotnet.Automation.Steps.Panels` holds `GameUi` (GameUi.cs verbatim: the stat and skill points, the
left and right panels' clicks, `ClosePanels`; its reader, data, input, window, player, keys, clock, calibration store
and failure given to it, its three log lines through `[LoggerMessage]`, the deadlines on the clock's time),
`InventoryPanel` (its grid, `Open`, `Close`, `FreePlace`), `StashPanel` (the tab constants, `ShowTab`,
`ShowPersonalTabOnceOpen`, the personal tab's grid and `FreePlace`, `SlotCentre`, `StackTab`), `GoldDialog`
(`OpenDeposit`, `OpenWithdraw`, `TypeAmount`, `Confirm`: the steps of `TownChores.StashGold`, `WithdrawGold` and
`WithdrawForPotions`, each wait keeping its caller's name), `HdLayout` (one immutable `Default`: every number the
SampleBot held, with `PanelGrid` and `PanelTabs`) and `StashLayout` (`StashPanel.LoadSlots` as `Parse`/`From(files)`).
`IClientArea` (Steps) is the window's client area, implemented by `GameWindow`; `VirtualKeys` gains `Escape`, `Back`
and `Return`. Program.cs reads the `StashLayout` once from the install and registers it and `HdLayout.Default` as
singletons; `Bot` takes the stash layout (an optional last constructor parameter, given to all three bots of
Program.cs, empty for the golden tests' bot) and offers `Ui`, `NewUi()` (each former `new GameUi(bot)`),
`InventoryUi`, `StashUi` and `GoldUi`. The SampleBot's static `InventoryPanel` and `StashPanel` stay with one-line
forwarders (geometry, `Open`/`Close`, `ShowTab`, `StackTab`, `FreePlace`; `SlotCentre` now takes the bot, whose
layout it is), so TownChores and the quests call the panels through them; the old `GameUi` class is gone (the
library's has the same members). Departures, and why: the stash's static `Slots` (a mutable static) is now the
bot's `StashUi.Stash`; what goes in and out of the stash (`StoreTreasures`, `TakeUpgrades`, `Take`, the swap),
opening it (it uses the stash object, `Bot.UseObject`), `Drink` and `RefillBelt` stay in the SampleBot until the
stash service, the object interactor and the potion drinker move; the panels stay synchronous, as the other steps.
`PanelsTests` pin the layout's numbers against the old constants, the forwarders' geometry, the clicks' points
with and without a kept calibration, the gold dialog's keys, text and named waits, the stash tabs' clicks and waits,
the stash slots parsed from a layout file, and that the SampleBot keeps no `GameUi`. Built and unit-tested only, as
this run asked; no live run yet.
Deferred live check: a `--trail` run with a town visit: treasures stashed ("Stashed the ... : of no use now, never
sold.") and taken ("Took the ... from the stash"), runes and gems put on the gems and runes tabs ("Put N runes and
gems on the stash's gems and runes tabs") and one taken from a stacked slot ("from the stash's stacks"); gold in
("Stashed N gold") and out ("Took N gold out of the stash"), the dialog's amount typed over; a stat point and a
skill point spent after a level-up ("Spent a stat point on ...", "Spent a skill point on ...") with the kept
calibration; the belt refilled from the inventory; the screenshots showing the clicks on the right tabs and cells;
no new Idle or Slow line against the baseline.

## Stage 22: Panels II

`VendorPanel` (OpenTrade, BuyThis, Buy, AllGoods, tabs), `WaypointPanel` (the library's
`Areas.Waypoints` tab and row table instead of Bot.cs:491/680), `NpcDialog` (`Shop.ChooseOption`,
`ChooseOptionByKeys`), `ImbuePanel` (QuestsAct2.cs:199-231) and `CubePanel` (QuestsAct3.cs:626-790).

*Working:* forwarders. *Verify:* live: buying potions and keys, a waypoint in each act, the Horadric Staff
placed, a cube transmute.

*Done.* `D2Dotnet.Automation.Steps.Panels` holds `NpcDialog` (`Shop.ChooseOption` and `ChooseOptionByKeys`
verbatim: Home, Down, Enter, then the clicks up the NPC with the learned heights of `ILearnedClickStore`; opening
and closing the dialog and the aim through the first migration seam, `D2Dotnet.Automation.Migration.ILegacyNpcDialog`,
which `Bot` implements, until `NpcInteractor` moves at stage 33), `VendorPanel` (`Purse`, `IsOpen`, `OpenTrade`,
`TradeOption`, `IsHireling`, `ShowTab`, `BuyThis`, `Buy`, `AllGoods`, `OpenPotionShop`), `WaypointPanel` (`HasWaypoint`
and `PlaceOf` from `Areas.Waypoints`, `Choose`: the 400 ms, the act's tab, 300 ms, the row; `CloseIfOpen`: the Esc),
`ImbuePanel` (`IsOpen` on the `ImbueItemsPanel` widget, `PickUp`, `Drop`, `Accept`) and `CubePanel` (`Open` with its 2 s
poll, `OpenAndSettle`, `PickUpFromInventory`, `ClickCells`, `Transmute`, `PutInInventory`, `EmptyGrid`), all laid out
from `HdLayout` (new: `VendorTabs`, `VendorGrid`, `WaypointTabs`, `WaypointRow`, `WaypointRowStep`, `WaypointRowInset`,
`ImbueDrop`, `ImbueAccept`, `CubeGrid`, `CubeTransmute`; the numbers unchanged). `VirtualKeys` gains `Home` and `Down`.
`Bot` offers `DialogUi`, `VendorUi`, `VendorOn(ui)` (the shop over the town chores' own `GameUi`, as the clicks went
before), `WaypointUi`, `ImbueUi` and `CubeUi`. `Shop`'s members stay as one-line forwarders; `UseWaypoint`,
`ActivateWaypoint` and `ActivateWaypointHereOnce` ask `WaypointPanel.HasWaypoint` instead of levels.txt's `Waypoint <
255`, and `UseWaypoint` clicks through `WaypointUi.Choose` (the tab and row from the table, from 1, instead of
levels.txt's column counted from the act's first: the same places, which `D2GoGameOracleTests` pins against d2go);
`PlaceStaff` and `HoradricCube` click through `ImbueUi` and `CubeUi`. Every wait keeps its old name. Departures, and
why: the shop needs two things that are the town chores' (whether the mercenary is dead, from
`TownChores.MercenaryDead`; the gold kept for repairs, `Shop.RepairReserve`, none for scrolls), so `OpenTrade` takes
a `Func<bool>` (read only for a hireling, as before) and `Buy` a `keepGold` (`Purse() < keepGold` is the old
`Purse < RepairReserve && !IsScroll`, as the purse is never below 0); the orchestration of the orifice and the cube
(walking there, the screenshots, what goes in, the room made for what comes out, a stray item dropped and ignored, the
`Stuck` checks) stays in the quests until the cube service and the object interactor move, since it calls L3 members
of the bot; `WaypointsOf` still lists levels.txt's waypoints in id order (its order is the bot's choice of which to
activate, a behaviour this stage does not touch); the deadlines read the clock's time. `PanelsTests` (now partial,
`PanelsIITests.cs`) pin the new layout numbers against the old constants, the waypoint table's places for each act
(from 0, no gap in any tab), the waypoint panel's, the orifice's and the cube's clicks and named waits at the
reference size, the Trade row against `Shop.TradeOption`, and that the SampleBot keeps none of the old constants and
implements the seam. Built and unit-tested only, as this run asked; no live run yet.
Deferred live check: a `--trail` run with a town visit in each act: potions, scrolls and keys bought ("Bought N
ScrollOfTownPortal.", "Bought N Key."), the shop opened by the keys ("Could not pick option ..." absent, or followed by
the clicks that open it), Asheara's shop with the mercenary alive and dead, Jamella's potion shop opened past Gamble,
a base or gear bought ("Bought Superior ... for N gold."); a waypoint taken in each act (the right act's tab and row
clicked, "The waypoint did not take the player to ..." absent) and one activated; the Horadric Staff placed in the
orifice ("The Horadric Staff is in the orifice.", with the screenshots of the drop and the button); a cube transmute
(Khalim's Will, a rune upgrade or a rejuvenation: "The cube made a ..."); Warriv's Go East and Meshif's Sail East
through the keys; no new Idle or Slow line against the baseline (the waits named "Shop.*", "UseWaypoint",
"SevenTombsQuest.PlaceStaff", "HoradricCube.*" as before).
