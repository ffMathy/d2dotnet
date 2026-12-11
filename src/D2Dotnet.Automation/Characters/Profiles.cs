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
        new Dictionary<CharacterClass, CharacterProfile> { [CharacterClass.Sorceress] = FireSorceress }.ToFrozenDictionary();
}
