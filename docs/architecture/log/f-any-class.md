# Phase F: any class

(Each stage as it was planned, then what was done. Where one says *scoped*, section 7.3 has what came of it.)


## Stage 40: Profiles and the game scope

`CharacterProfile` and its records, `ICharacterProfileProvider`,
`GameScopeFactory`, the scoped `CharacterContext`, and `Profiles.FireSorceress` built from today's tables. The
roles that read the class become scoped; `ValidateScopes` is on.

*Working:* `SorceressProfileTests` prove the profile equal to the old tables. *Verify:* a live Act 1 run,
unchanged.
Done: `D2Dotnet.Automation.Characters` holds `CharacterProfile` with `CombatStyle` (`CombatKind`), `SkillTable`,
`BuildPlan` (`StatTarget`, `SkillStep`, `StrengthRamp`, `RespecTrigger`), `MercenaryPlan`, `BeltLayout`, `BuffSpec`
and `SummonSpec`; `MercenaryKind` moved there from Town (a cross-cutting record may name nothing above L1).
`Profiles.FireSorceress` is today's build, its tables moved with their comments: SkillTableAttack's AttackSkills,
CharacterBuild.ByClass[Sorceress] with SorceressStrength (now three `StrengthRamp`s and the cap of 156), RespecQuest's
Energy rule (`RespecTrigger(Act1DenOfEvil, Energy, 45)`), KindFor's Act 2 Defensive guard, the caster belt (2 healing,
2 mana), the caster flag, the Fire Ball and Meteor mana a Teleport keeps, RangedPositioning's range 20 and half width
0.75. `ICharacterProfileProvider` (`CharacterProfileProvider`: the built-in profiles, replaced class by class, and
`Profiles.Generic(class)` for the rest; `Default` the built-in ones) and the scoped `CharacterContext` (name, class,
difficulty, seed, profile; set once). `D2Dotnet.Extensions.DependencyInjection` has `AddCharacterProfiles()` (the
provider, the scoped `CharacterContext` and `CharacterProfile`, `GameScopeFactory`), `AddCharacterProfile(profile)`
and `GameScopeFactory.Create(seed, player, difficulty)` / `Create(reader)`, returning a disposable `GameScope`. The
SampleBot registers them and gives the bot the provider and the factory; `Bot.OpenGameScope` opens the game's scope
after the first entry (Program.cs) and after every new game (`GameScopeOnEntry`, order -100, first of the
lifecycle handlers), disposing the old one, and logs "Playing <name> as a Fire Sorceress on <difficulty>."
`Bot.Profile` is the scope's profile. The roles that read the class read the profile: SkillTableAttack takes the
provider (its table is her class's profile's; a class with none, an empty table, attacks as before),
`GearEvaluator.FromProfiles` weighs the profile's plan and attack table, CharacterBuild is the runtime of a
`BuildPlan` (`From(plan)`; `ByClass` built from the built-in profiles for the golden test) and `SpendPoints` spends by
the game scope's profile. `ValidateScopes` and `ValidateOnBuild` were on since stage 14 and now guard the scoped
character and profile. Departures, and why: the records hold today's tables in today's shapes (an attack list
strongest first, stat targets and skill steps with a Strength ramp, a respec by an over-spent stat), not the
section's kolbot slots and phases, which come with the first profile that needs them (stages 43-50), so no field is
a table nobody reads; `Survival`, `Immunity` and `GearWeights` are left out for the same reason (and SurvivalOptions is
L3, which a cross-cutting record may not name); a class without a profile gets `Profiles.Generic(class)`, which gives
today's answers for that class (no attack table, no plan, KindFor's mercenary, the caster predicate's belt and flag),
not the section's GenericProfile (melee at range 3, stats to Strength then Vitality), which would change how those
classes play and comes in its own `behaviour:` commit with the first such class; the roles are not resolved from the
scope yet: the bot (a process singleton until its parts are resolved from the container) builds them, and they ask
the provider by her class, which gives the scope's profile, while the scope's `CharacterContext` holds it for the
build and for what moves next; the other readers of the class (the bind list, the Teleport reserve, the belt, the
caster predicates, KindFor, the respec gate, HazardService's own fire) stay where they are until stages 41 and 42,
which have the profile to read now. Tests: `SorceressProfileTests` (the old tables written out and held equal to the
profile: the attack table, the plan and CharacterBuild.ByClass, the Strength goal at every level and difficulty, the
respec rule at every Energy, the style; for every class the mercenary, belt, caster flag and reserve, no table and no
plan without a build, the gear's weights from the profile equal to the old ones; the provider's replacement; the game
scope's character, one scope per game, the context set once, the profile not resolved outside a scope, a singleton
capturing it refused); the golden `ClassCombat` and `CharacterBuild` decisions unchanged; SkillTraitsTests read the
profile's table. Built and unit-tested only, as this run asked.
Deferred live check: a `--trail` Act 1 run, unchanged against the baseline: the log's "Playing <name> as a Fire
Sorceress on Normal." at the start and again after each new game (one scope per game, the old one gone); the attack
choices as before (Fire Ball at packs, Fire Bolt at weak ones, Meteor at a pack standing still, screenshots mid-fight);
a level-up's stat and skill points spent as before (Strength towards the ramp, the rest Vitality; the skill plan's
next step); the gear swaps and "Carried, not sold" lines as before; no new Idle or Slow lines.

## Stage 41: Class checks out of combat and movement

`Class == Sorceress` at Bot.cs:2284 and 4060, `OwnFire` and the
Teleport reserve (2958) move to the profile; the Teleport branches become `IMovement.Can(Blink)` and
`CanCrossHiddenWalls`; Teleport is bound only when a mobility needs it; `CastTiming` from FCR breakpoints is a
`behaviour:` commit.

*Working:* golden tests equal for the Sorceress. *Verify:* a live Sorceress run, unchanged; a test character
with no Teleport walks the same route.
Done: `CharacterProfile.OwnGroundFire` holds HazardService's OwnFire (the same four names, matched ignoring case), so
`GroundFire` leaves out her profile's own fire instead of asking `Class == Sorceress` (the service takes the profile
provider; `Profiles.Generic(Sorceress)` keeps the names, the other classes have none). `Bot.CanCast`'s Teleport reserve
is the profile's `MobilityManaReserve`, kept for a skill one of her mobilities casts (Teleport), unless fleeing. The
Teleport branches ask the movement: `IMovement` gained `Can(kind, MoveContext)` (her as the caller read her, fleeing
or not), `Has(kind)` (the skill and the mana wherever she stands, in town too; `IMobility.Has`) and `RequiredSkills`;
`MoveRequest.Only` limits a move to one kind. The curse's hops, Diablo's beam dodge and the approach's hop are
`Can(Blink)` then `Move` with only a blink (no walk after, as before); the kite's `canHop` and the walk's
`TeleportTravel` are `Can(Blink, her)`; the moat asks `Has(Blink)` (the quest starts in town, where `Can` says no);
`HiddenWallStuckHandler` takes the mobilities and crosses with the first usable one that `CanCrossHiddenWalls`.
`ILegacyFight` lost `TeleportTo`; `Kite` and `CurseEvasion` no longer take the seam. The keys bound are the attack
skills, the movement's `RequiredSkills` and the tome (`ClassCombat.SkillsToBind(bot)`), the old list for the
Sorceress. Two `behaviour:` commits: `CastTiming.For(her)` waits her faster cast rate's breakpoint
(`MainPlayer.CastingFrames` at 40 ms a frame plus the 30 ms the old 550 held over 13 frames: 550 ms at 0% as before,
470 at 20%, 390 at 63%, 350 at 105%; `FromBreakpoints = false` the old time); and the out-of-mana rule of
`DefaultSurvivalPolicy` (Bot.cs:4060) asks the context's `UsesMana`, filled from her profile, so every build that
lives on mana waits for it or leaves, not only a Sorceress. Departures, and why: `OwnGroundFire` is a table on the
profile, not derived from her skills' missiles in missiles.txt as section 6.3 has it: two of the four (Fire Wall's,
Blaze's) come from skills not in her attack table, so a derivation from her table would change what she steps out of;
`SkillTraitsTests` still proves each is made by a Sorceress skill. The gates use `Can(kind, context)` beside section
5.3's `Can(kind)`, as each read her at its own moment (and fleeing or not); the walk's hops still go through
`TeleportMobility` and the planner (a second blink would need its own planning, which comes with the Warlock's
`BladeWarpMobility`). The D2_TELERANGE diagnostic keeps `CanCast(Teleport)`: it measures Teleport itself. The 7 caster
predicates, the belt, `KindFor` and the respec gate are stage 42's. Tests: `ClassChecksTests` (the fire and reserve
equal the old ones for every profile), `MovementTests` (with and without Teleport: `Can`, `Has`, `RequiredSkills`, a
blink-only move doing nothing, a character with no Teleport walking the same route, keys and aim as one without the
mana; the keys bound), `StuckDoorsWarpsTests` (no wall hopped without a wall-crossing mobility), `CastTimingTests`
(each Sorceress breakpoint), `DefaultSurvivalPolicyTests` (the mana rule by `UsesMana`); the fight tactics' golden
fake logs a blink in the old words, so `FightTactics.txt` is unchanged. Built and unit-tested only, as this run asked.
Deferred live check: a `--trail` Sorceress run through Act 1 and the Durance of Hate, unchanged against the baseline:
the keys bound as before (Teleport on its key after a new game), "Teleport path to X" and the hops as before, with
"Teleported N times ...: a cast N s" no slower (at 0% FCR 0.55 s a cast as before; with FCR gear on, the cast's wait
shorter and no new "No Teleport: cast at ... but she did not move" lines), her own Meteor flames and Fire Wall not
stepped out of (no "Fire on the ground: meteorfire"), the curse's "teleporting away" and a hidden wall's "Blocked:
teleported over it" still teleports, Mephisto's moat used (the moat quest's "to Mephisto, for the moat trick"),
screenshots of a hop, a fight and the moat; no new Idle or Slow lines. Then a character with no Teleport (a new
Paladin or Barbarian, or the Sorceress before level 18) walks the same route in Act 1: no Teleport bound, no "No
Teleport" lines, the walk's stuck chain going round a hidden wall, the curse's rule letting the fight go on.

## Stage 42: Class checks out of items and town

The 7 caster predicates become `Profile.UsesMana`; `SpellElement`,
`ElementSkills` and `ManaPerEnergy` (ItemRules.cs:83-118) come from the profile and `SkillTraits`; belt and
spares from `Profile.Belt`; `KindFor` from `MercenaryPlan`; the respec gate (Quests.cs:1213-1215) from
`RespecTrigger`; the overlay's tree names from skilldesc for every class.

*Working:* the Sorceress values are equal (tests). *Verify:* a live town visit and a gear swap.
Done: the caster predicates read the profile's `UsesMana`: `GearEvaluator.NeedsOf` (her class's profile through the
provider it is given, the built-in ones by default), `DefaultSurvivalPolicy` (the context's `UsesMana`, else the
class's built-in profile: one rule now for the mana before healing and for the out-of-mana wait) and
`ProfileRestockPlan.UsesMana` (Shop.cs's three copies); `Profiles.Generic` holds the one copy of the class table left,
for classes without a build. `CharacterProfile` gained `LifePerVitality` and `ManaPerEnergy` (NeedsOf's class tables,
the Fire Sorceress's 2 and 2), and `BeltLayout` the spares `SpareHealing` and `SpareMana` (6 and 14 for every class, as
before; the restock plan's, the gold's and the sale's numbers read them). The gear's `SpellElement` is the element
(`SkillTraits`, skills.txt's EType) most of her build's main attacks share (the maxed attacks, weighed 12; since 14 December 2026 by the damage a level adds, `SkillWorth`), and
`ElementSkills` the weights of the skill pages those attacks are on: Fire and her fire page (42) for the Fire
Sorceress, as before. The belt's columns are `ProfileRestockPlan.LayoutOf(profile.Belt, special)`: a boss's antidotes or
thawing potions take the last column and a mana column stays before it (healing, healing, mana, the special one, for
every layout of today). `MercenaryService.KindFor(class, difficulty)` is the profile's `MercenaryPlan` on the difficulty
played (the static class table is gone). The respec gate is `RespecQuest.Wanted(profile, player, completed)`: the
plan's `RespecTrigger` (the Den of Evil's reward, Energy above 45), the quest asked last; a build without one never
respecs, as no other class did. The overlay's skill card names each tree from the game's tables for every class
(`Localization.GetSkillTreeName`: charstats.txt's `StrSkillTab1` to `3` by skilldesc's page, the item line's string
without its number, "to" and "Skills": "Fire", "Poison and Bone", "Offensive Auras"), sent with each skill line; the
Sorceress's colours stay. Departures, and why: the tree names come from charstats.txt and the string tables, not
skilldesc.txt, which holds only the page number (the game's own tab labels are split over several strings,
"StrSklTree" pieces, while the item line's string is one per tree); a Sorceress with no build of her own (no built-in
one replaces the Fire Sorceress today) has no spell element instead of Fire, as the element is now her build's;
`LifePerVitality` and `ManaPerEnergy` keep NeedsOf's numbers (charstats.txt's are other for the Barbarian, 4 life, and
the Assassin, 1.75 mana), to change in a `behaviour:` commit with the first such build; `HireIn` is not read yet (he is
hired at Greiz, as before). Tests: `ClassChecksItemsTownTests` (the old code written out: the gear's needs for every
class, the Fire Sorceress's fire page, a cold build's element and page, a build without a plan; the belt for every
class and special potion, a mana column kept; the spares; the mercenary on every difficulty; the respec gate at every
Energy with the quest done or not, the quest asked last; every class's tree names from the installed game); the
existing `SorceressProfileTests`, `ItemsTests`, `DefaultSurvivalPolicyTests` and `TownServicesTests` against the old
tables. Built and unit-tested only, as this run asked.
Deferred live check: a `--trail` town visit of the Sorceress and a gear swap, unchanged against the baseline: the belt
refilled healing, healing, mana, mana (mana, antidote with Andariel or Radament ahead; thawing with Duriel next),
spare healing and mana potions bought up to 6 and 14 and the same ones kept at the sale; "The mercenary is
Act2Defensive" as before (no swap of a geared one); a gear swap with the same "Carried, not sold" scores (her fire
gear still weighed for Fire); no respec while her Energy is 45 or less (respec-used files untouched); the overlay's
skill card headed "Fire", "Lightning", "Cold" in their colours (a screenshot of it); no new Idle or Slow lines.

## Stage 43: New roles

`MeleeSwing` (hover held), `MeleePositioning`, `HammerPositioning`, `TrapPlacement`,
`IBuffStrategy`/`ProfileBuffs`, `ISummonStrategy`/`ProfileSummons`, `IImmunityPolicy`, the Buffs interjection
and `GenericProfile`. Then one `behaviour:` commit turns on Frozen Armor for the Sorceress.

*Working:* the Sorceress has no buff until that commit. *Verify:* the contract tests; a live Sorceress run with
Frozen Armor kept up (screenshots of the state icon).
Done: `IPositioning` (Combat) with one role per combat kind: `RangedPositioning` answers it from `WayToClearShot`,
`MeleePositioning` (within `CombatStyle.AttackRange`, new beside the record's positional members with a default of 3,
the ground between walkable, the spot by the walk round a wall) and `HammerPositioning` (the target 1 to 3.5 away
with a clear line, every subtile within 2 of her walkable; a corridor spot only when no open one). `MeleeSwing` swings
a melee build's round (0.9 s, a click every 120 ms) with the target held as the hovered unit and the click not
standing still so the game walks her into reach; `SkillTableAttack` uses it for a `Melee` profile, the staff stays a
caster's click. `TrapPlacement` (the spot 3 from the target on the line to her, five traps at most, the table's first
trap skill) with the `LayTraps` tactic (1650, Trapper only: lays the missing ones, then waits by them, their work
counted as attacks); the Assassin's trap units join `Monster.IsPet`, so they are never targets. `MoveIntoReach` (1250)
walks a melee or stationary build to its positioning's spot; `ForCombatKinds` wraps `AvoidRetaliation`,
`LineOfSight`, `Kite` and `ClearLine` (section 5.3's `AppliesTo`): off for a melee or stationary build.
`CasterMeleeGiveUp` passes unless `Style.MeleeIsFallback`. `SkillCast` casts once at herself, a unit (held as the
hovered unit) or a spot through the skill's key. `IBuffStrategy`/`ProfileBuffs` (`BuffMoment` Arrival, BeforeBoss,
Lapsed: each `BuffSpec` whose state is missing, from its level, out of town, with its mana and key; a cast whose state
does not show in 600 ms waits 10 s) and `ISummonStrategy`/`ProfileSummons` (each `SummonSpec` while fewer of its
`Units` stand within 40, no enemy within 15 but before a boss); the `BuffInterjection` (Navigation, priority 150: after
the fight on the way, before the pick-up) asks both at each step of a walk, `BossFighter` before a boss.
`IImmunityPolicy`/`ProfileImmunityPolicy` read the profile's new `ImmunityFallback` (a secondary skill, a curse once a
fight, the mercenary, else skip); `ImmuneTarget` acts on its plan (a cast through `SkillCast`, "left to the
mercenary", or the old "immune to every attack"). The bind list is the profile's `SkillsToBind()` (attacks, buffs,
summons) through `SkillTableAttack.SkillsToBind(profile, mobility)`. `Profiles.GenericProfile` is section 6.1's (melee
at 3, Vitality after the gear's Strength, walking only, Act 2 Might, belt 3/1). The SampleBot wires all of it; the
golden fight chain mirrors it (`FightTacticsSplit.txt` unchanged). Then `behaviour:` turns on Frozen Armor for the
Fire Sorceress (`Buffs = [FrozenArmor]`), bound after her attacks.
Departures, and why: `IPositioning`, `IBuffStrategy` and `ISummonStrategy` are synchronous and take her as read
(stage 28's and 36's departures), with `Wants` beside `KeepUp`/`Maintain` for the interjection's question at each step;
the cast at herself is the `SkillCast` class, not a member of `ISkillCaster`, as the aim and hover are still the bot's
(`ILegacyAttack`). `GenericProfile` is given only to a class value the library has no name for: the eight classes
keep `Profiles.Generic` (today's answers) until their own profile comes, as giving them a melee profile would change
how they play without a live proof. The immunity's curse is tried once a fight without reading its strength on an
immune monster, and a required boss immune to everything stays the boss fight's new game (a tick does not know which
monsters are required). `TrapPlacement` is a static role with the `LayTraps` tactic, not an `IAttackTactics` hook (one
hook per attack, the Sorceress's Meteor's). The trap units of Wake of Fire and the sentries come from monstats.txt's
names as the library has them (`WakeOfDestruction`, `ChargedBoltSentry`, `LightningSentry`, `InfernoSentry`,
`DeathSentry`), unproven live. Tests: `NewRolesTests` (the generic profile and the provider's fallback; reach, a wall,
the way round; the spiral, the open, a corridor; the traps' spot, count and skill; buffs and summons due and not; the
immunity's order and every built-in profile skipping; the gate; a cast by its key, none without, a key that failed;
the bind list with buffs; the skill's words), `SorceressProfileTests` and `SkillCastingTests` (Frozen Armor bound after
her attacks). Built and unit-tested only, as this run asked.
Deferred live check: a `--trail` Sorceress run through Act 1 (a new game, the Blood Moor, the Den of Evil, Blood
Raven): Frozen Armor bound on a key after a new game, "Frozen Armor put on (on arrival)" on entering an area and "(it
had worn off)" later, "putting on Frozen Armor" on the panel, the state icon by her life globe in the screenshots,
"(before the boss)" before Blood Raven; no "did not show on her" lines; fights as before (no new "left to the
mercenary", no `LayTraps` or `MoveIntoReach` lines, the same tactics in the log), and no new Idle or Slow lines (a
cast is one key, one click and at most 600 ms for the state).

## Stage 44: Paladin

`Profiles.Hammerdin`; a fresh Paladin from level 1 to Blood Raven, then to the respec at 19.

*Working:* the Sorceress run is untouched. *Verify:* the Paladin's own trail: melee kills, Holy Shield up, the
respec, the first hammers.
Done: `Profiles.Hammerdin` is the Paladin's built-in profile (`Profiles.Builtin`, so the provider gives it to every
Paladin), marked `Preview` ("Playing <name> as a Hammerdin (a new build, not yet proven in a live run) on Normal.").
Before the respec she is `Melee` (reach 3, not a fallback) with the table Zeal, Sacrifice, swung through `MeleeSwing`
(the target held as the hovered unit); a `CombatPhase` from her first point in Blessed Hammer makes her `Stationary`
with Blessed Hammer first (`HammerPositioning` through `MoveIntoReach`, the ranged tactics off by `ForCombatKinds`,
the hammers cast in the attack's burst standing still). The provider's `For(player)` gives the phase she plays
(`CharacterProfile.AsPlayed`, each phase's profile made once), so every role that asks it by her follows the respec;
`For(class)` stays the first stage. Her `Auras` (Concentration, Holy Fire, Might: the best she has points in) are held
on the right button: `ProfileBuffs` holds the aura again at each step of a walk once an attack took the button
(`AuraDue`, `SkillCast.Hold`: a key, no click; "Holy Fire held as her aura (...)" once per change, "holding Holy Fire"
on the panel), and `MeleeSwing` holds it while she swings with the left button (no Zeal yet, or none affordable).
Holy Shield is her buff from 24. The plan: Strength as the gear asks, Energy to 25 with the points of 12 and 13
(`StatTarget.FromLevel`), the rest Vitality; Might 2, Sacrifice 3-5, Holy Fire 6-9, the points of 10 and 11 saved
(`SkillStep.SavePoints`) for Zeal and Charge at 12 (with Smite, which Charge needs), then Holy Fire. The respec is
`RespecTrigger(Den of Evil) { AtLevel = 19, OnlyOn = Normal }` (`Holds`; `RespecQuest.Wanted` takes the difficulty),
and `BuildPlan.AfterRespec` spends the reset's points (`BuildPlan.Current`: once the reset was used on its
difficulty, or on any later one): Strength 43 then the Sorceress's gear ramps from 43 to a Spirit Monarch's 156,
the rest Vitality; Blessed Hammer and Concentration 2 (their most at 19), Charge 1, Vigor 2, the rest Blessed Aim
(6 at 19, 8 at 21), Holy Shield at 24, then the hammers maxed, Vigor, Concentration, Blessed Aim. The gear weighs a
build by where it goes (`GearEvaluator.FromProfiles`: the plan after the respec, the last phase's attacks; the
Sorceress has neither). Blessed Hammer is magic (`SkillTableAttack`'s element table) and passes through monsters;
a magic immune is left to the mercenary (`ImmunityFallback(Mercenary: true)`). Mercenary Act 2 offensive (Might in
Nightmare) on every difficulty, belt 2/2, `UsesMana`, life 3 and mana 1.5 a point, no Teleport reserve.
Departures, and why: the attack table keeps today's list shape (strongest first, a skill without points never
chosen) with the respec's change of style as a `CombatPhase` keyed by a skill's points, not section 6.1's
`SkillTable.ByLevel` by level (the switch is the respec, whenever it comes); the left skill cannot be set without the
screen yet (SkillBinder's icon search), so Zeal and the hammers go on the right button and the aura is down while they
are cast, held again between attacks (section 6.1 has the hammers on the left, Concentration on the right);
`UsesMana` is true and the belt 2/2, not the sketch's false and 3/1, as a hammer costs 5 mana and more and she lives on
potions after the respec; the respec is asked from 19 in Normal by the quest runner (the respec quest comes early in
its list), not "before Act 3's Guardian" (it runs as soon as it is wanted, before any later quest); the reset's skill
numbers are those level 19 allows (a skill takes at most her level less its own plus one) so its points are spent at
once, a point the game refuses still waiting as before (no change to the Fire Sorceress's spending); Charge is in the
plan (Holy Shield and her leveling need it) but is not an `IMobility` (she walks; a charge as a way of moving needs its
own live proof); `Survival = SurvivalOptions.Melee` is not there (stage 40 left `Survival` out of the profile). The
tests that held "every class gives the old answers" hold them for the classes still on `Profiles.Generic`, the
Paladin's old answers read from `Profiles.Generic(Paladin)` (`NewBuilds`). Tests: `HammerdinProfileTests` (the
profile and its preview mark; the phase by her skills, the provider's, the ranged tactics off in both stages; the
aura by her points and when it is held again; Holy Shield from 24; the bind list of both stages, the shield and the
auras; belt, mercenary, immunity; the respec at 19 in Normal only, the Den of Evil asked last, the Sorceress's rule
unchanged; the plan after the respec; her skill points level by level from 2 to 30 with the game's skill table, the
reset at 19; her stats; the gear weighed by the hammers), and the old-answer tests above. Built and unit-tested only,
as this run asked. (The golden `Teleport_decisions` fails since stage 28 moved `NextTeleport` out of the bot, not
from this stage.)
Deferred live check: a fresh Paladin with `--trail` from level 1: "Playing <name> as a Hammerdin (a new build, not
yet proven in a live run) on Normal."; her points as the plan (Might at 2, Sacrifice 3 to 5, Holy Fire from 6, Zeal
and Charge at 12, Energy at 12 and 13); melee kills in the Blood Moor and the Den of Evil with Zeal swings (the
target held, she walks into reach; screenshots mid-swing), no "walking into reach" loops or "no place in reach";
"Holy Fire held as her aura" and the aura's ring round her in the screenshots between fights; Blood Raven killed;
at 19 in Normal "Respec at Akara" run once (respec-used.txt written), the points spent by the plan after it (Blessed
Hammer 2, Concentration 2, Blessed Aim 6), the keys bound again (Blessed Hammer, Concentration); then the first
hammers: she stands with the target on the spiral (`HammerPositioning`), hammers in the screenshots, kills; a magic
immune "left to the mercenary"; Holy Shield put on from 24 ("Holy Shield put on (on arrival)", its icon by the life
globe); mana potions drunk before healing while life holds; no new Idle or Slow lines (a held aura is one key press).
The Sorceress's run unchanged (no aura lines, no "preview").

## Stage 45: Necromancer

(`BoneNecro`): Clay Golem, Bone Armor, the Corpse Explosion follow-up. *Verify:* a fresh
character to Blood Raven and the Countess, with its trail.
Done: `Profiles.BoneNecro` is the Necromancer's built-in profile (`Profiles.Builtin`), marked `Preview` ("Playing
<name> as a Bone Necromancer (a new build, not yet proven in a live run) on Normal."). `Ranged` (cast range 20, half
width 0.75, the wand a fallback) with the table Bone Spear, Teeth (the table takes the strongest with 4 points: Teeth
until Bone Spear has them); both are magic (`SkillTableAttack`'s element table) and Bone Spear passes through
monsters. Bone Armor is her buff (once she has its point, at 14), the Clay Golem her summon (`SummonSpec` with
`MonsterId.ClayGolem`, from 6). The profile's new `CorpseFollowUp` (Corpse Explosion) is cast by
`CorpseExplosionFollowUp`, an `IAttackTactics` before each attack's aim: of the corpses (`ReadCorpses`, mode 12, within
her cast range, each tried once an area) the one whose blast (4 subtiles and half a subtile a level: the description's
2.6 yards and a third of a yard a level) catches the most living enemies, two at least or an elite, cast at as the
game's hovered unit (`SkillCast.AtUnit`), "Corpse Explosion on a dead Zombie: ... round it" in the log. The
attack's hook is an `AttackTacticsChain` (the Sorceress's Meteor, then the corpse; each does nothing without its
skill), and the bot's `PackOpener` is the Meteor's own. A magic immune: `ImmunityFallback.AtCorpse` (new, after the
secondary skill) asks `CorpseExplosionFollowUp.TakeCorpseNear` for a corpse whose blast catches it, and `ImmuneTarget`
casts at the corpse the plan names (`ImmunityPlan.Corpse`); then Amplify Damage once a fight, then the mercenary. The
bind list adds the corpse skill and the immunity's skills (`ImmunityFallback.Skills`; none for the builds before).
The plan (Maxroll's leveling guide): Strength as the gear asks, Energy to 35 with the points of 2 and 3, Strength to 25
from 12 and to 47 from 17, the rest Vitality; Teeth from 2 (with the Den of Evil's point), Clay Golem 6, Teeth to 9,
Amplify Damage 11, Iron Maiden 12, Teeth 13, Bone Armor 14, Bone Wall with Radament's point and 15-16, Corpse
Explosion 17, Bone Spear 18-20, then Corpse Explosion with Izual's points. The respec is
`RespecTrigger(Den of Evil) { AtLevel = 26, OnlyOn = Nightmare }` (Nightmare's Akara), and `AfterRespec` spends the 29
points: Corpse Explosion 10, Bone Spear 9 and Bone Prison 3 (their most at 26; Teeth, Bone Armor, Bone Wall on the
way), the golem and Amplify Damage 1, the rest Bone Wall, then Bone Spear, Bone Prison, Bone Wall and Teeth maxed;
Strength as the gear asks, the rest Vitality. Mercenary Act 2 defensive, belt 2/2, `UsesMana`, life and mana 2 a
point, no Teleport reserve: today's answers for a Necromancer.
Departures, and why: the table keeps today's list shape with no boss skill of its own (section 6.2's "Bone Spear (+Bone
Prison)"): Bone Prison and Bone Wall are in the plan but not cast, as a wall round a boss is a placement no role makes
yet; Iron Maiden is in the plan but not cast (a curse before a boss is no role yet), Amplify Damage only at an immune;
the follow-up is a hook of `SkillTableAttack` in a chain, not a decorator (stage 36's departure); the blast's radius is
the description's yards at two thirds of a yard a subtile, unproven live; the reset's numbers are what level 26 allows,
so its points are spent at once (a point the game refuses later still waits, as before). Tests:
`BoneNecroProfileTests` (the profile and its preview mark; the table and the ranged tactics; Bone Armor and the golem
due; the bind list, the Sorceress's and the Hammerdin's unchanged; belt, mercenary and the old answers kept; the
blast's radius; the corpse picked (two or an elite, the most caught, the nearest, range, used, dying, beside an
immune); the immunity's corpse, curse and mercenary in order; the chain; the respec at 26 in Nightmare only and the
plan after it; her skill points level by level from 2 to 30 with the game's skill table and the reset at 26; her stats;
the gear weighed by Bone Spear); `NewRolesTests` and `SorceressProfileTests` read the new builds' own tests. Built and
unit-tested only, as this run asked. (The golden `Teleport_decisions` fails since stage 28, not from this stage.)
Deferred live check: a fresh Necromancer with `--trail` from level 1 to Blood Raven and the Countess: "Playing <name>
as a Bone Necromancer (a new build, not yet proven in a live run) on Normal."; her points as the plan (Teeth from 2,
Clay Golem at 6, Energy at 2 and 3, Strength at 12 and 13); Teeth kills in the Blood Moor and the Den of Evil (fights
from afar, screenshots mid-fight); "Clay Golem cast (1 missing)" after a new game and when he dies, the golem beside her
in the screenshots and never a target; "Bone Armor put on (on arrival)" from 14 and its icon; from 17 "Corpse Explosion
on a dead ...: ... round it" and the pack round the corpse dying in the screenshots (if the blast misses, the radius
is wrong: measure it); a magic immune "hit with Corpse Explosion (a dead ... beside it)" or "cursed with Amplify
Damage", else "left to the mercenary"; Blood Raven and the Countess killed; mana potions drunk before healing while
life holds; no new Idle or Slow lines (a corpse's cast is one key and one click). The Sorceress's and the Hammerdin's
runs unchanged (no corpse lines).

## Stage 46: Barbarian

(`WarCryBarb`): Leap as a mobility, the shouts, the Act 1 Fire Rogue. *Verify:* to Blood Raven,
with its trail.
Done: `Profiles.WarCryBarb` is the Barbarian's built-in profile (`Profiles.Builtin`), marked `Preview` ("Playing <name>
as a War Cry Barbarian (a new build, not yet proven in a live run) on Normal."). `Melee` (reach 3, not a fallback) with
the table War Cry, Bash (the table takes the strongest with 4 points: Bash until the respec), swung through `MeleeSwing`
with the target held. Bash and War Cry are physical: `SkillTableAttack.Physical` (the damage resistance stops them; apart
from `Elements`, which `SkillTraitsTests` hold to skills.txt's EType, where a physical skill has none), and War Cry hits
round her (`AroundHer`, counted with the area skills for a pack); a physical immune is left to the mercenary
(`ImmunityFallback(Mercenary: true)`). The shouts are `BuffSpec`s kept by `ProfileBuffs`: Battle Command first (a skill
more for Battle Orders), Battle Orders, Shout, each from her first point. `LeapMobility` (new, `Movement`) is Leap as a
way of moving: a `Dash` (over monsters, not through a wall: no blink rule takes it, `CanCrossHiddenWalls` false), landing
as far along a line clear of walls and missile barriers as its points reach (`Reach`: the description's 4.6 yards at a
point towards 20 with the game's diminishing returns, two thirds of a yard a subtile, less one), cast as Teleport is
(its key, the cursor on the landing, a right click, a second for her to move); scored above the run when fleeing (an
escape: the fire and lightning dodges), below the walk otherwise (tried once the walk did not get her there). The bot's
`Mobilities` are Teleport, Leap and the walk for every class (none can use Leap without the skill; the bind skips a
skill she lacks). The mercenary: `MercenaryKind.Act1Fire` on every difficulty, `HireIn` the Rogue Encampment;
`MercenaryService` hires at the plan's town and hirer (`TownNpcs.Of(HireIn).Hireling`: Greiz in Lut Gholein for every
build before, the same), and a Rogue's kind is read from the arrows that fly within 5 of him (`IsRogueKind`: a fire
arrow or a cold one; not judged before he shoots), as a Rogue puts no aura on her; a cold one is swapped as Greiz's
were (Kashya's next entry, up to four, with 10,000 gold, never one who wears gear). `MercenaryScore` keeps a fighter's weighing with no
build (it borrowed the Barbarian's needs, which have his War Cry skills now; `Runewords_decisions` showed it). The plan
(Maxroll's Barbarian leveling guide, for one weapon and a shield): Strength as the gear asks, Dexterity to 35 with the
points of 8 to 10, Strength to 41 from 11, the rest Vitality; Bash 4 by the Den of Evil, the point of 5 saved for Leap at
6, Bash to 12, Howl and Shout (with Radament's point), Taunt, Battle Cry at 18, Increased Stamina, Battle Orders at 24,
Increased Speed, Bash to 20 with every point the others cannot take yet, Battle Orders to 5, War Cry at 30, Battle
Command, then War Cry. The respec is `RespecTrigger(Den of Evil) { AtLevel = 31, OnlyOn = Normal }`; `AfterRespec`
spends the 34 points: War Cry 2, Battle Orders 8 and Battle Command 2 (their most at 31), Leap, Increased Speed and
Natural Resistance 1 (with what they need), Bash 1, the rest Battle Cry (13), then War Cry maxed, Battle Cry, Taunt,
Howl; Strength 43 and Dexterity 60, Dexterity 65 from 34 and 70 from 38, the rest Vitality, Strength then as the
Hammerdin's ramps. Belt 3/1, `UsesMana` false, life 3 and mana 1.5 a point, no Teleport reserve: today's answers for a
Barbarian.
Departures, and why: the guide levels with two weapons (Double Swing at 6, Frenzy at 24, Double Throw) and Mace Mastery
for scepters; `GearEvaluator` has no off-hand weapon nor a weapon's kind, so the table has no two-weapon skill and those
points go into Bash (the guide's attack before Double Swing); the guide's saves before Battle Cry and Battle Orders are
left out (three points stood unspent for levels each, which Bash takes) and Shout comes with Howl, not at 21 (a melee
build's defense, cheap); the respec is Akara's at 31 in Normal, not after the Cow Level (no role runs it), and leaves out
the guide's single points in Whirlwind, Concentrate (with Stun), Leap Attack and Mace Mastery, which nothing casts, for
Battle Cry (a War Cry synergy) and Battle Command's second point; the guide's Dexterity "for 50% block" from 40 has no
form (no block chance is read), so its numbers are targets; Battle Cry, Howl and Taunt are not cast (a cry before an
attack is no role yet), only War Cry; `UsesMana` stays false though War Cry costs mana (today's belt and survival for a
Barbarian; without the mana she bashes or swings); Leap is a `Dash`, not section 5.9's mobility for the moat or the hops
past packs (it does not cross walls or water), and is not used to travel (one point reaches 7 subtiles: no faster than
running); the Rogue's kind is read from his arrows (missiles.txt's names and elements), unproven live; the hire has no
level rule (the guide's Rogue comes at 20). Tests: `WarCryBarbProfileTests` (the profile and its preview mark; melee
with War Cry then Bash, the ranged tactics off, no two-weapon skill; the shouts due in order, once on him, in town,
without mana; the bind list with Leap, the Bone Necromancer's unchanged; belt, caster flag and the gear's numbers kept,
the Act 1 Fire Rogue from Kashya, the others' Greiz; a Rogue's kind by his arrows; the respec at 31 in Normal only and
the plan after it; his points level by level from 2 to 34 with the game's skill table, none left standing before the
respec, the reset at 31 spending all 34; his stats; the gear weighed by War Cry, not as a caster), `MovementTests`
(Leap's reach and landing, its kind, use, score, cast, key and an escape by it); the tests that held the Barbarian as a
class without a build hold the Druid. Built and unit-tested only, as this run asked. (The golden `Teleport_decisions`
fails since stage 28, not from this stage.)
Deferred live check: a fresh Barbarian with `--trail` from level 1 to Blood Raven: "Playing <name> as a War Cry
Barbarian (a new build, not yet proven in a live run) on Normal."; his points as the plan (Bash from 2, Leap at 6, Dex
at 8 to 10, Strength at 11); Bash kills in melee in the Blood Moor and the Den of Evil (the target held, he walks into
reach; screenshots mid-swing), no "walking into reach" loops; a Rogue hired at Kashya ("Hired a mercenary at Kashya
(the list's entry 1)"), then "The mercenary is Act1Fire (his arrows are of its element)" or, for a cold one, "is not
Act1Fire" and Kashya's next entry at the next visit (if neither line comes once he shoots, the arrows' names or elements
are not "firearrow"/"fire": read the missiles near him); a fire or lightning dodge by Leap once he has it (the leap's
length in the screenshots against `Reach(1)` = 5 subtiles: measure it), no "No Leap: cast towards ... she did not move"
lines; from 15 "Shout put on (on arrival)" and its icon; Blood Raven killed; healing drunk first; no new Idle or Slow
lines (a shout is one key and one click, a leap one cast). Later, past the deferred run's reach: Battle Orders from 24
and Battle Command from 30 put on in that order; War Cry from 30 in packs (stunned packs in the screenshots); at 31 in
Normal "Respec at Akara" once and War Cry the attack after it. The Sorceress's, the Hammerdin's and the Bone
Necromancer's runs unchanged (no Leap lines, Greiz as before).

## Stage 47: Amazon

(`Javazon`): javelins and bows, the Lower Resist wand rule. *Verify:* to Blood Raven, with its trail.
Done: `Profiles.Javazon`, the Amazon's built-in build, `[Preview]` (Maxroll's Amazon leveling guide, read
2026-12-11): ranged at 20 (the Fire Sorceress's style), the base table Poison Javelin, Fire Arrow, Magic Arrow; a
phase from Exploding Arrow (Exploding Arrow, Fire Arrow, Magic Arrow) and one from Lightning Fury (Lightning Fury).
Points: Fire Arrow 4, Magic Arrow 1 (the Den of Evil's point), Poison Javelin 5 (6 to 10), Multiple Shot 1, Exploding
Arrow 20 (12 to 31), then Fire Arrow; stats Dexterity 28 and Strength 27 from 12, Energy 30 from 14, the rest
Vitality. The respec is `RespecTrigger(Den of Evil) { AtLevel = 38, OnlyOn = Nightmare }`; `AfterRespec` spends the
42 points: Lightning Fury 9 (its most at 38; Poison Javelin, Lightning Bolt and Plague Javelin on the way), Pierce 5
(Critical Strike, Penetrate), Dodge, Avoid and Evade 1, the rest Charged Strike (18, 19 at 39; Jab and Power Strike
on the way), then Lightning Fury, Charged Strike, Lightning Bolt and Power Strike maxed; Strength 50 and Dexterity 110
at 38 (125 from 44, 140 from 50, 165 from 60), the rest Vitality, Strength then as the Sorceress's ramps. Immunity
`Curses: [Lower Resist], Mercenary: true`; the Act 2 Might mercenary (today's for an Amazon); belt 2/2 and `UsesMana`
(every attack of hers costs mana); life 2 and mana 1.5 a point as today. The roles for "javelins and bows":
`GameDatabase` reads skills.txt's `itypea1-3`/`etypea1-2` (the weapon a skill is cast with: `SkillInfo.Weapons`,
`ExcludedWeapons`), itemtypes.txt's `Shoots` and misc/weapons' `maxstack`; `Items.WeaponSkills` says whether the worn
weapon casts a skill (a bow with a quiver that has arrows, javelins with throws left, any weapon for a skill that names
none; the swap's hands do not count), and `SkillTableAttack` chooses only among the skills her weapon casts (and
`CanHurt` reads only those); `GearEvaluator.WeaponsWanted` is the weapon type of her first attack with points, and a
weapon of it is worth `WeaponFitWorth` (40) over one that is not, while one that is not never replaces one that is;
the swap's items are no longer weighed as worn. The ammunition: the `Ammunition` town step buys a quiver of arrows
(bolts for a crossbow) at the town's smith while no spare is carried and puts the fullest carried one in her other
hand when hers is out or under a quarter; `SellPolicy.Keeps` keeps the spare; the javelins' throws count as
durability (`Bot.LowestDurability` takes `WeaponSkills.ThrowsLeft`), so the smith's repair fills them. The Lower
Resist wand rule: `Items.SwapCurses` wants the immunity's curses she has no points in from Nightmare and level 30;
`BaseHunter` (the look over the shops) buys the shop's one-handed weapon with the most charges of it (at least 5),
the `WearOnSwap` town step puts a carried one on the weapon swap (inventory open, swap key, the weapon slot, swap
back), and the sale keeps it; `ProfileImmunityPolicy` plans the curse `OnSwap` when she cannot cast it but the swap
holds it, and `ImmuneTarget` casts it through `Combat.WeaponSwapCast` (the swap key, the skill seen in her list, bound
if it has no key, cast at the monster as a unit, swapped back in a `finally`; a failure ends the fight as "immune to
every attack"); `World.CurseMarks` notes the curse on the monster for 15 s, and `MonsterQueries.Resistance` takes
Lower Resist off (31 at level 1 to 70; a fifth of it off an immune, the game's rule), so her element counts again
where it now breaks the immunity. `SkillTableAttack`'s elements and area skills gained the Amazon's.
Departures, and why: the attack table is the list shape by phase, so before Exploding Arrow she throws Poison
Javelin from javelins or shoots Fire Arrow from a bow, whichever her weapon casts; the weapon wanted follows her first
attack with points, so a bow replaces the starting javelins from Fire Arrow at 2 and javelins are wanted again at 6
(found or bought) and from the respec; Charged Strike, a melee strike, is not cast (a profile has one style a phase,
and hers is ranged): its points are Lightning Fury's synergy, and the guide's boss strike waits for a role that strikes
in melee inside a ranged build; Multiple Shot and the dodges are in the plan, not cast; the quests' points Exploding
Arrow cannot take yet (its level cap) wait and go to Fire Arrow at 31, not at once as the guide's Radament and Izual
(`CharacterBuild` spends in plan order and does not skip a capped step: changing that moves every build's points);
the respec spends 42 points (the guide's 19 in Charged Strike counts Nightmare's Radament: 18, then 19 at 39); the
Dexterity "for 50% block" has no form (no block chance is read), so it is a target for a shield of about 40%; the
mercenary is Greiz's Act 2 Might without the guide's Pike from Halbu (no role buys him a weapon); the curse's effect is
not read from the monster's states (none are read), so `CurseMarks` holds what she cast; arrows are bought at the
smith (the research did not settle which vendor sells them: the live check does); `CanHurt` now answers from the
skills she has points in that her weapon casts, and says yes when there are none (a level-1 character of a new build
has no points: before, every monster read as immune to her; a `behaviour:` change); the Generic Amazon's belt 3/1 and
caster flag give way to the build's 2/2 and `UsesMana`.
Tests: `JavazonProfileTests` (the profile and its preview mark; the base table, the two phases as played, the ranged
tactics on; the bind list with every phase and Lower Resist; belt, mana, mercenary and immunity; the respec at 38 in
Nightmare only and the plan after it; the wand wanted from Nightmare and 30, not for her own points, not for a build
with the curse; the wand with the most charges bought, worn on the swap, held and kept; Lower Resist's numbers and a
fifth on an immune; a mark for 15 s on one monster; arrows need a bow and a quiver with arrows, javelins their throws,
a curse no weapon, the swap's hands not hers; the throws left as durability; the ammunition bought (bolts for a
crossbow) and a fuller quiver put on, the spare kept; the weapon wanted by her first attack with points; her points
level by level from 2 to 40 with the game's skill table, none left standing at 31, 37 and the reset at 38; her stats),
`NewRolesTests` (the curse from the swap once a fight, then the mercenary), `TownRoutineTests` and the `TownVisits`
golden file (the two new steps). Built and unit-tested only, as this run asked. (The golden `Teleport_decisions` fails
since stage 28, not from this stage.)
Deferred live check: a fresh Amazon with `--trail` from level 1 to Blood Raven: "Playing <name> as a Javazon (a new
build, not yet proven in a live run) on Normal."; her points as the plan (Fire Arrow from 2, Magic Arrow at 5, Poison
Javelin at 6); with her starting javelins Poison Javelin once she has it, and no Fire Arrow cast without a bow (no
"cast ... nothing left her hand" lines); a bow bought or worn once found ("Wearing ..." with the bow, the javelins
gone), then "A quiver of arrows for her bow bought from Charsi." and the quiver in her other hand (inventory
screenshot: if Charsi sells no arrows, read which Act 1 vendor does and fix `Smith()` for ammunition), Fire Arrow shot
from afar (screenshots mid-fight), the quiver swapped for the spare when low; her javelins' throws refilled at a repair
(the quantity in the item's tooltip); Blood Raven killed; mana drunk from the 2/2 belt; no new Idle or Slow lines (the
ammunition step is one trade and one click). Later, past the deferred run's reach: Exploding Arrow from 12 with a bow;
in Nightmare from 30 "From Akara's shop: a Wand with N charges of Lower Resist, for her weapon swap." and "The Wand ...
is on her weapon swap." (the swap's screenshot), then at a fire immune "Lower Resist ... from the wand on her weapon
swap." with the swap and back in the screenshots (W pressed twice, her bow back in hand) and the arrows hurting it;
at 38 in Nightmare "Respec at Akara" once and Lightning Fury from javelins after it. The other builds' runs unchanged
(no ammunition or swap lines).

## Stage 48: Druid

(`WindDruid`): the Firestorm and Fissure phases. *Verify:* to Blood Raven, with its trail.
Done: `Profiles.WindDruid`, the Druid's built-in build (`Profiles.Builtin`), `[Preview]` ("Playing <name> as a Wind
Druid (a new build, not yet proven in a live run) on Normal."; Maxroll's Druid leveling guide, as research.json has it).
`Ranged` with the staff a fallback, in three phases: the base table Firestorm, Molten Boulder at a cast range of 8; from
her first point in Fissure (12) Fissure, Firestorm, Molten Boulder at 12; from the respec (Tornado) Tornado at 12.
`SkillTableAttack`'s tables gained hers from skills.txt and missiles.txt (`SkillTraitsTests` hold them): Firestorm,
Molten Boulder and Fissure fire, passing over and hitting an area (so in a pack the phase's first area skill is cast,
for a weak monster the cheapest, Firestorm); Tornado physical (`Physical`) and passing over. Cyclone Armor is her buff
(`ProfileBuffs`, from her first point, after the respec). Hurricane is the profile's new `FightBuffs`: `FightBuffs`
(new, `Combat`), an `IAttackTactics` first in the attack's `AttackTacticsChain` (before the Meteor and the corpse; it
does nothing for a build without one), casts it on herself before an attack when its state is missing ("Hurricane cast
as the fight is on.", "putting on Hurricane" on the panel), never on the way, and does not wait for its state (a wait
in a fight is a stand): a cast is not tried again for 2 s. The bind list adds the fight buffs (none for the builds
before). The plan: Strength as the gear asks, 25 with the points of 12 and 13, 43 from 22, 47 from 26, the rest
Vitality; Firestorm 5 (with the Den of Evil's point), Molten Boulder 2 at 6 and 7, Firestorm 9 by 11, Fissure a point
a level from 12 to 15 at 26, Firestorm 14, Fissure 19, Firestorm 20 by 37, Volcano 1. The respec is
`RespecTrigger(Den of Evil) { AtLevel = 38, OnlyOn = Nightmare }`; `AfterRespec` spends the 42 points: Tornado 15 and
Hurricane 9 (their most at 38; Arctic Blast, Cyclone Armor and Twister on the way), Cyclone Armor 14, the rest Twister
(3), then Tornado, Hurricane, Cyclone Armor and Twister maxed; Strength 47, then the Sorceress's ramps from 50, the
rest Vitality. Immunity `Mercenary: true` (a fire immune before the respec, a physical one after it: the guide's
"skip"). The Act 2 Might mercenary (today's for a Druid), belt 2/2 and `UsesMana`, life 3 and mana 2 a point as today,
no Teleport reserve; `OwnGroundFire` is Molten Boulder's `moltenboulderfirepath` (missiles.txt's only stationary fire
of hers), which she no longer steps out of.
Departures, and why: the attack table is the list shape by phase (the table takes the strongest with 4 points, or as
many as the best has), so Molten Boulder (2 points) is cast only when Firestorm is not usable; its physical half is
not counted (skills.txt's EType is fire), so it is no answer to a fire immune, which is the mercenary's as the guide's
"skip"; Volcano's point at 38 is in the plan but not cast (the reset comes at once); the quests' points Fissure cannot
take yet wait and go to Firestorm at 26 (12 there, as the guide's), not at once (`CharacterBuild` does not skip a
capped step, as for the Javazon); the cast ranges are from missiles.txt, unproven live: Firestorm's waves fly 40 frames
at 8 against a Fire Ball's 50 at 20 (a third of it, so 8 where the Sorceress casts from 20), Fissure is cast at a spot
with its cracks round it, Tornado flies 75 frames at 8 (both 12); Hurricane is a fight buff, not one of `ProfileBuffs`
(it lasts seconds and costs much mana: kept up on the way it would be cast where there is nothing to hurt); the reset's
42 points leave none unspent (the guide's own numbers leave "5 unspent" that do not add up): the rest goes into Twister,
a synergy of Tornado and Hurricane and the guide's next skill to max; the optional Grizzly is left out (a summon as a
decoy is no role yet); no Leaf staff at 19 nor the guide's Pike from Halbu for the mercenary (no role buys a runeword's
base for a level or a mercenary's weapon). Tests: `WindDruidProfileTests` (the profile and its preview mark; the three
phases, their cast ranges and the provider's; the ranged tactics on in each; the bind list, no fight buff for the
builds before; belt, mana, mercenary, immunity and the old gear numbers; her ground fire made by Molten Boulder and her
skills' traits; Cyclone Armor due after its point, Hurricane not on the way; Hurricane due in a fight and when not;
cast once, not again for 2 s, again once worn off; the bot's chain with the fight buffs first; the respec at 38 in
Nightmare only and the plan after it; the gear weighed by Tornado, no weapon wanted; her points level by level from 2
to 40 with the game's skill table, none left standing at 26, 37 and the reset at 38; her stats); the tests that held
the Druid as a class without a build (`SorceressProfileTests`, `FightEngineTests`, `TownServicesTests`) hold the
Assassin. Built and unit-tested only, as this run asked. (The golden `Teleport_decisions` fails since stage 28, not
from this stage; the architecture tests need the repository's folder, so run them from the tests' own output.)
Deferred live check: a fresh Druid with `--trail` from level 1 to Blood Raven: "Playing <name> as a Wind Druid (a new
build, not yet proven in a live run) on Normal."; her points as the plan (Firestorm from 2, 5 by the Den of Evil,
Molten Boulder at 6 and 7, Strength at 12 and 13); Firestorm kills in the Blood Moor and the Den of Evil cast from
close (screenshots mid-fight: the waves reaching the target; if they fall short, the cast range of 8 is too long:
measure it), no "walking into reach" or line-of-sight loops; she does not step out of her own Molten Boulder trail (no
"Standing in fire" on `moltenboulderfirepath`); mana drunk from the 2/2 belt; Blood Raven killed; no new Idle or Slow
lines. Later, past the deferred run's reach: Fissure from 12 (the cracks round the target in the screenshots, cast from
about 12); a fire immune "left to the mercenary"; at 38 in Nightmare "Respec at Akara" once, then Tornado kills,
"Cyclone Armor put on (on arrival)" and its icon, "Hurricane cast as the fight is on." at the start of fights (the
storm round her in the screenshots, not cast between fights), no Hurricane recast every attack. The other builds' runs
unchanged (no Hurricane lines).

## Stage 49: Assassin

(`Trapsin`): Burst of Speed, trap placement from level 12. *Verify:* to Blood Raven, with its trail.
Done: `Profiles.Trapsin`, the Assassin's built-in build (`Profiles.Builtin`), `[Preview]` ("Playing <name> as a Trap
Assassin (a new build, not yet proven in a live run) on Normal."; Maxroll's Assassin leveling guide, as research.json has
it). Three phases: the base table Fire Blast, `Ranged` at a cast range of 15 with her claws a fallback; from her first
point in Wake of Fire (12) `Trapper` with Wake of Fire and Fire Blast, two traps a spot (`CombatStyle.Traps`, new, 5 by
default: the game's cap); from the respec (Lightning Sentry) `Trapper` with Lightning Sentry and Charged Bolt Sentry,
five a spot. `LayTraps` lays as many as her style asks (`TrapPlacement.Missing(..., count)`), and with them all laid
passes to `AttackTarget` when her table holds an attack besides the traps that she can cast (`TrapPlacement.
HasAttackBesides`: Fire Blast thrown while the Wake of Fire burns), else waits by them as before; a cast that lays none
passes too (before, an attack was counted for nothing, fight after fight); its log line reads "2 Wake of Fire traps laid
by it." (was "Lightning Sentrys"). `SkillTableAttack.Choose` leaves traps out (a burst of casts would lay one after
another past the cap; no build before had a trap in its table), while `CanHurt` still judges by them. Its tables gained
hers from skills.txt and missiles.txt (`SkillTraitsTests` hold them): Fire Blast fire, flying to where it is aimed and
bursting there (`PassOver`, `AreaSkills`); Wake of Fire fire; the sentries lightning. `SkillWords` writes "of" and "the"
small ("Burst of Speed", "Wake of Fire"), as the game does. Burst of Speed is her buff (`ProfileBuffs`, `StateId.
Quickness`, from her first point at 6). The plan: Energy 35 with the points of 2 and 3, Strength as the gear asks, 25 at
11, 43 from 22, 48 from 26 (Spirit's Broad Sword), the rest Vitality; Fire Blast 4 (2 to 4 with the Den of Evil's point),
Claw Mastery 1, Burst of Speed 2, Fire Blast 5, Burst of Speed 5, Wake of Fire a point a level from 12 to 20 at 31, then
Fire Blast. The respec is `RespecTrigger(Den of Evil) { AtLevel = 38, OnlyOn = Nightmare }`; `AfterRespec` spends the 42
points: Lightning Sentry 15 and Death Sentry 9 (their most at 38; Fire Blast, Shock Web and Charged Bolt Sentry on the
way), Burst of Speed 3 (Claw Mastery), Cloak of Shadows and Mind Blast 1 (Psychic Hammer), the rest Charged Bolt Sentry
(9), then Lightning Sentry, Charged Bolt Sentry, Shock Web and Fire Blast maxed; Strength 48, then the Sorceress's ramps
from 50, the rest Vitality. Immunity: a Death Sentry by a corpse beside a monster her element does not hurt
(`ImmunityFallback.AtCorpse`, from its points after the respec), Lower Resist from the wand on her weapon swap (stage
47's `SwapCurses`, from Nightmare and 30), else the mercenary. The Act 2 Might mercenary (today's for an Assassin), belt
2/2 and `UsesMana`, life 2 and mana 1.5 a point as today, no Teleport reserve, no ground fire of her own.
Departures, and why: the guide's Fire Blast "for bosses" and Wake of Fire "for crowds" have no form (one table a phase,
no boss skill), so from 12 two traps are laid at every fight, a boss's too, and Fire Blast is thrown while they burn;
the quests' points Wake of Fire cannot take yet wait and go to Fire Blast at 31 (8 there), not at once (`CharacterBuild`
does not skip a capped step, as for the Javazon and the Wind Druid); Cloak of Shadows and Mind Blast are in the plan, not
cast (crowd control is no role yet); the Death Sentries "once corpses exist" are cast only at an immune monster, by a
corpse beside it, not in every fight (the cap of five is shared: one laid among the Lightning Sentries takes the place of
one); the respec's Charged Bolt Sentry is 9, not the guide's 10 (which counts Nightmare's Radament: 10 at 39); the cast
range of 15 for Fire Blast and the traps is unproven live; no Leaf staff at 19 nor the guide's Pike from Halbu (no role
buys a runeword's base for a level or a mercenary's weapon); `ManaPerEnergy` stays NeedsOf's 1.5 (charstats.txt's 1.75
would move her gear's scores; the War Cry Barbarian kept his 3 life too). Tests: `TrapsinProfileTests` (the profile and
its preview mark; the three phases, their kinds, trap counts and cast ranges, the provider's; the ranged tactics on in
each; every other build at five traps; two traps or five at a spot, never past the cap; Fire Blast thrown beside the
traps, a wait by the sentries; the bind list with Death Sentry and Lower Resist; belt, mana, mercenary, immunity and the
old gear numbers; the wand wanted from Nightmare and 30; her skills' elements and traits, no ground fire of hers; Burst of
Speed due from its point, out of town, not while up; the respec at 38 in Nightmare only and the plan after it; the gear
weighed as a caster's, no weapon wanted; her points level by level from 2 to 40 with the game's skill table, the quests'
points waiting to 31 and none left at 31, 37 and the reset at 38; her stats), `FightEngineTests` (a trap never chosen
for a burst, Fire Blast thrown beside it, the sentries judging what she hurts), `NewRolesTests` (the skill's words); the
tests that held the Assassin as a class without a build (`SorceressProfileTests`, `FightEngineTests`,
`TownServicesTests`) hold the Warlock. Built and unit-tested only, as this run asked.
Deferred live check: a fresh Assassin with `--trail` from level 1 to Blood Raven: "Playing <name> as a Trap Assassin (a
new build, not yet proven in a live run) on Normal."; her points as the plan (Fire Blast from 2, Claw Mastery at 5,
Burst of Speed at 6 and 7, Energy 35 by level 3); Fire Blast kills in the Blood Moor and the Den of Evil thrown from
afar (screenshots mid-fight: the bombs bursting on the target; if they fall short or fly past, measure the cast range
of 15), no "walking into reach" or line-of-sight loops; "Burst of Speed put on (on arrival)" from 6 and "putting on Burst
of Speed" on the panel, its icon by her life globe in the screenshots, "(it had worn off)" later, no "did not show on
her" lines (if it shows, the state is not `Quickness`: read her states); mana drunk from the 2/2 belt; Blood Raven
killed; no new Idle or Slow lines. Later, past the deferred run's reach: from 12 "2 Wake of Fire traps laid by it." and
"laying Wake of Fire traps by the ..." on the panel, the traps (monstats' `WakeOfDestruction`; if none is counted, read
the trap units' class) by the target in the screenshots and Fire Blast thrown while they burn (no "waiting by her ...
traps" while she has Fire Blast's mana), no trap laid in a burst; a fire immune "left to the mercenary" before
Nightmare 30; in Nightmare from 30 the Lower Resist wand bought and worn on the swap, as the Javazon's; at 38 in
Nightmare "Respec at Akara" once, then "5 Lightning Sentry traps laid by it." and "waiting by her Lightning Sentry
traps while they hit the ..." (the sentries at one spot in the screenshots, her traps never targeted), a lightning immune
given a Death Sentry by a corpse beside it. The other builds' runs unchanged (no trap lines; skill names on the panel
only changed in their small words).

## Stage 50: Warlock

(`AbyssWarlock`): Miasma Bolt, the demons as summons, `BladeWarpMobility` from 18. *Verify:* to
Blood Raven, with its trail, and a Blade Warp hop in the screenshots by level 18.
Done: `Profiles.AbyssWarlock`, the Warlock's built-in build (`Profiles.Builtin`: every one of the eight classes has one
now), `[Preview]` ("Playing <name> as an Abyss Warlock (a new build, not yet proven in a live run) on Normal."; the log
line's article follows the name; Maxroll's Abyss Warlock leveling guide, as research.json has it, every skill checked
against the installed game's skills.txt). Three phases, all `Ranged` at a cast range of 20 with her dagger a fallback:
Miasma Bolt; from her first point in Miasma Chains (12) the chains with Miasma Bolt behind; from her first in Abyss (30)
Abyss, the chains and the bolt. `SkillTableAttack` gained the three (magic; the chains and Abyss `PassOver`; all three
`AreaSkills`; `SkillTraitsTests` hold them) and a table of cooldowns (skills.txt's localdelay: Abyss 30 frames, 1.2 s, no
other build's attack has one): a skill with a cooldown is cast once, not in a burst, and left out of the choice until it
is over. The plan: Dexterity 25 at 6, Strength 25 at 7 and 8, 48 from 19 (Lam Esen's five with it), the rest Vitality;
Miasma Bolt 11 (2 to 11 with the Den of Evil's point), Miasma Chains 4, Sigil: Lethargy (Radament's), Levitate, Echoing
Strike and Blade Warp at 16, 17 and 18, Miasma Chains 11 (Izual's two), Enhanced Entropy at 24, Miasma Chains 17 then 20,
Abyss from 30. The respec is `RespecTrigger(Den of Evil) { AtLevel = 40, OnlyOn = Nightmare }`; `AfterRespec` spends the
47 points: Miasma Bolt 3, Miasma Chains 20, Enhanced Entropy 2, Abyss 10, Levitate, Echoing Strike, Blade Warp, Summon
Goatman, Demonic Mastery, Summon Tainted, Summon Defiler, Blood Oath, Consume and the three sigils 1, then Abyss, Miasma
Bolt, Sigil: Death 8 and Enhanced Entropy 8 as the guide to 75, then both maxed; Strength 48 and Dexterity 35, the rest
Vitality. The demons: one `SummonSpec(SummonDefiler) { OrElse = [SummonTainted, SummonGoatman] }` (new: the skills cast
instead when she has no points in the first, their units counted together), as skills.txt's three share pettype "demon"
with petmax 1 until Demonic Mastery's fifth point; `ProfileSummons.Due` gives the best she has as its spec. Immunity: a
magic immune left to the mercenary (the guide's "skip"). The Act 2 Might mercenary, belt 2/2, `UsesMana`, life 2 and mana
1.5 a point (today's for a Warlock), `MobilityManaReserve` Miasma Chains and Miasma Bolt (kept after a Blade Warp).
`BladeWarpMobility`: TeleportMobility's cast and hop telemetry moved verbatim into a base, `CastBlinkMobility` (the
skill, its name and verbs in the lines, a cooldown, the wait for a cast that has not moved her are a blink's own;
Teleport's lines and times unchanged), shared by Blade Warp: a `Blink` from her point at 18, with a melee weapon in her
hand (`WeaponSkills.CanCast`: skills.txt's requiresweapon, itypea1 mele), 15 mana, its 0.8 s cooldown (localdelay 20)
waited out before a cast and a hop, 1.3 s (travelling) or 2 s waited for her to move (the blade flies first), score 1.9
(below Teleport's 2, above the walk and a leap), `CanCrossHiddenWalls` false. The bot's `Mobilities` are Teleport, Blade
Warp, Leap and the walk; the `Walker` takes the blinks (Teleport, Blade Warp) and hops with the first she can use, along
the teleport path for one that crosses walls, along its own walking path for one that does not, the trip's line in the
blink's words ("Warped N times on the way to ..."); the moat (`Act3TheGuardian`) asks for a blink that crosses walls.
Departures, and why: the guide's Miasma Bolt "for bosses" has no form (one table a phase, no boss skill), so the
strongest with the points is cast at every monster, Abyss once it has 4 (the table's rule); "after all Nightmare
quests" has no form (the trigger has no quest of its own), so the respec is asked at 40 in Nightmare, where the guide's
Nightmare ends; one demon is kept, not section 5.9's three (the game keeps one); the guide's Consume of the Defiler
before a boss, the sigils (Lethargy for control, Death under Baal's pack, Rancor) and Bind Demon are points in the plan,
not cast (no role consumes a summon, casts a sigil at a spot or binds a monster yet), so section 5.9's "Sigils" for the
immunity is the mercenary; Echoing Strike and Levitate are points on the way to Blade Warp, not cast; whether the blade
crosses a hidden wall or water is unproven, so Blade Warp counts as crossing none (the hidden walls and the moat are
Teleport's, and her walk hops along its path); the cast ranges are a Fire Ball's 20 (Miasma Bolt flies 50 frames at 20
as a Fire Ball does), Blade Warp's hop the teleport's 18 (its blade flies 20 frames at 36, about three quarters of a Fire
Ball's flight), all unproven live; no Staff of Teleportation from Ormus at 20 to 23 (no role buys a weapon for a skill);
no Strength ramp to a Monarch's after the respec (her off-hand is a grimoire); life and mana a point stay NeedsOf's (the
guides' 3 and 2 would move her gear's scores, as the Assassin kept hers). Tests: `AbyssWarlockProfileTests` (the profile
and its preview mark, every class with a build; the three phases, their cast ranges and the provider's; the ranged
tactics in each; Abyss's cooldown the only one; the bind list with the demons and Blade Warp; belt, mana, mercenary,
immunity, the reserve and the old numbers; her skills magic, their traits, Blade Warp's row (hers, 18, a melee weapon);
one demon kept, the best she has, none while one stands near, before a boss, not in town; a summon without `OrElse` as
before; the respec at 40 in Nightmare only and the plan after it; the gear weighed as a caster's; her points level by
level from 2 to 41 with the game's skill table and the reset at 40; her stats), `FightEngineTests` (Abyss cast once, the
chains while it cools down, Abyss again after 1.2 s, a magic immune not hurt), `MovementTests` (Blade Warp a blink below
Teleport crossing no wall; its mana, weapon and town; the cooldown waited out before a cast and a hop; "Warped" in the
trip's line; its longer waits; a movement with Blade Warp and no Teleport blinks with it); the tests that held the
Warlock as a class without a build hold a class the library has no name for. Built and unit-tested only, as this run
asked. (The golden `Teleport_decisions` fails since stage 28, not from this stage; the architecture tests need the
repository's folder, so run them from the tests' own output.)
Deferred live check: a fresh Warlock with `--trail` from level 1 to Blood Raven, and on to 18: "Playing <name> as an
Abyss Warlock (a new build, not yet proven in a live run) on Normal."; her points as the plan (Miasma Bolt from 2, 3 by
the Den of Evil; Dexterity at 6, Strength at 7 and 8) (if she starts with a point in Miasma Bolt, the plan's 11 comes a
level early and the point of 11 waits for the chains: check the panel's skills at 2); Miasma Bolt kills in the Blood
Moor and the Den of Evil thrown from afar (screenshots mid-fight: the bolt and its cloud on the target), no "walking into
reach" or line-of-sight loops; mana drunk from the 2/2 belt; Blood Raven killed; no new Idle or Slow lines. By 18: Blade
Warp bound to a key, then hops on the way: "Warped N times on the way to ..." with a cast's time and the gap between
hops, a Blade Warp hop in the screenshots (the blade, then her at its landing), no "No Blade Warp: cast at ... but she
did not move" lines (if they come: the hop of 18 is past the blade's reach, or the walking path's hop lands behind a
wall: measure the reach), no wait over 200 ms but the cooldown's rest between hops; with a bow or no melee weapon in her
hand no Blade Warp is tried. Later, past the deferred run's reach: Miasma Chains from 12 (the bolts leaping between
monsters in the screenshots); Abyss from 33 or so cast once then the chains ("Abyss" never twice within 1.2 s in the
log); a magic immune "left to the mercenary"; at 40 in Nightmare "Respec at Akara" once, then "Summon Defiler cast (1
missing)" once a demon is down and never two demons fighting for the place (no Summon Defiler line every few seconds);
a hidden wall or the moat never tried with Blade Warp. The other builds' runs unchanged (Teleport's lines word for word,
the Sorceress's hops as before, no Blade Warp lines).

A profile drops `[Preview]` only after its live run. A class whose run fails stays preview and is fixed at the
root before the next class starts.
