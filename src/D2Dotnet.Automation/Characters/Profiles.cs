using System.Collections.Frozen;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Characters;

// Stage 40 of the architecture's migration (.claude/rules/class-profiles.md): FireSorceress is today's build, its tables copied from where they were:
// the attack skills from SkillTableAttack's AttackSkills (was Combat.cs's), the build from the SampleBot's
// CharacterBuild.ByClass[Sorceress] with SorceressStrength, the respec from RespecQuest.IsDone, the mercenary from
// MercenaryService.KindFor, the belt from ProfileRestockPlan.BeltLayout, the caster flag from the three copies of the
// caster predicate, the mana kept after a Teleport from Bot.CanCast, their own fire on the ground from HazardService's OwnFire (stage 41),
// the life and mana a point of Vitality and Energy gives from GearEvaluator.NeedsOf (stage 42). SorceressProfileTests hold them equal. The comments
// moved with the tables.
//
// Generic is what every other class played with then, per class, so that a profile asked for any class gave the old
// answers (since stage 50 every class has its own, Builtin, and Generic is only the fallback for one without): no attack table (the right skill), no build (points left unspent), the mercenary of KindFor, the belt and
// caster flag of the caster predicate. (The section's GenericProfile, melee at range 3 and stats to Strength then
// Vitality, would have changed how those classes play: it is below since stage 43, for a class the library has no name for.)

/// <summary>The built-in profiles.</summary>
public static partial class Profiles
{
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
            // (HazardService left a sorceress's own fire out whatever their build.)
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
    /// (Stage 43 of the architecture's migration. The classes the library names never play it: they kept <see cref="Generic"/>,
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
    public static IReadOnlyDictionary<CharacterClass, CharacterProfile> Builtin => ByClass.All;

    // (Each class's profile is in a file of its own, Profiles/<class>.cs; the order in which the statics of several files are
    // set is not given, so the table of them all is a class of its own, set once they are.)
    private static class ByClass
    {
        internal static readonly IReadOnlyDictionary<CharacterClass, CharacterProfile> All = new Dictionary<CharacterClass, CharacterProfile>
        {
            [CharacterClass.Sorceress] = BlizzardSorceress,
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
}
