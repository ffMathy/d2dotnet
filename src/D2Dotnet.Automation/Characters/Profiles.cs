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
// Generic is what every other class plays with today, per class, so that a profile asked for any class gives the old
// answers: no attack table (the right skill), no build (points left unspent), the mercenary of KindFor, the belt and
// caster flag of the caster predicate. (The section's GenericProfile, melee at range 3 and stats to Strength then
// Vitality, would change how those classes play: it comes in its own behaviour: commit with the first such class.)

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
        // Strength follows the gear (see the SampleBot's CharacterBuild.StrengthFor); no Energy (mana from gear, Warmth,
        // potions). Skills: one point each in Warmth, Frozen Armor, Teleport (Telekinesis before it) and Static Field (a
        // quarter of a boss's life a cast); then Fire Ball, Meteor and Fire Bolt to 20 (Fire Ball gains 14% fire damage
        // per level of Fire Bolt and of Meteor: more than Fire Mastery's), Fire Mastery last. The skills each needs first
        // (Inferno, Blaze, Fire Wall for Meteor; Charged Bolt for Static Field) get their point on the way.
        Plan = new BuildPlan(
            Stats: [new StatTarget(StatId.Strength, 35)],
            RestOfTheStats: StatId.Vitality,
            Skills:
            [
                new(SkillId.FireBolt, 4), new(SkillId.Warmth, 1), new(SkillId.FrozenArmor, 1), new(SkillId.FireBolt, 7),
                new(SkillId.FireBall, 1), new(SkillId.FireBall, 8),
                new(SkillId.Teleport, 1), new(SkillId.StaticField, 1), new(SkillId.Meteor, 1), new(SkillId.FireMastery, 1),
                new(SkillId.FireBall, 20), new(SkillId.Meteor, 20), new(SkillId.FireBolt, 20), new(SkillId.FireMastery, 20),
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
    /// (Stage 43 of docs/architecture.md. The eight classes of today keep <see cref="Generic"/>, the old answers per
    /// class, until their own profile comes (stages 44 to 50): giving them this one would change how they play, which
    /// those stages prove live.)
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
        }.ToFrozenDictionary();
}
