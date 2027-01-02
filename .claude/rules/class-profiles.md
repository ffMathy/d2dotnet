---
paths:
  - "src/**"
  - "tests/**"
---

# Any class: the build as data, the combat roles, the defaults per class

## The profile

A build is a `CharacterProfile` record that the default roles read; only mechanics a table cannot say need code (Meteor
tactics, the hammers' angles, trap placement, the Warlock's demons). It holds the class and build's name, `CombatStyle`
(`Kind`: Ranged, Melee, Summoner, Trapper, Stationary; `AttackRange`, `CastRange`, `MissileHalfWidth`, `MeleeIsFallback`),
`SkillTable` (pre-attack, boss and others' primary, the immune secondary, the low-mana fallback, per monster, by level),
`BuildPlan` (points as phases, triggered by a level or a reward; the respec trigger; stats; max order), buffs, summons,
`MercenaryPlan` (kind per difficulty, where hired), `BeltLayout`, gear weights, `UsesMana` (the one caster flag), the
mobility's mana reserve, survival overrides and the immunity fallback. `GenericProfile` plays any class nobody wrote a
profile for (right-skill attack, melee at 3, Strength for gear and the rest Vitality, walking, an Act 2 Might mercenary).

- The builds come from guides (Maxroll S16 and others, named beside the data: `game-knowledge.md`): `FireSorceress`,
  `OrbFireSorceress` (registered only with `--hell-respec`: Frozen Orb and Fire Ball after Hell's Den of Evil),
  `BlizzardSorceress`, `Hammerdin`, `BoneNecro`, `Javazon`, `WarCryBarb`, `WindDruid`, `Trapsin`, `AbyssWarlock`.
- A profile not yet proven live is marked `[Preview]`; it loses the mark with a live run.
- Every class shares the runeword milestones as plan goals: Stealth at 17, Leaf at 19 (Druid, Assassin), Ancient's Pledge,
  a Staff of Teleportation at 20-23 for classes without Teleport, a Wand of Lower Resistance at 30-35 in Nightmare, Spirit
  and Lore from Nightmare Countess runes, Insight first on every mercenary.

## Combat roles by style

- **Ranged**: `RangedPositioning` (a clear line at the style's missile half-width, within their reach) and the tactics
  `AvoidRetaliation`, `LineOfSight`, `Kite`, `ClearLine`.
- **Melee**: `MeleePositioning` (reach and reachability, not a line) and the swing, walking into reach with the hover held.
  The give-up of a caster's melee applies only when `Style.MeleeIsFallback`.
- **Stationary** (Hammerdin): the ranged tactics off; `HammerPositioning` puts the target on the hammers' spiral.
- **Trapper** (Assassin): `TrapPlacement` lays the sentries at one spot and waits near.
- **Summoner**: `ISummonStrategy` keeps them up, `ITargetSelector` never targets them.

## What is cast at whom: from the game's tables, never a check on a class

- Elements, area, pierce, missiles, speed, flight and cooldown of every skill come from `SkillTraits` (skills.txt,
  missiles.txt). "Their own missiles" are their profile's skills' missiles.
- **Reach**: how far the character casts is `CastReach`: the flight of the skill the character would use (missiles.txt's `Vel` × `Range`), at most
  their style's `CastRange`; each fight tick carries it (`FightContext.Reach`). Never a fixed range in a tactic.
- `SkillOnTarget`: what one cast takes off one monster (damage, masteries, synergies, weapon, chance to hit, the monster's
  resistances, defence, block): the one calculation, asked by the rest.
- `ShotsInFlight`: how many more shots a target needs, counting those on their way.
- `SkillEconomy`: of their skills of one family, the one that takes the most life for its time and mana against this target.
- `ShotLead`: where a missile meets a moving target. `BlastForecast`: where monsters will be when a blast lands.
- `CrowdBlast`: when and where a blast is called down. `SummonersFirstSelector` passes over a target a blast is on its way to.

## Movement without Teleport

`WalkMobility` is always there; every teleport branch is a capability question to `IMovement` (`Can(Blink)`), and walking is
its fallback. A hidden wall is crossed only by a mobility that `CanCrossHiddenWalls`; dodges go through
`IMovement.EscapeAsync` (blink if possible, else walk); mana is topped up only for a mobility that costs it; a skill is bound
only when a usable mobility needs it. Nothing on the way is fought while a blink is usable; otherwise the walk's
interjections fight what comes. `TeleportMobility` is used for a walk while the skill is in the hands in use; a staff with its charges on the weapon swap is cast by `WeaponSwapCast.WithAsync`, one hop past those nothing else reaches (`SidestepStuckHandler.Hop`).

## Buffs, summons, mercenary

`ProfileBuffs` casts each buff whose state is missing on arrival, before a boss and when it lapsed. `ProfileSummons` recasts
missing summons with no monster within 15, and before a boss. `ProfileMercenary` hires by the plan, never swaps a geared
mercenary, and strips their gear before a rehire; their resurrection's price is hireling.txt's (`Hirelings`).

## Defaults per class

| Role | Sorceress | Paladin | Necromancer | Amazon | Barbarian | Druid | Assassin | Warlock |
|---|---|---|---|---|---|---|---|---|
| `IAttackStrategy` | SkillTableAttack + SorceressMeteorTactics | SkillTableAttack (swing, then Hammers) | + CorpseExplosionFollowUp | SkillTableAttack | (melee, War Cry) | SkillTableAttack | + TrapPlacement | SkillTableAttack |
| `IPositioning` | Ranged | Melee, then HammerPositioning | Ranged | Ranged | Melee | Ranged | Ranged (trap spot) | Ranged |
| `IPackOpener` | Meteor (any area skill) | none, later Hammers | none | none | none | none | none | none |
| `IMobility` extra | Teleport | Charge | (charges) | none | Leap | none | Burst of Speed | Blade Warp |
| `IBuffStrategy` | Frozen Armor | Holy Shield | Bone Armor | none | BO, BC, Shout | Cyclone Armor | Burst of Speed | none |
| `ISummonStrategy` | none | none | Clay Golem | none | none | (Grizzly) | none | Goatman, Tainted or Defiler |
| `IImmunityPolicy` | LR wand, mercenary, Static beside them; two elements after Hell's respec | mercenary, skip | Corpse Explosion, Amplify | LR wand, mercenary | Amplify by wand | Hurricane | Death Sentry, LR | Sigils, skip |

Every class uses `ProfileBuffs`, `ProfileSummons`, `PlanBuild`, `ProfileMercenary`, `GearEvaluator` and `ProfileRestockPlan`;
the profile's data makes them differ.
