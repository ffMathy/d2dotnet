using System.Collections.Frozen;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Characters;

// Stage 40 of docs/architecture.md (section 6.2): FireSorceress is today's build, its tables copied from where they were:
// the attack skills from SkillTableAttack's AttackSkills (was Combat.cs's), the build from the SampleBot's
// CharacterBuild.ByClass[Sorceress] with SorceressStrength, the respec from RespecQuest.IsDone, the mercenary from
// MercenaryService.KindFor, the belt from ProfileRestockPlan.BeltLayout, the caster flag from the three copies of the
// caster predicate, the mana kept after a Teleport from Bot.CanCast, her own fire on the ground from HazardService's OwnFire (stage 41),
// the life and mana a point of Vitality and Energy gives from GearEvaluator.NeedsOf (stage 42). SorceressProfileTests hold them equal. The comments
// moved with the tables.
//
// Generic is what every other class played with then, per class, so that a profile asked for any class gave the old
// answers (since stage 50 every class has its own, Builtin, and Generic is only the fallback for one without): no attack table (the right skill), no build (points left unspent), the mercenary of KindFor, the belt and
// caster flag of the caster predicate. (The section's GenericProfile, melee at range 3 and stats to Strength then
// Vitality, would have changed how those classes play: it is below since stage 43, for a class the library has no name for.)

/// <summary>The built-in profiles.</summary>
public static class Profiles
{
    // (Stage 41 of docs/architecture.md: HazardService's OwnFire, the same names, matched ignoring case as before.
    // First: the profiles below are built from it, and statics are set in the order they are written.)
    private static readonly IReadOnlyList<string> SorceressGroundFire = ["firewall", "firewallmaker", "blaze", "meteorfire"];

    /// <summary>
    /// A Fire Ball Sorceress with Teleport, as the guides have it (read 2026-12-10: Icy Veins' Fireball Sorceress, its
    /// stats table "Strength: enough for gear, Dexterity: enough for gear, Vitality: everything else, Energy: none";
    /// Maxroll's Meteor Sorceress, "enough Stat Points into Strength to equip your gear", the rest into Vitality).
    /// </summary>
    public static CharacterProfile FireSorceress { get; } = new()
    {
        Class = CharacterClass.Sorceress,
        Build = "Fire Sorceress",
        // (RangedPositioning's CastRange and MissileHalfWidth; the staff only without a castable skill.)
        Style = new CombatStyle(CombatKind.Ranged, CastRange: 20, MissileHalfWidth: 0.75, MeleeIsFallback: true),
        // The attack skills, strongest first.
        Skills = new SkillTable(
        [
            SkillId.FrozenOrb, SkillId.Blizzard, SkillId.Meteor, SkillId.ChainLightning, SkillId.GlacialSpike,
            SkillId.FireBall, SkillId.Lightning, SkillId.IceBlast, SkillId.ChargedBolt, SkillId.IceBolt, SkillId.FireBolt,
        ]),
        // Strength follows the gear (see Build.PointSpender.StrengthFor); no Energy (mana from gear, Warmth,
        // potions). Skills: one point each in Warmth, Frozen Armor, Teleport (Telekinesis before it) and Static Field (a
        // quarter of a boss's life a cast); then Fire Ball and Meteor to 20, each the other's synergy, then Fire Mastery,
        // and Fire Bolt last: with the two at 20 a level of Fire Mastery adds about 5% to both, one of Fire Bolt 3% to
        // Fire Ball and 2% to Meteor (maxroll's Meteor Sorceress has Fire Mastery before Fire Bolt too, read
        // 2026-12-14; Fire Bolt stood before it here until then). The skills each needs first
        // (Inferno, Blaze, Fire Wall for Meteor; Charged Bolt for Static Field) get their point on the way.
        Plan = new BuildPlan(
            Stats: [new StatTarget(StatId.Strength, 35)],
            RestOfTheStats: StatId.Vitality,
            Skills:
            [
                new(SkillId.FireBolt, 4), new(SkillId.Warmth, 1), new(SkillId.FrozenArmor, 1), new(SkillId.FireBolt, 7),
                new(SkillId.FireBall, 1), new(SkillId.FireBall, 8),
                new(SkillId.Teleport, 1), new(SkillId.StaticField, 1), new(SkillId.Meteor, 1), new(SkillId.FireMastery, 1),
                new(SkillId.FireBall, 20), new(SkillId.Meteor, 20), new(SkillId.FireMastery, 20), new(SkillId.FireBolt, 20),
            ])
        {
            // The Strength a Sorceress's gear asks at her stage of the game. The guides' end is 156, a Spirit Monarch's
            // (Icy Veins' Sorceress pages: "enough for gear", the Monarch the most of it); before that what the shields
            // and armour of the difficulty ask: Normal's light ones (a Large Shield 34, Light Plate 41), Nightmare's
            // exceptional ones (a Grim Shield 58, a Mage Plate 55, a Spirit in a Kite Shield's 47 or a Crown Shield's 89
            // at most), and Hell's elite, from the Monarch's level (54) on. Rising with her level inside each, so a few
            // points go there every level.
            StrengthGoal =
            [
                new StrengthRamp(Difficulty.Normal, 35, 50, 15, 40),
                new StrengthRamp(Difficulty.Nightmare, 50, 90, 40, 65),
                new StrengthRamp(Difficulty.Hell, 90, 156, 65, 80),
            ],
            GearStrengthCap = 156,
            // Points the build no longer spends: Energy past a Sorceress's 35 (the guides put none there; 80 went in
            // before): the Den of Evil's reset, once per difficulty.
            Respec = new RespecTrigger(QuestId.Act1DenOfEvil, StatId.Energy, 45),
        },
        // The guides (icy-veins fireball sorceress, gameslikefinder's mercenary guide, maxroll; read 2026-11-30): the Act
        // 2 mercenary for nearly every build; Holy Freeze (Defensive, Nightmare) the safe choice for a caster who stays
        // back.
        Mercenary = new MercenaryPlan(MercenaryKind.Act2Defensive, MercenaryKind.Act2Defensive, MercenaryKind.Act2Defensive, AreaId.LutGholein),
        // Healing in the first two columns, mana in the last two (a caster lives on it).
        Belt = new BeltLayout(HealingColumns: 2, ManaColumns: 2, RejuvenationColumns: 0),
        UsesMana = true,
        // (GearEvaluator.NeedsOf's numbers for a Sorceress: 2 life a point of Vitality, 2 mana a point of Energy.)
        LifePerVitality = 2,
        ManaPerEnergy = 2,
        // A Teleport leaves the mana for one Fire Ball and one Meteor (those she has): hops spent her mana, and she met
        // Diablo at 2%.
        MobilityManaReserve = [SkillId.FireBall, SkillId.Meteor],
        // Her own fire on the ground, which does not hurt her (a sorceress's Fire Wall, Blaze, Meteor's flames).
        OwnGroundFire = SorceressGroundFire,
        // (Stage 43's behaviour: commit.) Frozen Armor kept up: her plan puts a point in it early (the third step), and
        // the guides keep it on every Sorceress (Maxroll's Sorceress leveling and Blizzard guides: Frozen Armor 1); a
        // melee monster that hits her is frozen, and her defense is raised. Put on when she arrives in an area, before a
        // boss, and when it wears off on the way.
        Buffs = [new BuffSpec(SkillId.FrozenArmor, StateId.FrozenArmor)],
    };

    /// <summary>
    /// A Hammerdin, levelled as the guides have it (section 6.2's row, from Maxroll's Paladin leveling guide, read
    /// 2026-12-10): Might, Sacrifice, then Holy Fire and Zeal with Charge, swinging in melee; at 19 in Normal the Den of
    /// Evil's reset into Blessed Hammer with Concentration, Blessed Aim and Vigor, cast standing where the hammers spiral;
    /// Holy Shield from 24. [Preview] until a live run proves it (stage 44's deferred check).
    /// </summary>
    /// <remarks>
    /// (Stage 44 of docs/architecture.md. Departures from section 6.1's sketch, and why: the attack table is today's shape,
    /// a list strongest first (the hammers have no points before the respec, Zeal and Sacrifice none after it, so the list
    /// picks the right one), with the hammers' standing in a <see cref="CombatPhase"/> from her first point in Blessed
    /// Hammer; the auras are a list held on the right button between attacks (the left skill cannot be set without the
    /// screen yet, so Zeal and the hammers are cast with the right button and the aura is down while they are); she lives
    /// on mana after the respec (a hammer costs 5 or more), so <see cref="CharacterProfile.UsesMana"/> is true and the belt
    /// keeps two mana columns, not the sketch's false and 3/1; the plan's skill numbers at the respec are what level 19
    /// allows (a skill can have at most her level less its own, plus one), the rest into Blessed Aim, so the reset's points
    /// are spent at once; Charge is in the plan (Holy
    /// Shield needs it) but is not a way of moving yet, she walks.)
    /// </remarks>
    public static CharacterProfile Hammerdin { get; } = new()
    {
        Class = CharacterClass.Paladin,
        Build = "Hammerdin",
        // Before the respec: in melee, swinging with Zeal (Sacrifice before it), at a reach of 3.
        Style = new CombatStyle(CombatKind.Melee, CastRange: 3, MissileHalfWidth: 0) { AttackRange = 3 },
        Skills = new SkillTable([SkillId.Zeal, SkillId.Sacrifice]),
        // After it (her first point in Blessed Hammer): standing where the hammers spiral round her onto the target
        // (HammerPositioning), the hammers first; the ranged tactics are off for a stationary build.
        Phases =
        [
            new CombatPhase(SkillId.BlessedHammer,
                new CombatStyle(CombatKind.Stationary, CastRange: 3, MissileHalfWidth: 0) { AttackRange = 3 },
                new SkillTable([SkillId.BlessedHammer, SkillId.Zeal, SkillId.Sacrifice])),
        ],
        // The aura held between attacks, the best she has points in: Concentration after the respec, Holy Fire from 6,
        // Might before it.
        Auras = [SkillId.Concentration, SkillId.HolyFire, SkillId.Might],
        // Holy Shield from 24 (its level): defense, and a share of the hits blocked.
        Buffs = [new BuffSpec(SkillId.HolyShield, StateId.HolyShield, From: 24)],
        Plan = new BuildPlan(
            // Strength as the gear asks (25 is her start), Energy to 25 with the points of levels 12 and 13 (Zeal's and
            // Charge's mana), the rest Vitality.
            Stats: [new StatTarget(StatId.Strength, 25), new StatTarget(StatId.Energy, 25) { FromLevel = 12 }],
            RestOfTheStats: StatId.Vitality,
            // Might at 2, Sacrifice from 3 (her attack until Zeal), Holy Fire from 6 to 9 (a skill takes one point a
            // level past its own), the points of 10 and 11 saved for Zeal and Charge at 12, then Holy Fire.
            Skills:
            [
                new(SkillId.Might, 1), new(SkillId.Sacrifice, 3), new(SkillId.HolyFire, 4),
                new(SkillId.Zeal, 1) { SavePoints = true }, new(SkillId.Charge, 1) { SavePoints = true },
                new(SkillId.HolyFire, 20),
            ])
        {
            // At 19 in Normal (before Mephisto, whom the leveling skills are too weak for): the Den of Evil's reset.
            Respec = new RespecTrigger(QuestId.Act1DenOfEvil, Stat: null, Above: 0) { AtLevel = 19, OnlyOn = Difficulty.Normal },
            AfterRespec = new BuildPlan(
                // 18 points of Strength at the respec (43), then as the gear asks; the rest Vitality.
                Stats: [new StatTarget(StatId.Strength, 43)],
                RestOfTheStats: StatId.Vitality,
                // At 19: Blessed Hammer and Concentration 2 (their most at 19), Charge 1 and Vigor 2 (the skills they
                // need come on the way), the rest into Blessed Aim (8 at most at 19, the hammers' synergy); Holy Shield at
                // 24; then the hammers maxed, Vigor, Concentration and Blessed Aim after.
                Skills:
                [
                    new(SkillId.BlessedHammer, 2), new(SkillId.Concentration, 2), new(SkillId.Charge, 1), new(SkillId.Vigor, 2),
                    new(SkillId.BlessedAim, 8), new(SkillId.HolyShield, 1),
                    new(SkillId.BlessedHammer, 20), new(SkillId.Vigor, 20), new(SkillId.Concentration, 20), new(SkillId.BlessedAim, 20),
                ])
            {
                // The Strength her gear asks at her stage of the game: the Sorceress's ramps from 43 (the same shields
                // and armour, a Spirit Monarch's 156 at the end, which the guides give the Hammerdin too).
                StrengthGoal =
                [
                    new StrengthRamp(Difficulty.Normal, 43, 50, 19, 40),
                    new StrengthRamp(Difficulty.Nightmare, 50, 90, 40, 65),
                    new StrengthRamp(Difficulty.Hell, 90, 156, 65, 80),
                ],
                GearStrengthCap = 156,
            },
        },
        // Magic immunes (the hammers' damage is magic) left to the mercenary.
        Immunity = new ImmunityFallback(Mercenary: true),
        // The Act 2 Might mercenary (offensive: Might in Nightmare), as today's KindFor gave a Paladin.
        Mercenary = new MercenaryPlan(MercenaryKind.Act2Offensive, MercenaryKind.Act2Offensive, MercenaryKind.Act2Offensive, AreaId.LutGholein),
        Belt = new BeltLayout(HealingColumns: 2, ManaColumns: 2, RejuvenationColumns: 0),
        UsesMana = true,
        // (GearEvaluator.NeedsOf's numbers for a Paladin: 3 life a point of Vitality, 1.5 mana a point of Energy.)
        LifePerVitality = 3,
        ManaPerEnergy = 1.5,
        // No Teleport: no mana kept for one.
        MobilityManaReserve = [],
        Preview = true,
    };

    /// <summary>
    /// A Bone Necromancer, levelled as the guides have it (section 6.2's row, from Maxroll's Necromancer leveling guide, read
    /// 2026-12-11): Teeth from 2, Clay Golem at 6, Amplify Damage, Iron Maiden, Bone Armor at 14, Bone Wall, Corpse Explosion
    /// at 17 and Bone Spear from 18; at 26 on reaching Nightmare the Den of Evil's reset into Corpse Explosion, Bone Spear and
    /// Bone Prison, then Bone Spear, Bone Prison, Bone Wall and Teeth maxed. Bone Armor and the Clay Golem kept up; a corpse
    /// among the monsters blown up before each attack. [Preview] until a live run proves it (stage 45's deferred check).
    /// </summary>
    /// <remarks>
    /// (Stage 45 of docs/architecture.md. Departures from section 6.2's row, and why: the attack table is today's list
    /// shape, Bone Spear then Teeth (the table takes the strongest with 4 points, so Teeth until Bone Spear has them),
    /// with no boss skill of its own; Bone Prison and Bone Wall are in the plan (Bone Prison is the guide's, and needs Bone
    /// Wall) but are not cast: a wall round a boss is a placement no role makes yet; Iron Maiden and Amplify Damage are in
    /// the plan as the guide's, Amplify cast only at a monster her attacks do not hurt (the immunity's curse), Iron Maiden
    /// not at all (a curse before a boss is no role yet); the respec's skill numbers are what level 26 allows (Bone Spear 9
    /// is its most at 26, Bone Prison 3 its most), so the reset's points are spent at once.)
    /// </remarks>
    public static CharacterProfile BoneNecro { get; } = new()
    {
        Class = CharacterClass.Necromancer,
        Build = "Bone Necromancer",
        // From afar, with a clear line, as the Fire Sorceress (RangedPositioning); the wand only without a castable skill.
        Style = new CombatStyle(CombatKind.Ranged, CastRange: 20, MissileHalfWidth: 0.75, MeleeIsFallback: true),
        // Bone Spear (through every monster on its line) once it has its points, Teeth (a fan of them, for crowds) before.
        Skills = new SkillTable([SkillId.BoneSpear, SkillId.Teeth]),
        // A corpse among the monsters blown up before an attack: Bone Spear kills one or two, the blast clears the rest.
        CorpseFollowUp = SkillId.CorpseExplosion,
        // Bone Armor (it soaks melee damage) from her point at 14; the Clay Golem (he slows what he hits and holds them
        // off her) from 6.
        Buffs = [new BuffSpec(SkillId.BoneArmor, StateId.BoneArmor)],
        Summons = [new SummonSpec(SkillId.ClayGolem) { Units = [MonsterId.ClayGolem] }],
        Plan = new BuildPlan(
            // Strength as the gear asks (15 is her start); Energy to 35 with the points of levels 2 and 3 (Teeth's mana);
            // Strength to 25 at 12 and 13 and to 47 from 17 (the guide's bursts for Stealth's and Ancient's Pledge's
            // shields and armour); the rest Vitality.
            Stats:
            [
                new StatTarget(StatId.Strength, 15), new StatTarget(StatId.Energy, 35),
                new StatTarget(StatId.Strength, 25) { FromLevel = 12 }, new StatTarget(StatId.Strength, 47) { FromLevel = 17 },
            ],
            RestOfTheStats: StatId.Vitality,
            // Teeth from 2 (the Den of Evil's point too: a point Clay Golem cannot take before 6 goes on to Teeth), Clay
            // Golem at 6, Teeth again to 10, Amplify Damage at 11, Iron Maiden at 12, Teeth at 13, Bone Armor at 14, Bone
            // Wall with Radament's point and 15 and 16, Corpse Explosion at 17, Bone Spear from 18 to 20, then Corpse
            // Explosion with Izual's points and from 21.
            Skills:
            [
                new(SkillId.Teeth, 4), new(SkillId.ClayGolem, 1), new(SkillId.Teeth, 9), new(SkillId.AmplifyDamage, 1),
                new(SkillId.IronMaiden, 1), new(SkillId.Teeth, 10), new(SkillId.BoneArmor, 1), new(SkillId.BoneWall, 3),
                new(SkillId.CorpseExplosion, 1), new(SkillId.BoneSpear, 3), new(SkillId.CorpseExplosion, 20),
            ])
        {
            // At 26, on reaching Nightmare: the Den of Evil's reset (Nightmare's Akara).
            Respec = new RespecTrigger(QuestId.Act1DenOfEvil, Stat: null, Above: 0) { AtLevel = 26, OnlyOn = Difficulty.Nightmare },
            AfterRespec = new BuildPlan(
                // Strength as the gear asks (her start of 15, then what the worn gear and a clear upgrade ask); the rest
                // Vitality.
                Stats: [new StatTarget(StatId.Strength, 15)],
                RestOfTheStats: StatId.Vitality,
                // At 26: Corpse Explosion 10, Bone Spear 9 and Bone Prison 3 (their most at 26; Teeth, Bone Armor and Bone
                // Wall on the way), the Clay Golem and Amplify Damage 1, the rest of the 29 (Bone Spear can take no more)
                // into Bone Wall, a synergy of Bone Spear's; then Bone Spear, Bone Prison, Bone Wall and Teeth maxed.
                Skills:
                [
                    new(SkillId.CorpseExplosion, 10), new(SkillId.BoneSpear, 9), new(SkillId.BonePrison, 3),
                    new(SkillId.ClayGolem, 1), new(SkillId.AmplifyDamage, 1), new(SkillId.BoneWall, 3),
                    new(SkillId.BoneSpear, 20), new(SkillId.BonePrison, 20), new(SkillId.BoneWall, 20), new(SkillId.Teeth, 20),
                ]),
        },
        // A magic immune (her Teeth and Bone Spear are magic): a corpse beside it blown up, Amplify Damage on it once a
        // fight (the blast's physical half), else left to the mercenary.
        Immunity = new ImmunityFallback(Curses: [SkillId.AmplifyDamage], Mercenary: true) { AtCorpse = SkillId.CorpseExplosion },
        // The Act 2 Defensive mercenary (Holy Freeze in Nightmare), as today's KindFor gave a Necromancer.
        Mercenary = new MercenaryPlan(MercenaryKind.Act2Defensive, MercenaryKind.Act2Defensive, MercenaryKind.Act2Defensive, AreaId.LutGholein),
        // A caster: healing in the first two columns, mana in the last two.
        Belt = new BeltLayout(HealingColumns: 2, ManaColumns: 2, RejuvenationColumns: 0),
        UsesMana = true,
        // (GearEvaluator.NeedsOf's numbers for a Necromancer: 2 life a point of Vitality, 2 mana a point of Energy.)
        LifePerVitality = 2,
        ManaPerEnergy = 2,
        // No Teleport: no mana kept for one.
        MobilityManaReserve = [],
        Preview = true,
    };

    /// <summary>
    /// A War Cry Barbarian, levelled as the guides have it (section 6.2's row, from Maxroll's Barbarian leveling guide, read
    /// 2026-12-11) with one weapon and a shield: Bash, Leap at 6, the shouts (Howl, Taunt, Battle Cry, Shout, Battle Orders
    /// from 24, Battle Command and War Cry at 30), in melee; at 31 in Normal the Den of Evil's reset into War Cry and its
    /// synergies (Battle Cry, Battle Orders, Battle Command), then War Cry maxed. Battle Command, Battle Orders and Shout
    /// kept up; Leap the way out of a danger; an Act 1 Fire Rogue, whose fire hurts what her physical blows do not.
    /// [Preview] until a live run proves it (stage 46's deferred check).
    /// </summary>
    /// <remarks>
    /// (Stage 46 of docs/architecture.md. Departures from the guide, and why: the guide levels with two weapons (Double
    /// Swing at 6, Frenzy at 24, Double Throw) and Mace Mastery for its scepters; the gear here is one weapon and a shield
    /// of any kind (GearEvaluator has no off-hand weapon, nor a weapon's kind), so those points go into Bash, the guide's
    /// attack before Double Swing, and the table is War Cry then Bash; the respec is the Den of Evil's reset at Akara at 31
    /// in Normal, not the Cow Level's (no role runs the Cow Level), and its 34 points leave out the guide's single points in
    /// Whirlwind, Concentrate (with Stun), Leap Attack and Mace Mastery, which nothing casts, for Battle Cry (13, a synergy
    /// of War Cry's) and a second point of Battle Command; the Dexterity for 50% block from 40 has no form yet (no block
    /// chance is read), so the guide's Dexterity at the respec and over 32 to 40 are targets; the mercenary is an Act 1
    /// Rogue of Fire Arrow from Kashya on every difficulty (the guide's, from level 20; there is no level rule for a hire).)
    /// </remarks>
    public static CharacterProfile WarCryBarb { get; } = new()
    {
        Class = CharacterClass.Barbarian,
        Build = "War Cry Barbarian",
        // In melee, at a reach of 3: Bash swung at the target, War Cry (round her, stunning) once it has its points.
        Style = new CombatStyle(CombatKind.Melee, CastRange: 3, MissileHalfWidth: 0) { AttackRange = 3 },
        // War Cry once it has 4 points (from the respec, when Bash keeps none), Bash before (the table takes the strongest
        // with 4 points, or as many as the best has).
        Skills = new SkillTable([SkillId.WarCry, SkillId.Bash]),
        // The shouts kept up: Battle Command first (a skill more for Battle Orders), Battle Orders (life, mana and stamina,
        // hers and her mercenary's), Shout (defense); each from her first point in it.
        Buffs =
        [
            new BuffSpec(SkillId.BattleCommand, StateId.BattleCommand), new BuffSpec(SkillId.BattleOrders, StateId.BattleOrders),
            new BuffSpec(SkillId.Shout, StateId.Shout),
        ],
        Plan = new BuildPlan(
            // Strength as the gear asks (30 is her start); Dexterity to 35 with the points of 8 to 10, Strength to 41 with
            // those of 11 to 13 (the guide's; it puts 4 of 13's into Vitality, here into the next level's), the rest
            // Vitality.
            Stats:
            [
                new StatTarget(StatId.Strength, 30), new StatTarget(StatId.Dexterity, 35) { FromLevel = 8 },
                new StatTarget(StatId.Strength, 41) { FromLevel = 11 },
            ],
            RestOfTheStats: StatId.Vitality,
            // Bash from 2 (the Den of Evil's point too), the point of 5 saved for Leap at 6, Bash on to 12 (the guide's
            // Double Swing and Bash), Howl and Shout (with Radament's point: the guide's Shout at 21, here as soon as Howl
            // is in, a melee build's defense), Taunt, Battle Cry at 18, Increased Stamina, Battle Orders at 24 and Increased
            // Speed; every point a skill of the plan cannot take yet goes into Bash (to 20, the guide's Bash, Mace Mastery,
            // Double Throw and Frenzy), then Battle Orders to 5; War Cry at 30 (the point saved for it once Battle Orders
            // has its 5), Battle Command, then War Cry. (Without the guide's saves before Battle Cry and Battle Orders: three
            // points each stood unspent for levels, which Bash takes.)
            Skills:
            [
                new(SkillId.Bash, 4), new(SkillId.Leap, 1) { SavePoints = true }, new(SkillId.Bash, 12),
                new(SkillId.Howl, 1), new(SkillId.Shout, 1), new(SkillId.Taunt, 1), new(SkillId.BattleCry, 1),
                new(SkillId.IncreasedStamina, 1), new(SkillId.BattleOrders, 1), new(SkillId.IncreasedSpeed, 1),
                new(SkillId.Bash, 20), new(SkillId.BattleOrders, 5), new(SkillId.WarCry, 1) { SavePoints = true },
                new(SkillId.BattleCommand, 1), new(SkillId.WarCry, 20),
            ])
        {
            // At 31 in Normal (the guide's, after the Cow Level): the Den of Evil's reset.
            Respec = new RespecTrigger(QuestId.Act1DenOfEvil, Stat: null, Above: 0) { AtLevel = 31, OnlyOn = Difficulty.Normal },
            AfterRespec = new BuildPlan(
                // Strength 43 and Dexterity 60 at the respec (the guide's 13 and 40 points over her start), Dexterity to
                // 65 from 34 and to 70 from 38 (the guide's 10 over 32 to 40), then as the gear asks; the rest Vitality.
                Stats:
                [
                    new StatTarget(StatId.Strength, 43), new StatTarget(StatId.Dexterity, 60),
                    new StatTarget(StatId.Dexterity, 65) { FromLevel = 34 }, new StatTarget(StatId.Dexterity, 70) { FromLevel = 38 },
                ],
                RestOfTheStats: StatId.Vitality,
                // At 31: War Cry 2, Battle Orders 8 and Battle Command 2 (their most at 31; Howl, Taunt, Battle Cry and
                // Shout on the way), Leap, Increased Speed and Natural Resistance 1 (Increased Stamina and Iron Skin on the
                // way), Bash 1, the rest of the 34 into Battle Cry (13); then War Cry maxed, Battle Cry, Taunt and Howl
                // (its synergies) after.
                Skills:
                [
                    new(SkillId.WarCry, 2), new(SkillId.BattleOrders, 8), new(SkillId.BattleCommand, 2), new(SkillId.Leap, 1),
                    new(SkillId.IncreasedSpeed, 1), new(SkillId.NaturalResistance, 1), new(SkillId.Bash, 1), new(SkillId.BattleCry, 13),
                    new(SkillId.WarCry, 20), new(SkillId.BattleCry, 20), new(SkillId.Taunt, 20), new(SkillId.Howl, 20),
                ])
            {
                // The Strength her gear asks at her stage of the game: the Sorceress's ramps from 43 (a Spirit Monarch's
                // 156 at the end, as for the Hammerdin).
                StrengthGoal =
                [
                    new StrengthRamp(Difficulty.Normal, 43, 50, 31, 40),
                    new StrengthRamp(Difficulty.Nightmare, 50, 90, 40, 65),
                    new StrengthRamp(Difficulty.Hell, 90, 156, 65, 80),
                ],
                GearStrengthCap = 156,
            },
        },
        // A physical immune (War Cry and Bash are physical) left to the mercenary, whose arrows burn.
        Immunity = new ImmunityFallback(Mercenary: true),
        // The Act 1 Fire Rogue (Maxroll's Barbarian guide), from Kashya, on every difficulty.
        Mercenary = new MercenaryPlan(MercenaryKind.Act1Fire, MercenaryKind.Act1Fire, MercenaryKind.Act1Fire, AreaId.RogueEncampment),
        // Today's belt for a Barbarian: three columns of healing, one of mana.
        Belt = new BeltLayout(HealingColumns: 3, ManaColumns: 1, RejuvenationColumns: 0),
        UsesMana = false,
        // (GearEvaluator.NeedsOf's numbers for a Barbarian: 3 life a point of Vitality, 1.5 mana a point of Energy.)
        LifePerVitality = 3,
        ManaPerEnergy = 1.5,
        // No Teleport: no mana kept for one.
        MobilityManaReserve = [],
        Preview = true,
    };

    /// <summary>
    /// A Javazon, levelled as the guides have it (section 6.2's row, from Maxroll's Amazon leveling guide, read 2026-12-11):
    /// Fire Arrow from 2 (with a bow when she finds one), Poison Javelin at 6 to 10 thrown from her javelins, Exploding
    /// Arrow with a bow from 12 to 31; at 38 in Nightmare (where fire immunes stop the arrows) the Den of Evil's reset into
    /// Lightning Fury and Charged Strike with Pierce and the dodges, thrown from javelins with a shield, then Lightning Fury,
    /// Charged Strike, Lightning Bolt and Power Strike maxed. A Wand of Lower Resistance on the weapon swap from Nightmare
    /// and level 30, cast at a monster her element does not hurt; else it is left to the mercenary. [Preview] until a live
    /// run proves it (stage 47's deferred check).
    /// </summary>
    /// <remarks>
    /// (Stage 47 of docs/architecture.md. Departures from the guide, and why: the attack table is today's list shape by
    /// phase (the table takes the strongest she has 4 points in, or as many as the best has, of those her weapon casts), so
    /// before Exploding Arrow her javelins throw Poison Javelin and a bow shoots Fire Arrow; the weapon she wants is the one
    /// her first attack with points is cast with (GearEvaluator.WeaponsWanted: a bow for Fire Arrow at 2 to 5 and Exploding
    /// Arrow, javelins for Poison Javelin and Lightning Fury), so a found bow replaces the javelins at 2 and javelins come
    /// back at 6 only when found or bought; Charged Strike, a melee strike, is not cast (the profile's style is one per
    /// phase, and hers is ranged: its points are Lightning Fury's synergy and the guide's boss skill waits for a role that
    /// strikes in melee inside a ranged build); Multiple Shot, Dodge, Avoid and Evade are in the plan as the guide's, not
    /// cast (the dodges are passive); the Dexterity "for 50% block" has no form (no block chance is read), so it is a target
    /// for a shield of about 40% block at 38 and after (15 + 2.5 a level); the mercenary is today's Act 2 Might from Greiz,
    /// without the guide's Pike from Halbu (no role buys him a weapon).)
    /// </remarks>
    public static CharacterProfile Javazon { get; } = new()
    {
        Class = CharacterClass.Amazon,
        Build = "Javazon",
        // From afar, with a clear line, as the Fire Sorceress (RangedPositioning); a swing only without a castable skill.
        Style = new CombatStyle(CombatKind.Ranged, CastRange: 20, MissileHalfWidth: 0.75, MeleeIsFallback: true),
        // Before Exploding Arrow: Poison Javelin from her javelins (its cloud for packs), Fire Arrow from a bow, Magic Arrow
        // (a bow, no mana) before them.
        Skills = new SkillTable([SkillId.PoisonJavelin, SkillId.FireArrow, SkillId.MagicArrow]),
        Phases =
        [
            // From her first point in Exploding Arrow (12): a bow, the arrow that bursts where it hits.
            new CombatPhase(SkillId.ExplodingArrow, new CombatStyle(CombatKind.Ranged, CastRange: 20, MissileHalfWidth: 0.75, MeleeIsFallback: true),
                new SkillTable([SkillId.ExplodingArrow, SkillId.FireArrow, SkillId.MagicArrow])),
            // From the respec (Lightning Fury, 38): javelins, the bolts that split at every monster hit.
            new CombatPhase(SkillId.LightningFury, new CombatStyle(CombatKind.Ranged, CastRange: 20, MissileHalfWidth: 0.75, MeleeIsFallback: true),
                new SkillTable([SkillId.LightningFury])),
        ],
        Plan = new BuildPlan(
            // Strength as the gear asks (20 is her start); Dexterity to 28 and Strength to 27 with the points of 12 and 13
            // (the guide's 3 and 2 at 12, 5 at 13), Energy to 30 with those of 14 to 16 (the guide's, for the arrows'
            // mana); the rest Vitality.
            Stats:
            [
                new StatTarget(StatId.Strength, 20), new StatTarget(StatId.Dexterity, 28) { FromLevel = 12 },
                new StatTarget(StatId.Strength, 27) { FromLevel = 12 }, new StatTarget(StatId.Energy, 30) { FromLevel = 14 },
            ],
            RestOfTheStats: StatId.Vitality,
            // Fire Arrow from 2 to 5, Magic Arrow with the Den of Evil's point, Poison Javelin from 6 to 10, Multiple Shot at
            // 11, Exploding Arrow from 12 (a point a level to 31; the quests' points, which it cannot take yet, go on to
            // Fire Arrow, as the guide's Radament and Izual), then Fire Arrow.
            Skills:
            [
                new(SkillId.FireArrow, 4), new(SkillId.MagicArrow, 1), new(SkillId.PoisonJavelin, 5), new(SkillId.MultipleShot, 1),
                new(SkillId.ExplodingArrow, 20), new(SkillId.FireArrow, 20),
            ])
        {
            // At 38 in Nightmare (Act 4's fire immunes): the Den of Evil's reset.
            Respec = new RespecTrigger(QuestId.Act1DenOfEvil, Stat: null, Above: 0) { AtLevel = 38, OnlyOn = Difficulty.Nightmare },
            AfterRespec = new BuildPlan(
                // Strength 50 (her shield and javelins) and Dexterity 110 at the respec (about 50% block with a 40% shield),
                // then 125 from 44, 140 from 50 and 165 from 60 (15 + 2.5 a level); Strength then as the gear asks (the
                // Hammerdin's ramps); the rest Vitality.
                Stats:
                [
                    new StatTarget(StatId.Strength, 50), new StatTarget(StatId.Dexterity, 110),
                    new StatTarget(StatId.Dexterity, 125) { FromLevel = 44 }, new StatTarget(StatId.Dexterity, 140) { FromLevel = 50 },
                    new StatTarget(StatId.Dexterity, 165) { FromLevel = 60 },
                ],
                RestOfTheStats: StatId.Vitality,
                // At 38: Lightning Fury 9 (its most at 38; Poison Javelin, Lightning Bolt and Plague Javelin on the way),
                // Pierce 5 (Critical Strike and Penetrate on the way), Dodge, Avoid and Evade 1, the rest into Charged Strike
                // (19 with the guide's points; Jab and Power Strike on the way); then Lightning Fury, Charged Strike,
                // Lightning Bolt and Power Strike maxed.
                Skills:
                [
                    new(SkillId.LightningFury, 9), new(SkillId.Pierce, 5), new(SkillId.Dodge, 1), new(SkillId.Avoid, 1), new(SkillId.Evade, 1),
                    new(SkillId.ChargedStrike, 19),
                    new(SkillId.LightningFury, 20), new(SkillId.ChargedStrike, 20), new(SkillId.LightningBolt, 20), new(SkillId.PowerStrike, 20),
                ])
            {
                // The Strength her gear asks at her stage of the game: the Sorceress's ramps from 50 (a Spirit Monarch's 156
                // at the end).
                StrengthGoal =
                [
                    new StrengthRamp(Difficulty.Nightmare, 50, 90, 38, 65),
                    new StrengthRamp(Difficulty.Hell, 90, 156, 65, 80),
                ],
                GearStrengthCap = 156,
            },
        },
        // A monster her element does not hurt (a fire immune to her arrows, a lightning immune to her javelins): Lower
        // Resist from the wand on her weapon swap (from Nightmare and 30), else left to the mercenary.
        Immunity = new ImmunityFallback(Curses: [SkillId.LowerResist], Mercenary: true),
        // The Act 2 Might mercenary (offensive), as today's KindFor gave an Amazon.
        Mercenary = new MercenaryPlan(MercenaryKind.Act2Offensive, MercenaryKind.Act2Offensive, MercenaryKind.Act2Offensive, AreaId.LutGholein),
        // Every attack of hers costs mana: healing in the first two columns, mana in the last two.
        Belt = new BeltLayout(HealingColumns: 2, ManaColumns: 2, RejuvenationColumns: 0),
        UsesMana = true,
        // (GearEvaluator.NeedsOf's numbers for an Amazon: 2 life a point of Vitality, 1.5 mana a point of Energy.)
        LifePerVitality = 2,
        ManaPerEnergy = 1.5,
        // No Teleport: no mana kept for one.
        MobilityManaReserve = [],
        Preview = true,
    };

    /// <summary>
    /// A Wind Druid, levelled as the guides have it (section 6.2's row, from Maxroll's Druid leveling guide, read
    /// 2026-12-11): Firestorm from 2, Molten Boulder at 6 and 7, Firestorm to 11, Fissure a point a level from 12 to 26
    /// (the quests' points to Firestorm), then Firestorm, Fissure and Firestorm again and Volcano at 38, cast from afar; at
    /// 38 in Nightmare the Den of Evil's reset into Tornado, Hurricane and Cyclone Armor, then those and Twister maxed.
    /// Cyclone Armor kept up, Hurricane cast round her as a fight begins; what her element does not hurt (a fire immune
    /// before the respec, a physical one after it) left to the mercenary. [Preview] until a live run proves it (stage 48's
    /// deferred check).
    /// </summary>
    /// <remarks>
    /// (Stage 48 of docs/architecture.md. Departures from the guide, and why: the attack table is today's list shape by
    /// phase (the table takes the strongest she has 4 points in, or as many as the best has; in a pack the first that hits
    /// an area), so Firestorm leads with Molten Boulder after it, then from her first point in Fissure, Fissure; Molten
    /// Boulder's fire is all that is counted of it (skills.txt's EType), so it is no answer to a fire immune, which is left
    /// to the mercenary as the guide's "skip"; Volcano's one point at 38 is in the plan, not cast (the reset comes at
    /// once); the quests' points Fissure cannot take yet wait for it and go to Firestorm at 26, not at once (CharacterBuild
    /// spends in plan order and does not skip a capped step, as for the Javazon); the cast range of each phase is a third
    /// of a Fire Ball's flight for Firestorm (its waves' 40 frames at 8, against the Fire Ball's 50 at 20), more for
    /// Fissure (cast at a spot, its cracks round it) and Tornado (75 frames at 8), unproven live; Hurricane is cast as a
    /// fight begins (<see cref="CharacterProfile.FightBuffs"/>), not kept up on the way: it lasts seconds and costs much
    /// mana; the reset's 42 points (37 levels, both Dens of Evil, Radament's and Izual's) go Tornado 15 and Hurricane 9
    /// (their most at 38), Cyclone Armor 14, and the rest into Twister (a synergy of both), where the guide leaves "5
    /// unspent"; the optional Grizzly is left out (a summon as a decoy is no role yet); the mercenary is today's Act 2 Might
    /// from Greiz, without the guide's Pike from Halbu (no role buys him a weapon).)
    /// </remarks>
    public static CharacterProfile WindDruid { get; } = new()
    {
        Class = CharacterClass.Druid,
        Build = "Wind Druid",
        // Firestorm's waves run a short way along the ground: from close, with a clear line (RangedPositioning); the staff
        // only without a castable skill.
        Style = new CombatStyle(CombatKind.Ranged, CastRange: 8, MissileHalfWidth: 0.75, MeleeIsFallback: true),
        // Firestorm (three waves of fire along the ground), Molten Boulder (it rolls through a pack, a trail of fire behind).
        Skills = new SkillTable([SkillId.Firestorm, SkillId.MoltenBoulder]),
        Phases =
        [
            // From her first point in Fissure (12): the ground split under the target, eruptions all round it; Firestorm
            // and Molten Boulder behind it (the cheapest for a weak monster).
            new CombatPhase(SkillId.Fissure, new CombatStyle(CombatKind.Ranged, CastRange: 12, MissileHalfWidth: 0.75, MeleeIsFallback: true),
                new SkillTable([SkillId.Fissure, SkillId.Firestorm, SkillId.MoltenBoulder])),
            // From the respec (Tornado, 38): the whirlwinds that go on through every monster.
            new CombatPhase(SkillId.Tornado, new CombatStyle(CombatKind.Ranged, CastRange: 12, MissileHalfWidth: 0.75, MeleeIsFallback: true),
                new SkillTable([SkillId.Tornado])),
        ],
        // Cyclone Armor (it soaks fire, cold and lightning damage) from her first point in it, after the respec.
        Buffs = [new BuffSpec(SkillId.CycloneArmor, StateId.CycloneArmor)],
        // Hurricane (a storm of cold round her, for seconds) as a fight begins.
        FightBuffs = [new BuffSpec(SkillId.Hurricane, StateId.Hurricane)],
        Plan = new BuildPlan(
            // Strength as the gear asks (15 is her start); to 25 with the points of 12 and 13, to 43 from 22 (the guide's 18
            // over 22 to 25, the other 2 Vitality) and 47 from 26 (its 4); the rest Vitality.
            Stats:
            [
                new StatTarget(StatId.Strength, 15), new StatTarget(StatId.Strength, 25) { FromLevel = 12 },
                new StatTarget(StatId.Strength, 43) { FromLevel = 22 }, new StatTarget(StatId.Strength, 47) { FromLevel = 26 },
            ],
            RestOfTheStats: StatId.Vitality,
            // Firestorm from 2 (the Den of Evil's point too) to 5, Molten Boulder at 6 and 7, Firestorm to 9 at 11, Fissure a
            // point a level from 12 to 15 at 26 (the quests' points to Firestorm, 12), Firestorm 14 (Nightmare's Den of Evil
            // and 27), Fissure to 19 (28 to 31), Firestorm to 20 (32 to 37), Volcano at 38.
            Skills:
            [
                new(SkillId.Firestorm, 5), new(SkillId.MoltenBoulder, 2), new(SkillId.Firestorm, 9), new(SkillId.Fissure, 15),
                new(SkillId.Firestorm, 14), new(SkillId.Fissure, 19), new(SkillId.Firestorm, 20), new(SkillId.Volcano, 1),
            ])
        {
            // At 38 in Nightmare (the guide's "about 38, before Mephisto"): the Den of Evil's reset.
            Respec = new RespecTrigger(QuestId.Act1DenOfEvil, Stat: null, Above: 0) { AtLevel = 38, OnlyOn = Difficulty.Nightmare },
            AfterRespec = new BuildPlan(
                // Strength 47 at the respec (her gear of before), then as the gear asks; the rest Vitality.
                Stats: [new StatTarget(StatId.Strength, 47)],
                RestOfTheStats: StatId.Vitality,
                // At 38: Tornado 15 and Hurricane 9 (their most at 38; Arctic Blast, Cyclone Armor and Twister on the way),
                // Cyclone Armor 14, the rest of the 42 into Twister (3); then Tornado, Hurricane, Cyclone Armor and Twister
                // maxed.
                Skills:
                [
                    new(SkillId.Tornado, 15), new(SkillId.Hurricane, 9), new(SkillId.CycloneArmor, 14), new(SkillId.Twister, 3),
                    new(SkillId.Tornado, 20), new(SkillId.Hurricane, 20), new(SkillId.CycloneArmor, 20), new(SkillId.Twister, 20),
                ])
            {
                // The Strength her gear asks at her stage of the game: the Sorceress's ramps from 50 (a Spirit Monarch's 156
                // at the end).
                StrengthGoal =
                [
                    new StrengthRamp(Difficulty.Nightmare, 50, 90, 38, 65),
                    new StrengthRamp(Difficulty.Hell, 90, 156, 65, 80),
                ],
                GearStrengthCap = 156,
            },
        },
        // A monster her element does not hurt (a fire immune to her leveling skills, a physical immune to Tornado): left to
        // the mercenary (the guide's "skip").
        Immunity = new ImmunityFallback(Mercenary: true),
        // The Act 2 Might mercenary (offensive), as today's KindFor gave a Druid.
        Mercenary = new MercenaryPlan(MercenaryKind.Act2Offensive, MercenaryKind.Act2Offensive, MercenaryKind.Act2Offensive, AreaId.LutGholein),
        // Every attack of hers costs mana: healing in the first two columns, mana in the last two.
        Belt = new BeltLayout(HealingColumns: 2, ManaColumns: 2, RejuvenationColumns: 0),
        UsesMana = true,
        // (GearEvaluator.NeedsOf's numbers for a Druid: 3 life a point of Vitality, 2 mana a point of Energy.)
        LifePerVitality = 3,
        ManaPerEnergy = 2,
        // No Teleport: no mana kept for one.
        MobilityManaReserve = [],
        // Molten Boulder's trail of fire on the ground, which does not hurt her: not stepped out of.
        OwnGroundFire = ["moltenboulderfirepath"],
        Preview = true,
    };

    /// <summary>
    /// A trap Assassin, levelled as the guides have it (section 6.2's row, from Maxroll's Assassin leveling guide, read
    /// 2026-12-11): Fire Blast from 2 with Claw Mastery's point (the Den of Evil's), Burst of Speed at 6 and 7 and from 9 to
    /// 11, Fire Blast at 8, Wake of Fire a point a level from 12 to 31, then Fire Blast; at 38 in Nightmare the Den of
    /// Evil's reset into the sentries (Lightning Sentry, Death Sentry, Charged Bolt Sentry), Burst of Speed, Cloak of Shadows
    /// and Mind Blast, then Lightning Sentry, Charged Bolt Sentry, Shock Web and Fire Blast maxed. Fire Blast thrown from
    /// afar; from 12 two Wake of Fire traps laid by the target, Fire Blast thrown while they burn; after the respec five
    /// Lightning Sentries at one spot and she waits by them. Burst of Speed kept up; a monster her element does not hurt
    /// gets a Death Sentry by a corpse beside it, Lower Resist from the wand on her weapon swap, else the mercenary.
    /// [Preview] until a live run proves it (stage 49's deferred check).
    /// </summary>
    /// <remarks>
    /// (Stage 49 of docs/architecture.md. Departures from the guide, and why: the guide's Fire Blast "for bosses" and Wake of
    /// Fire "for crowds" have no form (a profile has one table a phase, with no boss skill of its own), so from 12 the traps
    /// are laid at every fight, a boss's too, and Fire Blast is thrown while they burn; the quests' points Wake of Fire cannot
    /// take yet wait and go to Fire Blast at 31, not at once (CharacterBuild spends in plan order and does not skip a capped
    /// step, as for the Javazon and the Wind Druid); Cloak of Shadows and Mind Blast are in the plan as the guide's, not cast
    /// (a blinding or a stun before a pack is no role yet); the Death Sentries "once corpses exist" are cast only at a monster
    /// her lightning does not hurt, by a corpse beside it (the immunity's AtCorpse, as the Bone Necromancer's Corpse
    /// Explosion), not in every fight: the game's cap of five traps is shared, so a Death Sentry laid among the Lightning
    /// Sentries would take the place of one; the respec spends 42 points (the guide's 10 in Charged Bolt Sentry counts
    /// Nightmare's Radament: 9, then 10 at 39); the cast range of Fire Blast and of the traps is unproven live; no Leaf staff
    /// at 19 nor the guide's Pike from Halbu for the mercenary (no role buys a runeword's base for a level or a mercenary's
    /// weapon); the life and mana a point of Vitality and Energy gives stay GearEvaluator.NeedsOf's (charstats.txt's 1.75
    /// mana is the Assassin's; changing it moves her gear's scores, as the War Cry Barbarian kept his).)
    /// </remarks>
    public static CharacterProfile Trapsin { get; } = new()
    {
        Class = CharacterClass.Assassin,
        Build = "Trap Assassin",
        // Fire Blast thrown from afar, with a clear line (RangedPositioning); her claws only without a castable skill.
        Style = new CombatStyle(CombatKind.Ranged, CastRange: 15, MissileHalfWidth: 0.75, MeleeIsFallback: true),
        // Fire Blast (a bomb that bursts where it hits).
        Skills = new SkillTable([SkillId.FireBlast]),
        Phases =
        [
            // From her first point in Wake of Fire (12): two of its traps laid by the target (their waves of fire roll out at
            // what comes), Fire Blast thrown while they burn (LayTraps).
            new CombatPhase(SkillId.WakeOfFire, new CombatStyle(CombatKind.Trapper, CastRange: 15, MissileHalfWidth: 0.75, MeleeIsFallback: true) { Traps = 2 },
                new SkillTable([SkillId.WakeOfFire, SkillId.FireBlast])),
            // From the respec (Lightning Sentry, 38): five Lightning Sentries at one spot (the game's cap), Charged Bolt
            // Sentries when there is no mana for those; she waits by them while they fight.
            new CombatPhase(SkillId.LightningSentry, new CombatStyle(CombatKind.Trapper, CastRange: 15, MissileHalfWidth: 0.75, MeleeIsFallback: true),
                new SkillTable([SkillId.LightningSentry, SkillId.ChargedBoltSentry])),
        ],
        // Burst of Speed (she runs and strikes faster) from her first point in it, at 6, and after the respec.
        Buffs = [new BuffSpec(SkillId.BurstOfSpeed, StateId.Quickness)],
        Plan = new BuildPlan(
            // Energy to 35 with the points of levels 2 and 3 (Fire Blast's mana); Strength as the gear asks (20 is her start),
            // to 25 with those of 11, to 43 from 22 (the guide's 18 over 22 to 25, the other 2 Vitality) and to 48 from 26
            // (a Broad Sword's, for Spirit); the rest Vitality.
            Stats:
            [
                new StatTarget(StatId.Energy, 35), new StatTarget(StatId.Strength, 20),
                new StatTarget(StatId.Strength, 25) { FromLevel = 11 }, new StatTarget(StatId.Strength, 43) { FromLevel = 22 },
                new StatTarget(StatId.Strength, 48) { FromLevel = 26 },
            ],
            RestOfTheStats: StatId.Vitality,
            // Fire Blast from 2 to 5 (4 points), Claw Mastery with the Den of Evil's point, Burst of Speed at 6 and 7, Fire
            // Blast at 8, Burst of Speed from 9 to 11, Wake of Fire a point a level from 12 to 31 (the quests' points, which
            // it cannot take yet, go on to Fire Blast at 31), then Fire Blast.
            Skills:
            [
                new(SkillId.FireBlast, 4), new(SkillId.ClawMastery, 1), new(SkillId.BurstOfSpeed, 2), new(SkillId.FireBlast, 5),
                new(SkillId.BurstOfSpeed, 5), new(SkillId.WakeOfFire, 20), new(SkillId.FireBlast, 20),
            ])
        {
            // At 38 in Nightmare (Act 4's fire immunes): the Den of Evil's reset.
            Respec = new RespecTrigger(QuestId.Act1DenOfEvil, Stat: null, Above: 0) { AtLevel = 38, OnlyOn = Difficulty.Nightmare },
            AfterRespec = new BuildPlan(
                // Strength 48 at the respec (Spirit's Broad Sword, her gear of before), then as the gear asks; the rest Vitality.
                Stats: [new StatTarget(StatId.Strength, 48)],
                RestOfTheStats: StatId.Vitality,
                // At 38: Lightning Sentry 15 (its most at 38; Fire Blast, Shock Web and Charged Bolt Sentry on the way), Death
                // Sentry 9 (its most), Burst of Speed 3 (Claw Mastery on the way), Cloak of Shadows and Mind Blast 1 (Psychic
                // Hammer on the way), the rest of the 42 into Charged Bolt Sentry (9); then Lightning Sentry, Charged Bolt
                // Sentry, Shock Web and Fire Blast maxed.
                Skills:
                [
                    new(SkillId.LightningSentry, 15), new(SkillId.DeathSentry, 9), new(SkillId.BurstOfSpeed, 3),
                    new(SkillId.CloakOfShadows, 1), new(SkillId.MindBlast, 1), new(SkillId.ChargedBoltSentry, 10),
                    new(SkillId.LightningSentry, 20), new(SkillId.ChargedBoltSentry, 20), new(SkillId.ShockWeb, 20), new(SkillId.FireBlast, 20),
                ])
            {
                // The Strength her gear asks at her stage of the game: the Sorceress's ramps from 50 (a Spirit Monarch's 156
                // at the end).
                StrengthGoal =
                [
                    new StrengthRamp(Difficulty.Nightmare, 50, 90, 38, 65),
                    new StrengthRamp(Difficulty.Hell, 90, 156, 65, 80),
                ],
                GearStrengthCap = 156,
            },
        },
        // A monster her element does not hurt (a fire immune to her Fire Blast and Wake of Fire, a lightning immune to her
        // sentries): a Death Sentry by a corpse beside it (its blasts are the corpses', not lightning), Lower Resist from the
        // wand on her weapon swap (from Nightmare and 30), else left to the mercenary.
        Immunity = new ImmunityFallback(Curses: [SkillId.LowerResist], Mercenary: true) { AtCorpse = SkillId.DeathSentry },
        // The Act 2 Might mercenary (offensive), as today's KindFor gave an Assassin.
        Mercenary = new MercenaryPlan(MercenaryKind.Act2Offensive, MercenaryKind.Act2Offensive, MercenaryKind.Act2Offensive, AreaId.LutGholein),
        // Every attack of hers costs mana: healing in the first two columns, mana in the last two.
        Belt = new BeltLayout(HealingColumns: 2, ManaColumns: 2, RejuvenationColumns: 0),
        UsesMana = true,
        // (GearEvaluator.NeedsOf's numbers for an Assassin: 2 life a point of Vitality, 1.5 mana a point of Energy.)
        LifePerVitality = 2,
        ManaPerEnergy = 1.5,
        // No Teleport: no mana kept for one.
        MobilityManaReserve = [],
        Preview = true,
    };

    /// <summary>
    /// An Abyss Warlock, levelled as the guides have it (section 6.2's row, from Maxroll's Abyss Warlock leveling guide, as
    /// research.json has it, its skills checked against the installed game's skills.txt): Miasma Bolt from 2 to 11 (the Den
    /// of Evil's point too), Miasma Chains from 12 to 15, Sigil: Lethargy with Radament's point, Levitate, Echoing Strike and
    /// Blade Warp at 16, 17 and 18, Miasma Chains again from 19 (Izual's two too), Enhanced Entropy at 24, Miasma Chains to
    /// 20, Abyss from 30; at 40 in Nightmare the Den of Evil's reset into Miasma Chains 20, Abyss 10, a point in each demon
    /// and sigil, then Abyss and Miasma Bolt maxed. Miasma Bolt thrown from afar, Miasma Chains from its first point, Abyss
    /// from its; Blade Warp her blink from 18 (<see cref="Movement.BladeWarpMobility"/>); after the respec her best demon kept
    /// up beside her (the Defiler, else the Tainted, else the Goatman); a magic immune left to the mercenary.
    /// [Preview] until a live run proves it (stage 50's deferred check).
    /// </summary>
    /// <remarks>
    /// (Stage 50 of docs/architecture.md. Departures from the guide, and why: the guide's Miasma Bolt "for bosses" has no
    /// form (one table a phase, no boss skill), so the strongest she has the points for is cast at every monster, a boss's
    /// too, Abyss once it has 4 points (the table's rule), Miasma Chains before; Abyss has a cooldown (skills.txt's 30
    /// frames), so it is cast once, not in a burst, and Miasma Chains or Miasma Bolt meanwhile (SkillTableAttack's
    /// cooldowns); the respec is asked at 40 in Nightmare, not "after all Nightmare quests" (the trigger has no quest of its
    /// own; 40 is where the guide's Nightmare ends); the demons share one place (skills.txt's pettype "demon", petmax 1 with
    /// Demonic Mastery's one point), so one is kept up, the best she has points in (SummonSpec.OrElse), not three; the
    /// guide's Consume of the Defiler before a boss, the sigils (Lethargy for control, Death under a pack at Baal) and Bind
    /// Demon are in the plan but not cast (no role consumes a summon, casts a sigil or binds a monster yet); Echoing Strike
    /// and Levitate are points on the way to Blade Warp, not cast; Blade Warp crosses no hidden wall here (unproven), so the
    /// moat and the hidden walls are Teleport's; the cast ranges are a Fire Ball's 20 (Miasma Bolt flies 50 frames at 20 as
    /// a Fire Ball does; the chains seek monsters round the target; Abyss is cast at a spot), unproven live; no Staff of
    /// Teleportation from Ormus at 20 to 23 (no role buys a weapon for a skill); the Strength after the respec is the guide's
    /// 48 and her gear's, with no ramp to a Monarch's (her off-hand is a grimoire, not a shield); the life and mana a point of
    /// Vitality and Energy gives stay GearEvaluator.NeedsOf's (the guides' 3 life and 2 mana would move her gear's scores,
    /// as the Assassin kept hers).)
    /// </remarks>
    public static CharacterProfile AbyssWarlock { get; } = new()
    {
        Class = CharacterClass.Warlock,
        Build = "Abyss Warlock",
        // Miasma Bolt thrown from afar, with a clear line (RangedPositioning); her dagger only without a castable skill.
        Style = new CombatStyle(CombatKind.Ranged, CastRange: 20, MissileHalfWidth: 0.75, MeleeIsFallback: true),
        // Miasma Bolt (a bolt of magic that leaves a cloud where it hits).
        Skills = new SkillTable([SkillId.MiasmaBolt]),
        Phases =
        [
            // From her first point in Miasma Chains (12): bolts that leap from monster to monster, Miasma Bolt behind them
            // (the cheapest for a weak monster).
            new CombatPhase(SkillId.MiasmaChains, new CombatStyle(CombatKind.Ranged, CastRange: 20, MissileHalfWidth: 0.75, MeleeIsFallback: true),
                new SkillTable([SkillId.MiasmaChains, SkillId.MiasmaBolt])),
            // From her first point in Abyss (30): a rift at the target that pulls the pack in and bursts, once it has its
            // points; Miasma Chains and Miasma Bolt while it cools down.
            new CombatPhase(SkillId.Abyss, new CombatStyle(CombatKind.Ranged, CastRange: 20, MissileHalfWidth: 0.75, MeleeIsFallback: true),
                new SkillTable([SkillId.Abyss, SkillId.MiasmaChains, SkillId.MiasmaBolt])),
        ],
        // Her best demon (the Defiler, else the Tainted, else the Goatman: they share one place) kept beside her, from the
        // respec's points.
        Summons =
        [
            new SummonSpec(SkillId.SummonDefiler)
            {
                OrElse = [SkillId.SummonTainted, SkillId.SummonGoatman],
                Units = [MonsterId.WarlockDefiler, MonsterId.WarlockTainted, MonsterId.WarlockGoatman],
            },
        ],
        Plan = new BuildPlan(
            // Dexterity to 25 with the points of 6, Strength to 25 with those of 7 and 8 and to 48 from 19 (19 to 21, Lam
            // Esen's five, 3 of 22's); the rest Vitality (2 to 5, 9 to 18, from 22).
            Stats:
            [
                new StatTarget(StatId.Strength, 15), new StatTarget(StatId.Dexterity, 25) { FromLevel = 6 },
                new StatTarget(StatId.Strength, 25) { FromLevel = 7 }, new StatTarget(StatId.Strength, 48) { FromLevel = 19 },
            ],
            RestOfTheStats: StatId.Vitality,
            // Miasma Bolt from 2 to 11 (the Den of Evil's point with it), Miasma Chains from 12 to 15, Sigil: Lethargy with
            // Radament's point, Levitate at 16, Echoing Strike at 17, Blade Warp at 18, Miasma Chains to 11 (19 to 23 and
            // Izual's two), Enhanced Entropy at 24, Miasma Chains to 17 (25 to 29 and Nightmare's Den of Evil), Abyss at 30,
            // Miasma Chains to 20, then Abyss (Nightmare's Radament and Izual too).
            Skills:
            [
                new(SkillId.MiasmaBolt, 11), new(SkillId.MiasmaChains, 4), new(SkillId.SigilLethargy, 1), new(SkillId.Levitate, 1),
                new(SkillId.EchoingStrike, 1), new(SkillId.BladeWarp, 1), new(SkillId.MiasmaChains, 11), new(SkillId.EnhancedEntropy, 1),
                new(SkillId.MiasmaChains, 17), new(SkillId.Abyss, 1), new(SkillId.MiasmaChains, 20), new(SkillId.Abyss, 20),
            ])
        {
            // At 40 in Nightmare (the guide's "after all Nightmare quests, not earlier"): the Den of Evil's reset.
            Respec = new RespecTrigger(QuestId.Act1DenOfEvil, Stat: null, Above: 0) { AtLevel = 40, OnlyOn = Difficulty.Nightmare },
            AfterRespec = new BuildPlan(
                // Strength 48 and Dexterity 35 (the guide's, without gear), then as the gear asks; the rest Vitality.
                Stats: [new StatTarget(StatId.Strength, 48), new StatTarget(StatId.Dexterity, 35)],
                RestOfTheStats: StatId.Vitality,
                // At 40: Miasma Bolt 3, Miasma Chains 20, Enhanced Entropy 2, Abyss 10 (its most at 40 is 11), Levitate, Echoing
                // Strike and Blade Warp 1, a point in each demon (Summon Goatman, Demonic Mastery, Summon Tainted, Summon
                // Defiler, Blood Oath, Consume) and each sigil (Lethargy, Rancor, Death): the 47 points. Then Abyss (41 to 48,
                // Hell's Den of Evil and Radament), Miasma Bolt (49 to 62, Hell's Izual), Sigil: Death to 8 (63 to 69),
                // Enhanced Entropy to 8 (70 to 75), then both maxed.
                Skills:
                [
                    new(SkillId.MiasmaBolt, 3), new(SkillId.MiasmaChains, 20), new(SkillId.EnhancedEntropy, 2), new(SkillId.Abyss, 10),
                    new(SkillId.Levitate, 1), new(SkillId.EchoingStrike, 1), new(SkillId.BladeWarp, 1),
                    new(SkillId.SummonGoatman, 1), new(SkillId.DemonicMastery, 1), new(SkillId.SummonTainted, 1), new(SkillId.SummonDefiler, 1),
                    new(SkillId.BloodOath, 1), new(SkillId.Consume, 1),
                    new(SkillId.SigilLethargy, 1), new(SkillId.SigilRancor, 1), new(SkillId.SigilDeath, 1),
                    new(SkillId.Abyss, 20), new(SkillId.MiasmaBolt, 20), new(SkillId.SigilDeath, 8), new(SkillId.EnhancedEntropy, 8),
                    new(SkillId.SigilDeath, 20), new(SkillId.EnhancedEntropy, 20),
                ]),
        },
        // A magic immune (every attack of hers is magic): left to the mercenary (the guide's "skip magic immunes").
        Immunity = new ImmunityFallback(Mercenary: true),
        // The Act 2 Might mercenary (offensive), as today's KindFor gave a Warlock and the guide's.
        Mercenary = new MercenaryPlan(MercenaryKind.Act2Offensive, MercenaryKind.Act2Offensive, MercenaryKind.Act2Offensive, AreaId.LutGholein),
        // A caster: healing in the first two columns, mana in the last two.
        Belt = new BeltLayout(HealingColumns: 2, ManaColumns: 2, RejuvenationColumns: 0),
        UsesMana = true,
        // (GearEvaluator.NeedsOf's numbers for a Warlock: 2 life a point of Vitality, 1.5 mana a point of Energy.)
        LifePerVitality = 2,
        ManaPerEnergy = 1.5,
        // A Blade Warp leaves the mana for one Miasma Chains and one Miasma Bolt (those she has), as a Teleport leaves the
        // Sorceress's.
        MobilityManaReserve = [SkillId.MiasmaChains, SkillId.MiasmaBolt],
        Preview = true,
    };

    /// <summary>
    /// What a class with no profile of its own plays with: no attack table (the right skill), no build (its points left
    /// unspent), today's mercenary, belt and caster flag for the class.
    /// </summary>
    public static CharacterProfile Generic(CharacterClass characterClass)
    {
        // (The caster predicate of Shop.cs, ProfileRestockPlan.UsesMana, GearEvaluator.NeedsOf and DefaultSurvivalPolicy:
        // the one copy left since stage 42, which made those read the profile; the mercenary of MercenaryService.KindFor,
        // which reads the profile's MercenaryPlan since then.)
        var caster = characterClass is CharacterClass.Sorceress or CharacterClass.Necromancer or CharacterClass.Warlock;
        var mercenary = characterClass is CharacterClass.Sorceress or CharacterClass.Necromancer
            ? MercenaryKind.Act2Defensive
            : MercenaryKind.Act2Offensive;
        return new CharacterProfile
        {
            Class = characterClass,
            Build = $"{characterClass} (no build of its own)",
            Style = new CombatStyle(CombatKind.Ranged, CastRange: 20, MissileHalfWidth: 0.75, MeleeIsFallback: true),
            Skills = SkillTable.None,
            Plan = null,
            Mercenary = new MercenaryPlan(mercenary, mercenary, mercenary, AreaId.LutGholein),
            Belt = caster ? new BeltLayout(2, 2, 0) : new BeltLayout(3, 1, 0),
            UsesMana = caster,
            // (GearEvaluator.NeedsOf's class tables, stage 42: Barbarian, Paladin and Druid 3 life a point of Vitality,
            // the others 2; Sorceress, Necromancer and Druid 2 mana a point of Energy, the others 1.5.)
            LifePerVitality = characterClass is CharacterClass.Barbarian or CharacterClass.Paladin or CharacterClass.Druid ? 3 : 2,
            ManaPerEnergy = characterClass is CharacterClass.Sorceress or CharacterClass.Necromancer or CharacterClass.Druid ? 2 : 1.5,
            // (Bot.CanCast keeps the Fire Ball and Meteor mana after a Teleport whatever the class.)
            MobilityManaReserve = [SkillId.FireBall, SkillId.Meteor],
            // (HazardService left a sorceress's own fire out whatever her build.)
            OwnGroundFire = characterClass == CharacterClass.Sorceress ? SorceressGroundFire : [],
        };
    }

    /// <summary>
    /// Section 6.1's GenericProfile: what a class nobody knows plays with (one a future patch adds, read as a class value
    /// the library has no name for). No table: the right skill, else a swing; melee at a reach of 3; stats to Strength
    /// for the gear and the rest to Vitality; walking only (no skill kept for a Teleport); an Act 2 Might (offensive)
    /// mercenary; three columns of healing and one of mana.
    /// </summary>
    /// <remarks>
    /// (Stage 43 of docs/architecture.md. The classes the library names never play it: they kept <see cref="Generic"/>,
    /// the old answers per class, until their own profiles came at stages 44 to 50, <see cref="Builtin"/>.)
    /// </remarks>
    public static CharacterProfile GenericProfile(CharacterClass characterClass) => new()
    {
        Class = characterClass,
        Build = $"{characterClass} (generic)",
        Style = new CombatStyle(CombatKind.Melee, CastRange: 3, MissileHalfWidth: 0) { AttackRange = 3 },
        Skills = SkillTable.None,
        // No targets: Strength only as the worn gear asks (BuildPlan.StrengthGoal empty), the rest Vitality; no skill plan.
        Plan = new BuildPlan(Stats: [], RestOfTheStats: StatId.Vitality, Skills: []),
        Mercenary = new MercenaryPlan(MercenaryKind.Act2Offensive, MercenaryKind.Act2Offensive, MercenaryKind.Act2Offensive, AreaId.LutGholein),
        Belt = new BeltLayout(HealingColumns: 3, ManaColumns: 1, RejuvenationColumns: 0),
        UsesMana = false,
        LifePerVitality = 2,
        ManaPerEnergy = 1.5,
        MobilityManaReserve = [],
    };

    /// <summary>The built-in profile of each class that has one.</summary>
    public static IReadOnlyDictionary<CharacterClass, CharacterProfile> Builtin { get; } =
        new Dictionary<CharacterClass, CharacterProfile>
        {
            [CharacterClass.Sorceress] = FireSorceress,
            // (Stage 44.)
            [CharacterClass.Paladin] = Hammerdin,
            // (Stage 45.)
            [CharacterClass.Necromancer] = BoneNecro,
            // (Stage 46.)
            [CharacterClass.Barbarian] = WarCryBarb,
            // (Stage 47.)
            [CharacterClass.Amazon] = Javazon,
            // (Stage 48.)
            [CharacterClass.Druid] = WindDruid,
            // (Stage 49.)
            [CharacterClass.Assassin] = Trapsin,
            // (Stage 50.)
            [CharacterClass.Warlock] = AbyssWarlock,
        }.ToFrozenDictionary();
}
