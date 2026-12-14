# Phase B: projects and facts

(Each stage as it was planned, then what was done. Where one says *scoped*, section 7.3 has what came of it.)


## Stage 7: New projects, empty

Create `D2Dotnet.Automation`, `D2Dotnet.Automation.Windows` and
`D2Dotnet.Extensions.DependencyInjection` beside `src/D2Dotnet`, with PublicApiAnalyzers
(`PublicAPI.Shipped.txt`/`Unshipped.txt`), documentation files and `IsPackable`. SampleBot references them.
Rewrite `docs/design.md` decision 1 and its layout block.

*Working:* nothing moves. *Verify:* `dotnet build D2Dotnet.slnx`; `PackageTests` green; `dotnet pack` makes three
empty preview packages.

*Done:* each project has its `PublicAPI.Shipped.txt`/`Unshipped.txt` (both `#nullable enable`; a public type
added to one fails its build with RS0016, tried and reverted), `IsPackable`, version `0.1.0-preview`, and the
documentation file from `Directory.Build.props`. The Microsoft.Extensions packages are 10.0.16, as the SampleBot's
.NET 10. `PackageTests` gains a theory per package: beside `src/D2Dotnet`, packable as a preview, its public API
tracked, and only the dependencies section 3.1 gives it (none references Microsoft.Extensions.Hosting). `dotnet
pack` of each makes `D2Dotnet.Automation`, `D2Dotnet.Automation.Windows` and
`D2Dotnet.Extensions.DependencyInjection` `0.1.0-preview`, each an empty assembly and its XML file, depending on
`D2Dotnet` and the packages of section 3.1 (the analyzers stay private).

*Problems its live check showed* (the stage moves nothing; the bot was swapped to its build and watched), each fixed
at its root in its own `behaviour:` commit: (a) after a death and a new game, `GameReader` found no main player
("The new game did not start", then "Not in a game" at every start, while the screenshots showed her in town): the
main player flag at the inventory's `+0x70` is a pointer, it was `0x2BCADD40000`, and d2go's 16-bit read of it was
0; it is read as 8 bytes now (`PlayerTests`, `docs/memory.md`). (b) Started again in the field (by the swap, in the
Pit), the bot skipped the town chores and went to Khalim's Will with no mercenary, and died at the High Council; a
run that starts out of town now goes to town first: by town portal, else (no tome or scroll, or a portal that does
not take her) said in the log and by the act's way (a waypoint, the walk, else a new game), and the start counts as
checked only once she is in town. (c) Started again in the Tower Cellar after a run stopped mid-fight (run2600), no
click on a unit took (every portal, the warp up) for two minutes: the stopped run had left the left button down in
the game, which then keeps its hovered unit; one button up sent beside the bot and she was through at once. The bot
now lets go of both buttons and Shift at its start; a swap with a button down left in the game on purpose (run2604,
the Black Marsh) took her home through the portal at the first click. Still open, as in stage 1: the 30 s and more
"across a load" at the waypoints (stages 22 and 37) and the Teleport casts at the Council that do not move her
(stage 28); and, seen in runs 2601 to 2603, walks to Ormus and Akara that stall where the NPC stands.

## Stage 8: One distance, one town test

Replace `Bot.Distance` with `Point.DistanceTo` (about 200 sites, mechanical) and
`Healers.ContainsKey(area)` with `area.IsTown()` (24 sites).

*Working:* a test proves both distances agree to 1e-9 over the recorded points. *Verify:* golden tests green; a
live run through a town and a fight.

*Done:* `DistanceAndTownTests` came first: `Bot.Distance`'s formula (kept in the test verbatim) against
`Point.DistanceTo` over every pair of points of each recorded moment (hers, monsters, corpses, objects, players,
ground items, missiles, warps), and far apart, to 1e-9; and `Bot.Healers.ContainsKey(area) == area.IsTown()` over
every `AreaId`. Then the 241 `Distance(a, b)` sites became `a.DistanceTo(b)` (a script; no operand needed
parentheses) and `Bot.Distance` was deleted rather than left as a forwarder, nothing calling it; the 21
`Healers.ContainsKey` sites (one a method group, `First(Areas.IsTown)`) became `IsTown()`. `Bot.Healers` stays for
the healer each town has (the heal in `Bot.Survival`) until stage 9 merges it into `TownNpcs`. The golden tests
ran (the game installed, none skipped) and are unchanged. Live: run2605 on the build went to town (Akara, Cain,
the stash, Kashya, Charsi, potions bought) and gold farmed in the Pit with its fights and kills; its Idle lines are
the kinds and rate of run2604's on the stage 7 build (about 35 a minute, the same town walks, hops and fights).

*Problems its live check showed*, each fixed in its own `behaviour:` commit: (a) the panel's step said "Fighting
Devilkin Shaman 284": three of the panel's regexes held a backspace character where `\b` was meant (written so in
the commit that added them), so none ever matched (the "at Point" drop, the 4+ digit id drop, a name's trailing
number), and an offline game's ids are short (it numbers units from 1) anyway: the fought unit's id now has its
own rule, and "walking to Point {...}" reads "Walking to a spot" (it read "Walking a spot"). (b) The panel's last
events said "Killed DarkStalker": they name the game's things as words now. `OverlayStepTests` holds both; run2607
showed "Fighting Dark Archer" and "Killed Dark Stalker". (c) Review: (b)'s rule for a name's trailing number
("Meshif2") also took the floor from every area name with one ("Walking to the way into Tower Cellar Level",
"Pit Level", as run2607's panel showed): a name that is an `AreaId` now keeps its number, in the step and the
events; `OverlayStepTests` holds it. (d) Review: run2607, started by a swap that stopped the bot while it chose the
difficulty of a new game, could not walk in the Rogue Encampment for 40 s (mode 5, "walk stalled" with nothing in
the way, three tries, then a new game), as run2603 by Ormus and run2602 before it. A stall now logs what the game
makes of the input (its reads of the cursor and keys through the hook, the hovered unit, a peek at a town NPC near
her, the move key, the window). Run2609, started by a swap that stopped one walking to the Bank, stood the same way:
the game read the cursor all along (about 30 a second) but hovered nothing, even with the aim on Akara; one left
button up sent into the client at 600,400 and she walked at once. The stopped run had left the left button held,
and the stage 7 release at the start did not let go of it: it sent the ups at the screen's corner (no aim yet), far
outside the client, and the game ignored them. The release now goes at the middle of the client, the cursor told
there too. Proven by a swap with a left button left held on purpose (run2610): the first portal click took and her
walks in the Rogue Encampment went with no stall.

## Stage 9: TownNpcs

Create `D2Dotnet.Data.TownNpcs` (healer, smith, potions, scrolls, keys, hireling, Cain, gambler and
quest givers per town; `NpcTown(MonsterId)`), merging `Bot.NpcTowns` (3053), `Bot.Healers` (4191),
`TownChores.Cains` (887), `RewardsQuest.Givers` and the vendor switches in TownChores and Shop. The old tables
forward to it.

*Working:* forwarders. *Verify:* a test that the merged table equals each old table on its keys; a live town
visit in Acts 1 and 2.

*Done:* `TownNpcs` holds one `TownNpcSet` per town (healer, smith, `Buyer` (who she sells to: the smith, but Ormus
and Jamella), potions, scrolls, keys, hireling, Cain, gambler, `GearShops`, `Residents`, with its act), `Of(town)`,
`NpcTown(npc)` (from the residents: Cain and Tyrael are in none), `DeckardCains`, and `RewardGivers` (an ordered
dictionary: `RewardsQuest` collects the rewards in its key order) with `RewardsGivenIn(town)`. `TownNpcsTests`
came first, the old tables and switches kept in it verbatim (the Cain switch with its quest as a parameter), each
compared on every `AreaId` (out of town too, where the switches' defaults answer: Larzuk, Akara), every
`MonsterId`, every `QuestId` in order. Then the old tables became forwarders: `Bot.NpcTowns` and `Bot.Healers` are
built from it, `RewardsQuest.Givers` copies it, `Shop.PotionVendor/ScrollVendor/KeyVendor` read it with the old
defaults, and in `TownChores` the instance switches call static forwarders (`SmithIn`, `BuyerIn`, `GearVendorsIn`,
`CainIn`) that the test reaches; the repair's own copy of the smith switch calls `Smith()`. The gambler is new data
(Gheed, Elzix, Alkor, Jamella, Anya as `Drehya`); nothing reads it yet. Live (the character is in Nightmare Act 3,
so Act 1 is her farming town and Act 2 is reached by the base hunt): run2611 on the build did the Act 1 visit
(Deckard Cain identified, Charsi as smith and buyer, Akara for potions) and its base hunt took the waypoints to Lut
Gholein (Fara, Drognan, Elzix's shops opened, trail 0082-060631) and Kurast Docks (Hratli, Ormus, Asheara), then
back. *Problems its live check showed*, each fixed in its own `behaviour:` commit: (a) Asheara's shop, her
mercenary dead, never opened: the game puts "Resurrect Alhizeer: 22680" above Hire, so Trade is the fourth row
(trail 0111-060755); the row now follows from the town's hireling and whether a mercenary lives (`ShopMenuTests`).
Run2612's hunt opened her shop at the first pick, the mercenary still dead (trail 0480-063323). (b) The repair
failed for want of gold ("You do not have enough gold for that", 1,809) and the sale right after brought 15,115,
with no second try (the repairs come before the sale, where her gold comes from): a repair that failed for gold is
tried again after the sale when it brought more; in run2612 it tried at once (2,398 after the sale, still short)
and, at the next visit, "Repaired at Charsi" after a 35,846 sale. (c) The same for the mercenary: "Could not
resurrect the mercenary at Kashya (gold 9513)", 35,846 from the sale 14 s later, and with 42,279 gold she went to
Travincal's High Council with no mercenary, the ten minutes of no hiring not over; a resurrection that failed for
gold is tried again after the sale. Run2613 (a new process, so no ten minutes) resurrected him at Asheara at once
(her menu's "Resurrect" row, trail 0038-063807), but logged "for 0 gold" (the gold goes a moment after he stands
there; 22,680 by the panel): (d) the line waits for the gold. Run2614 plays (gold farming for the next
resurrection: the mercenary died again in Travincal). *The review's fixes*: the tries after the sale in (b) and (c)
were measured against the gold at the failure, not the cost, and cleared the locks: run2612 also tried the repair
at 06:19:32 (2,630 gold) after 88 gold from a key, with a walk to the smith, which this text left out. (b') The
repair's cost is not known (no formula found; the game's tooltip is not read), so no gold measures a later try:
the try after the sale is gone, and a repair that fails with loot to sell now sells it to the smith in his open
shop (every smith buys) and tries once more there, no walk, the lock kept on a second failure (2a1f7ed; not yet
seen live: her gold was ample in the runs after). (c') The mercenary's after-sale try waits for the resurrection's
top price (`ResurrectionCostAtMost`, above any hire's), follows both ways of going without for want of gold in the
visit (the "too little for any" path returned before it was ever reached), and its mark lives only for the visit
(4f8b85f). Run2615 proves it and (d): "Could not resurrect the mercenary at Kashya (gold 20251)", the sale at
Charsi (33,034), then "Resurrected the mercenary at Kashya, with its gear, for 22680 gold" (trail
0360-070641, the why "brought back with the sale's gold"); earlier in the run, at 1,809 gold, the sale brought
nothing near it and no try followed. (a') The Trade row followed an instant read of a living mercenary, so a living
one not read yet, or none ever hired, picked Cancel first: it now follows what the bot knows of his death
(`TownChores.MercenaryDead`, kept from his death in the field, the visit's settled look for him and the
resurrection's outcome), and the monsters are read only for a hireling (92133f5). Run2615's base hunt opened
Asheara's shop at the first pick with him alive (Talk, Hire, Trade, Cancel: trail 0425-070948 and 0426-070951).
Still open, seen and not of this stage: each swap
left her standing in the Pit while the build ran, and she died there twice (runs 2611 and 2612 start "Dead at the
start"); the town's look over the shops keeps its idle stretches (7 to 18 s in a shop, as in the runs before).

## Stage 10: ItemGrid

Create `D2Dotnet.Game.ItemGrid` (immutable occupancy, `Fits`, `FreePlace`, `FreeCells`), merging
`Bot.SwapPlace/MakeRoomFor` (1622, 1673), `TownChores.FitsAt/Fits/FitsKeepingReserve/FreeCellsOf` (329-427),
`InventoryPanel.FreePlace` (1601) and `StashPanel.FreePlace` (333).

*Working:* golden tests over recorded inventories and stashes prove the same placements, tie-breaking included.

*Verify:* a live town visit with selling, stashing and the cube.

*Done:* `D2Dotnet.Game.ItemGrid`, immutable: `FitsAt`, `Places` and `FreePlace` in a `GridScan` order (by row for the
inventory, by column for the stash), `Fits`, `FitsKeeping`, `FreeCells`, `Positions`, `Covering`, `Occupy` and `Without`.
The golden tests came first (daddd2a, and 76f750b for the cube): every recorded inventory and stash, and thinned copies of
them, with an item of each size, tie-breaking included. Then the old members forwarded to it (ed69de0), `Bot.SwapPlace`'s
and `MakeRoomFor`'s place loops too, and the Horadric Cube packs a recipe's inputs with one of 3 by 4 (7d0e742);
`HoradricCube.FreeCell` and its bool grid are gone. The placements are the same.
Deferred live check: a `--trail` run with a town visit that sells, stashes and uses the cube; each item goes where the
baseline put it, with no "does not fit" line and no new Idle or Slow line.

## Stage 11: Pure facts

Into D2Dotnet: `CubeRecipes` (RuneUpgrades.cs:14-63 plus the staff, Khalim's Will and
rejuvenation recipes; tested against cubemain.txt), `MonsterTraits`/`MonsterMod` (ShocksWhenHit),
`QuestStatus.IsGoalMet` (Act3.GoalMet), `MapGrid.LargestRegion/ReachableFrom` (Bot.cs:812-882),
`MapLevel.FindPreset`, the `Inventory` extensions (`KeyCount`, `TownPortalCharges`, `LowestDurability`), and
`IsPet` with the Warlock's summons.

*Working:* old members forward. *Verify:* unit tests; a live run of the Act 2 cube quests.

*Done:* `D2Dotnet.Data.CubeRecipes` holds `RuneUpgrades`' upgrades verbatim (`CubeUpgrade(Main, Gem, Output)`,
`Upgrades` in the old order, `IsGem`), `HoradricStaff`, `KhalimsWill` (the quest's inputs in their order) and the
rejuvenations (`RejuvenationFrom(gem)`: chipped a rejuvenation, standard a full one; `Rejuvenation(healing, mana,
gem)`); `CubeRecipesTests` find each in cubemain.txt (libd2's, with d2go's item codes shifted past the Warlock's 15
new items). `RuneUpgrades.Recipes/IsGem` forward, and `TransmuteWillQuest` and `Shop.CubeRejuvenations` take their
recipes from it; the Horadric Staff quest still puts its two items in by hand (`HoradricStaff` is data for the
later `CubePanel`). `D2Dotnet.Game.MonsterMod` (monumod.txt by id, checked against it) and `MonsterTraits`
(`HasMod`, `ShocksWhenHit`); `Bot.ShocksWhenHit` forwards, `DrainsMana`'s and `IsDeadly`'s ids name the enum.
`QuestStatus.IsGoalMet` replaced `Act3.GoalMet`'s rule and its four copies (ClearAreaQuest, the Seven Tombs,
`Shop.Thawings`, `Shop.BossAhead`). `MapGrid.LargestRegion/ReachableFrom` (Bot.MainRegion's flood fill, which keeps
its cache and passes the level's bounds) and `MapLevel.FindPreset(ObjectId/MonsterId)` (`PresetPosition`,
`PresetMonster`). `InventoryExtensions.KeyCount/TownPortalCharges/LowestDurability` (the last over one read of the
inventory; the old member read it twice). Each old rule is kept verbatim in a test and compared: every quest status,
every monster class with modifiers, 200 random levels, and every recorded moment (`PureFactsGoldenTests`). `IsPet`
gained the Warlock's demons in its own `behaviour:` commit, the rows proved from the installed game's skills.txt
(`WarlockSummonsTests`). Built and unit-tested only, as this run asked; no live run yet.
Deferred live check: a `--trail` run of the Act 2 cube quests (the Horadric Staff) and of a cube use through
`CubeRecipes` (Khalim's Will in Act 3, or a rejuvenation or a rune upgrade at a town visit with a full stash): the
log names the same inputs and output as before and the item comes out; the travel over a seam into a level's main
part (`LargestRegion`), the preset walks (the Horadric Orifice, a boss's preset) and the keys, portals and
durability counts (a repair trip, a key bought) behave as in the baseline, with no new Idle or Slow line.

## Stage 12: SkillTraits and RunewordCatalog

`SkillTraits` from skills.txt and missiles.txt (element, area, pierce,
missile, owner skill); `RunewordCatalog` (OwnedRunes, Makeable, Fits, Simulate: Runewords.cs:70-137) and
`TreasureClassOdds` (the Countess odds, 218-302).

*Working:* Combat.cs keeps its own tables in this stage. *Verify:* `SkillTraitsTests` prove equality with
`Elements`/`PassOver`/`AreaSkills` for the Sorceress's skills; the runeword golden tests stay green.

*Done:* `D2Dotnet.Data.SkillTraits` (`GameDatabase.SkillTraits`) gives each skill of skills.txt a `SkillTrait`:
its `Element` and `Resistance` (`EType`), its server `Missiles` (`srvmissile`, `srvmissilea` to `c`), `Pierces`
(one of its missiles does not die on a hit, `CollideKill` unset, or jumps: `pSrvHitFunc` 12, the chain's) and
`Area` (one makes sub-missiles, `SubMissile1-3`/`HitSubMissile1-4`, explodes, `pSrvHitFunc` 1, or jumps), and
`OwnersOf(missile)`: the skills whose missile tree (sub-missiles and explosions) makes it, or missiles.txt's `Skill`
names (Meteor owns `meteorfire`, which names no skill). The plan's "radius in `sHitPar1`" did not hold: D2R's
Fire Ball has 0 there ("if 0, use the skill's calc"), so any explosion counts. A Glacial Spike's freezing burst
(`pSrvHitFunc` 13) is not counted as area, as Combat's table has it. `SkillTraitsTests` (installed game) read
Combat's `Elements`, `PassOver`, `AreaSkills` and `AttackSkills` by reflection and prove equality for every
Sorceress attack skill, and that each of `Bot.OwnFire`'s missiles is made by a Sorceress skill; the library's own
`SkillTraitsTests` check the same on libd2's classic tables and the rules on a hand-made table. Combat.cs and
`OwnFire` keep their tables (they switch in Phase F). `D2Dotnet.Data.RunewordCatalog` (`GameDatabase.RunewordCatalog`):
`IsRune`, `OwnedRunes`, `Makeable`, `Fits` (the socket count from a delegate, asked only once quality and type allow,
so the bot's remembered counts and their file stay as before) and `Simulate` (the old `Made`, the gems' column as a
`GemSlot` the bot picks from its slot); `Runewords.OwnedRunes/Makeable/Fits/Made` and `ItemRules.IsRune` forward.
`D2Dotnet.Data.TreasureClassOdds` (`GameDatabase.TreasureClassOdds`): `Chances(treasureClass)` and
`CountessChance(rune, difficulty)`, the old body verbatim, cached per class; `Runewords.CountessChance` forwards
(`CountessTarget` stays: it weighs gear). `TreasureClassOddsGoldenTests` keep the old code and compare every rune at
every difficulty, `RunewordCatalogTests` check the catalog on the installed game, and `Runewords_decisions` stays
green. Built and unit-tested only, as this run asked; no live run yet.
Deferred live check: a `--trail` town visit with runes owned (`LogMakeable`'s line lists the same runewords as
before, a base kept and a runeword made if one is due, `Runeword: ... is made.`), a fight where she uses Meteor,
Blizzard and Frozen Orb as before (Combat still on its own tables), and, at the Countess runs, the
same "Countess rune chances per run" and target as the baseline (also read-only with `D2_RUNEWORDS=1`); no new Idle or Slow line.

## Stage 13: Persistence

`IPersistentStore`, `StoreKey`, `JsonFileStore` and the typed stores in
`D2Dotnet.Automation.Persistence`. Each of the ~12 ad hoc file sites calls an adapter that reads and writes the
**same path and format**. `OffsetCache` becomes `IGameOffsetsStore` + `GameOffsets.LoadOrScan` in D2Dotnet;
`GameReader.ScanNext` stops being static.

*Working:* no learned data is lost. *Verify:* a test reads a copy of today's files; a live cold start reuses the
cached offsets and waypoints.

*Done:* `D2Dotnet.Automation.Persistence` holds `IPersistentStore` (`Get`, `Set`, and `Remove`, which the corpse
marker needed), `StoreKey` (a name and a `StoreScope`: Process, **Difficulty**, Character, CharacterDifficulty;
the Difficulty scope was added for Akara's respec marker, one per difficulty whatever the character, as today;
its `FileStem` is the file name the bot's files always had: `name[-character][-difficulty unless Normal]`),
`JsonFileStore` (one JSON file per key, written to a temporary file and moved over, thread-safe; its types come
from an `IJsonTypeInfoResolver`, a source-generated context, so the library stays AOT safe; no file uses it yet)
and `DataFolder` (`%LOCALAPPDATA%\D2Dotnet` or `D2DOTNET_DATA`; `BotFiles.Folder` forwards to
`DataFolder.DefaultPath()`). The eleven file sites call typed stores that read and write the same paths and
formats: `IWaypointStore` (`waypoints-<character>[-<difficulty>].txt`), `ILearnedClickStore` (`click-points.txt`
and `trade-heights.txt`, seeded with Akara's 166, a lock, write-through), `ISocketCountStore`
(`known-sockets.txt`), `ICorpseStore` (`corpse-pending.txt`, `gear.txt`; still one for the bot, not per
character: that fix is its own `behaviour:` commit, section 8.2), `IChosenDifficultyStore` (`difficulty.txt`),
`IUiCalibrationStore` (`ui-<w>x<h>.txt`), `IQuestProgressStore` (`cairn-stones-...txt`, `respec-used[-d].txt`),
`IAreaDifficultyStore` (`too-hard-to-level.txt`) and `GameOffsetsFileStore : IGameOffsetsStore`
(`offsets\<build>.txt`). Each keeps the old site's error handling (which writes ignore an `IOException`, which
let it through). Until the composition root (stage 14) they are read-only static properties of the SampleBot's
`BotStores` (the folder declared first). `OffsetCache` is gone: `IGameOffsetsStore` and
`GameOffsets.LoadOrScan(process, store)` are in D2Dotnet (`D2Dotnet.Memory`). `GameReader.ScanNext` is no longer
a static: it is a parameter of `ScanUnitTables(tables, next = DefaultScanNext)` (D2Dotnet has no `Tools`
namespace; the diagnostic's only caller, `D2_NEAR` with `D2_SCANNEXT`, passes it). Found on the way and fixed
first as its own commit (`behaviour:`): `Shop.TradeHeights` was declared before `HeightsFile`, so its loader read
a null path and no learned Trade height was ever read back (Asheara=142 in `trade-heights.txt`, rescanned every
run). `PersistentStoresTests` copy `Persistence/data` (files in today's formats) and check each store's reads
against the old reading code, kept verbatim, and its writes byte for byte against the old writes; the golden
tests (which read `known-sockets.txt` through the store now) stay green. Built and unit-tested only, as this run
asked; no live run yet.
Deferred live check: a cold start of the bot reuses the cached offsets (no "scan" delay, the same offsets file
`offsets\<build>.txt`, not rewritten) and the waypoints of `waypoints-<character>[-<difficulty>].txt` (no walk to
a waypoint she has); a shop at Asheara opens Trade at the learned height 142 at the first try (the `behaviour:`
fix: no rescan from 130); a waypoint taken writes the file with the same lines; the corpse marker, the respec and
Cairn Stones markers and `too-hard-to-level.txt` are read as before (no respec redone, the stones not reopened);
no new Idle or Slow line.
