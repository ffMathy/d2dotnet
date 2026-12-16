# 6. Any character class

## 6.1 The profile

```csharp
namespace D2Dotnet.Automation.Characters;

/// <summary>A build as data. The default roles read it; only unusual mechanics need code.</summary>
public sealed record CharacterProfile
{
    public required CharacterClass Class { get; init; }
    public required string Build { get; init; }                     // "Fire Sorceress", "Hammerdin"
    public required CombatStyle Style { get; init; }
    public required SkillTable Skills { get; init; }
    public required BuildPlan Plan { get; init; }
    public IReadOnlyList<BuffSpec> Buffs { get; init; } = [];
    public IReadOnlyList<SummonSpec> Summons { get; init; } = [];
    public required MercenaryPlan Mercenary { get; init; }
    public required BeltLayout Belt { get; init; }
    public GearWeights Gear { get; init; } = GearWeights.Default;
    public bool UsesMana { get; init; }                             // the one caster flag (replaces 7 predicates)
    public int MobilityManaReserve { get; init; }                   // replaces FireBall+Meteor at Bot.cs:2958
    public SurvivalOptions? Survival { get; init; }                 // null: library defaults
    public ImmunityFallback Immunity { get; init; } = ImmunityFallback.Default;
    public IEnumerable<SkillId> SkillsToBind() => Skills.All.Concat(Buffs.Select(b => b.Skill)).Concat(Summons.Select(s => s.Skill));
}

public sealed record CombatStyle(CombatKind Kind, int AttackRange, int CastRange, double MissileHalfWidth,
    bool MeleeIsFallback = false);                                  // Kind: Ranged, Melee, Summoner, Trapper, Stationary

/// <summary>kolbot's AttackSkill slots.</summary>
public sealed record SkillTable(
    SkillId? PreAttack, SkillId BossPrimary, SkillId OthersPrimary, SkillId? ImmuneSecondary, SkillId? LowManaFallback,
    IReadOnlyDictionary<MonsterId, SkillId>? PerMonster = null, IReadOnlyList<SkillPhase>? ByLevel = null);

/// <summary>Points as phases. Entries are triggered by a level, or by a quest reward (Den of Evil, Radament, Izual,
/// per difficulty) or Lam Esen; a skill entry may be "save" so two skills arrive together.</summary>
public sealed record BuildPlan(
    IReadOnlyList<BuildPhase> Before, RespecTrigger? Respec, IReadOnlyList<BuildPhase> After,
    StatRule Stats, IReadOnlyList<SkillId> MaxOrder);

public sealed record RespecTrigger(int Level, Difficulty Difficulty, QuestId? Before = null, QuestId? After = null);
public sealed record MercenaryPlan(MercenaryKind Normal, MercenaryKind Nightmare, MercenaryKind Hell, AreaId HireIn);
public sealed record BeltLayout(int HealingColumns, int ManaColumns, int RejuvenationColumns);
```

`GenericProfile` needs no table: right-skill attack, `Melee` style at range 3, stats to Strength for gear and the
rest Vitality, walking only, an Act 2 Might mercenary. Any class, including one added by a future patch, plays with
it.

## 6.2 Builds for all eight classes (data, from Maxroll S16)

`Profiles.FireSorceress` is **today's build**, not a new one. Its tables are copied from
`CharacterBuild.ByClass[Sorceress]` + `SorceressStrength` (CharacterBuild.cs:15-56) and from Combat.cs's
`AttackSkills` (43-50). `SorceressProfileTests` assert that the profile gives the same skill choice, point and belt
decisions as the old tables over the recorded snapshots. The others ship marked `[Preview]` until a live run
proves them (migration stages 44-50).

| Class (build) | Levelling skills | Respec | After respec | Stats | Attack table (boss / others / immune) | Buffs, summons | Mercenary |
|---|---|---|---|---|---|---|---|
| Sorceress (`FireSorceress`, today) | as CharacterBuild.cs today | Energy<=45 rule as a trigger | as today | as today (SorceressStrength) | Fire Ball / Fire Ball, Meteor / Lower Resist wand, mercenary; Static Field at bosses in its reach and packs that resist | Frozen Armor | today's KindFor: Holy Freeze NM/Hell |
| Sorceress (`OrbFireSorceress`, only when registered: `--hell-respec`) | as `FireSorceress` | Hell's Den of Evil | Static Field 6, Frozen Orb 20, Fire Ball 20, Cold Mastery 10, Fire Bolt | as `FireSorceress` | of Frozen Orb and Fire Ball the one that does more to the target (`SkillTable.HitsPerCast`, `AttackWorth`) | Frozen Armor | as `FireSorceress` |
| Sorceress (`BlizzardSorceress`) | Charged Bolt 2-4, Frost Nova + Static Field 6, Nova 12-26, Teleport 18 | 26, before Nightmare | Static 5, Tele 1, Frozen Armor 1, Ice Blast 7, Glacial Spike 9, Blizzard; Cold Mastery; Meteor from 51 | Vit; Str 11-13 and 17-21 (22) | Static Field + Glacial Spike / Blizzard / Meteor | Frozen Armor | A2 on reaching Act 4, Holy Freeze NM/Hell |
| Paladin (`Hammerdin`) | Might 2, Sacrifice 3, Holy Fire 6-9, Zeal + Charge 12 | 19 in Normal, before Mephisto | Blessed Hammer, Concentration, Blessed Aim, Vigor; synergies ~12 above Concentration | Energy 12-13; 18 Str at respec; Str for Spirit, rest Vit | Hammer / Hammer / mercenary (magic damage) | Holy Shield; auras Holy Fire then Concentration | A2 Might |
| Necromancer (`BoneNecro`) | Teeth 2-10, Clay Golem 6, Amplify 11, Iron Maiden 12, Bone Armor 14, Bone Spear 18, Corpse Explosion | 26, Nightmare entry | Corpse Explosion 10, Bone Spear 9, Bone Prison 3; max Spear, Prison, Wall, Teeth | Energy 2-3; Str 12-13 and 17-21 (22) | Bone Spear (+Bone Prison) / Bone Spear then Corpse Explosion / Corpse Explosion | Bone Armor; Clay Golem | A2 Holy Freeze NM/Hell |
| Amazon (`Javazon`) | Fire Arrow 2-5, Poison Javelin 6-10, Exploding Arrow 12-31 | 38, Act 4 Nightmare | Lightning Fury 9, Charged Strike 19, Pierce 5, Dodge/Avoid/Evade | Dex for 50% block, Str for gear, rest Vit | Charged Strike / Lightning Fury / Lower Resist wand, mercenary | none | A2 Pike from Halbu, Might |
| Barbarian (`WarCryBarb`) | Bash 2, Double Swing + Leap 6, Frenzy + Battle Orders 24, War Cry 30 | 31, Normal Cow Level | War Cry to 20, Battle Cry 9, Battle Orders 8, Battle Command 1 | 13 Str, 40 Dex at respec; 10 Dex over 32-40; then 50% block | War Cry / War Cry / mercenary | Battle Orders, Battle Command, Shout | **A1 Fire Rogue** |
| Druid (`WindDruid`) | Firestorm 1-5, Molten Boulder 6-7, Fissure 12-26, Volcano 38 | ~38, Act 2 Nightmare | Tornado 15, Hurricane 9, Cyclone Armor 14 | Str 12-13, 22-26; Str for gear, rest Vit | Tornado / Tornado + Hurricane / skip physical+cold immunes | Cyclone Armor; Grizzly optional | A2 Pike, Might |
| Assassin (`Trapsin`) | Fire Blast 2-5, Burst of Speed 6-11, Wake of Fire 12-31 | 38 | Lightning Sentry 15, Death Sentry 9, Charged Bolt Sentry 10, Cloak, Mind Blast | Energy 2-3; Str 22-26 up to 48 (Spirit) | Lightning Sentry x5 / same + Death Sentry on corpses / Lower Resist | Burst of Speed | A2 Pike |
| Warlock (`AbyssWarlock`) | Miasma Bolt 2-11, Miasma Chains 12-15, Levitate 16, Blade Warp 18, Abyss 30 | 40, after all Nightmare quests | 1 each in the summons and sigils; Abyss 10, Miasma Chains 20, Miasma Bolt 3; Sigil: Death 63-69 | 48 Str, 35 Dex base at respec, rest Vit | Miasma Bolt (boss spam) + Abyss / Miasma Chains / Sigils, skip magic immunes | Goatman, Tainted, Defiler (Consume the Defiler before a boss) | A2 Might |

Every class shares the runeword milestones of the research, which become `BuildPlan` goals: Stealth at 17, Leaf at
19 (Druid, Assassin), Ancient's Pledge, a Staff of Teleportation 20-23 for classes without Teleport, a Wand of Lower
Resistance 30-35 in Nightmare, Spirit and Lore from Nightmare Countess runes, and Insight first on every mercenary.

A Paladin profile written out, to show the shape:

```csharp
public static CharacterProfile Hammerdin { get; } = new()
{
    Class = CharacterClass.Paladin, Build = "Hammerdin",
    Style = new(CombatKind.Melee, AttackRange: 3, CastRange: 3, MissileHalfWidth: 0),
    Skills = new(PreAttack: null, BossPrimary: SkillId.Zeal, OthersPrimary: SkillId.Zeal, ImmuneSecondary: null,
        LowManaFallback: SkillId.AttackSkill,
        ByLevel: [new SkillPhase(FromLevel: 19, Boss: SkillId.BlessedHammer, Others: SkillId.BlessedHammer,
                                 Aura: SkillId.Concentration, Style: CombatKind.Stationary)]),
    Plan = new(
        Before: [Phase.At(2, SkillId.Might), Phase.At(3, SkillId.Sacrifice), Phase.Range(6, 9, SkillId.HolyFire),
                 Phase.At(12, SkillId.Zeal, SkillId.Charge), Phase.Range(13, 19, SkillId.HolyFire)],
        Respec: new(Level: 19, Difficulty.Normal, Before: QuestId.Act3TheGuardian),
        After: [Phase.Respec(SkillId.BlessedHammer, 2, SkillId.Charge, 1, SkillId.Concentration, 1,
                             SkillId.BlessedAim, 8, SkillId.Vigor, 2), Phase.Range(20, 37, SkillId.BlessedHammer)],
        Stats: StatRule.VitalityAfterGear(energyAt: [12, 13]),
        MaxOrder: [SkillId.BlessedHammer, SkillId.Vigor, SkillId.Concentration, SkillId.BlessedAim]),
    Buffs = [new BuffSpec(SkillId.HolyShield, StateId.HolyShield, From: 24)],
    Mercenary = new(MercenaryKind.DesertMight, MercenaryKind.DesertMight, MercenaryKind.DesertMight, AreaId.LutGholein),
    Belt = new(HealingColumns: 3, ManaColumns: 1, RejuvenationColumns: 0),
    UsesMana = false,
    Survival = SurvivalOptions.Melee,
};
```

(Every id above is a real row of the library's enums; `Phase`, `StatRule` and `SurvivalOptions.Melee` are the
profile helpers of `D2Dotnet.Automation.Characters`.)

## 6.3 Combat roles

- **Ranged** (Sorceress, Necromancer, Amazon, Druid, Warlock): `RangedPositioning` (today's `WayToClearShot`, the
  missile line at `Style.MissileHalfWidth`, cast range from the profile instead of `CastRange = 20`), and the
  tactics `AvoidRetaliation`, `LineOfSight`, `Kite`, `ClearLine`.
- **Melee** (Paladin before respec, Barbarian): `MeleePositioning` (reach and reachability instead of a line of
  fire) and `MeleeSwing`, which walks into reach with the hover held through `IUnitTargeter.Hold`. Today melee is a
  bare `LeftClick` + 250 ms (Combat.cs:131-184), a path that has never run live, so it is proven on the Paladin
  first (stage 44). `CasterMeleeGiveUp` (Bot.cs:2882-2891, "not with the staff" past Normal) applies only when
  `Style.MeleeIsFallback`, so it can no longer gut a melee build.
- **Stationary** (Hammerdin): the default ranged tactics are turned off; `HammerPositioning` stands so the target
  is on the hammers' spiral, in the open.
- **Trapper** (Assassin): `TrapPlacement` lays 5 sentries at one spot and waits nearby.
- **Summoner** (Warlock's demons, a summon Necromancer later): `ISummonStrategy` keeps them up and
  `ITargetSelector` never targets them. `Monsters.IsPet` gains the Warlock's summons.
- Skill elements, area, pierce and missile flags come from `SkillTraits` (read from skills.txt and missiles.txt),
  so any skill of any class works without a hand table. `SkillTraitsTests` prove they equal Combat.cs's
  `Elements`/`PassOver`/`AreaSkills` (106-125) for the Sorceress's skills.
- "Her own missiles" (today `OwnFire` and `player.Class == Sorceress`, Bot.cs:2272-2284) becomes the profile's
  skills' missiles, from missiles.txt.

### What is cast at whom (since 14 December 2026)

Six services decide it for every class and build, from the game's tables and her profile, never by a check on a class:

| Service | What it decides | From |
| --- | --- | --- |
| `SkillOnTarget` | What a cast of one of her skills takes off one monster, and the life that has left: the one calculation of it, which the next two, the shots and the threat service ask | `SkillDamage`, masteries, synergies, weapon and chance to hit; `MonsterPowers`, resistances, defence, block |
| `ShotsInFlight` | How many more shots a target needs: none while those on their way (`EnoughOnItsWay` waits or turns to another) kill it | Her missiles in the game's memory, the mana each cost, `SkillOnTarget`, `SkillCooldowns` |
| `SkillEconomy` | Of her skills of one family (flying at the target, coming down on a spot, a blow), the one that takes the most life for the time and mana it costs, against this target | `SkillDamage` at the total `SkillLevels`, masteries and synergies; the target's life (`MonsterPowers`), resistances, defence and block; cast time and cooldown; mana weighs more the emptier her orb |
| `ShotLead` | Where a missile meets a target on the move | missiles.txt's velocity, how the target moved |
| `BlastForecast` | Where monsters will be when a blast comes down | `SkillTrait.AtItsSpot`, how they moved |
| `CrowdBlast` | When a blast is called down: at her own feet or her mercenary's for a crowd; then one on each place where some stand still or a raiser stands, none twice while one is on its way, before others are shot at and unless one is close by; then where three or more will be | `SkillCooldowns.SeenTo`, options in `CrowdBlastOptions` |

`SummonersFirstSelector` and `SummonerPriority` pass over a target while one of her blasts is on its way to it.

## 6.4 Movement without Teleport

`WalkMobility` is always there. The walking path, door opening and the stuck chain already work for any class
today. Each of the ~25 Teleport-gated branches becomes a capability question, and the walking fallback each already
has becomes the default:

| Today | After |
|-------|-------|
| `TeleportTravel(Player())` branches (Bot.cs:1261-1431) | `IMovement` picks the mobility per hop |
| Hidden wall by Teleport (1456-1458) | `HiddenWallHandler` only if a mobility `CanCrossHiddenWalls` |
| Dodges and curse kiting by Teleport (2332, 2370, 2520-2528) | `IMovement.EscapeAsync`: blink if possible, else walk |
| Boss and Diablo-beam teleports (2567-2593), fight teleports (2681-2817) | same |
| Mephisto moat (QuestsAct3.cs:123-244) | `MephistoMoatTactic.CanUse` needs `Can(Blink)`; otherwise `PlainBossTactic` wins, as the quest's own fallback does today |
| `TopUpMana` before teleports (QuestsAct3.cs:165/173, QuestsAct4.cs:114) | only when the chosen mobility costs mana |
| Teleport bound unconditionally (Bot.cs:70, Quests.cs:916) | bound only when a usable mobility requires it |
| Engagement on the way | nothing fought while a Blink mobility is usable (commit 6ec4b38); otherwise the walk's interjections fight what comes |

A class without Teleport can still buy a Staff of Teleportation (research: levels 20-23). `TeleportMobility`
reads charges from memory, so the staff turns it on with no class code.

## 6.5 Buffs, summons, mercenary

- `ProfileBuffs` casts each `BuffSpec` through `ISkillCaster.CastAtSelfAsync` when its `StateId` is missing, at
  `BuffMoment.Arrival`, `BeforeBoss` and `Lapsed` (checked by the Buffs interjection). Buffs are new behaviour, so
  for the Sorceress Frozen Armor is behind `profile.Buffs` and turned on in its own `behaviour:` commit.
- `ProfileSummons` recasts missing summons when no monster is within 15, and before a boss.
- `ProfileMercenary` hires per `MercenaryPlan` (the default Act 2 on reaching Act 4 Normal, Holy Freeze or Might
  later, the Barbarian's Act 1 Fire Rogue). It never swaps a geared mercenary, always resurrects (budget
  `min(hlvl²/2·15, 50,000)`), and strips his gear before any rehire. `MercenaryItemEvaluator` replaces
  `MercenaryScore`'s borrowed Barbarian needs (ItemRules.cs:360).
