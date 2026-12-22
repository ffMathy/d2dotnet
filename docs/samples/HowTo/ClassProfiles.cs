using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Town;
using D2Dotnet.Extensions.DependencyInjection;
using D2Dotnet.Game;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Docs.Samples.HowTo;

internal static class ClassProfiles
{
    #region Profile
    /// <summary>A Blizzard Sorceress: the skills, strongest first; the points, in order; what the character keeps up and carries.</summary>
    public static CharacterProfile BlizzardSorceress { get; } = new()
    {
        Class = CharacterClass.Sorceress,
        Build = "Blizzard Sorceress",
        Style = new CombatStyle(CombatKind.Ranged, CastRange: 20, MissileHalfWidth: 0.75, MeleeIsFallback: true),
        Skills = new SkillTable([SkillId.Blizzard, SkillId.GlacialSpike, SkillId.IceBlast, SkillId.IceBolt]),
        Plan = new BuildPlan(
            Stats: [new StatTarget(StatId.Strength, 35)],
            RestOfTheStats: StatId.Vitality,
            Skills:
            [
                new(SkillId.IceBolt, 1), new(SkillId.FrozenArmor, 1), new(SkillId.Warmth, 1),
                new(SkillId.IceBlast, 8), new(SkillId.Teleport, 1),
                new(SkillId.Blizzard, 20), new(SkillId.GlacialSpike, 20), new(SkillId.IceBlast, 20),
            ]),
        Mercenary = new MercenaryPlan(MercenaryKind.Act2Defensive, MercenaryKind.Act2Defensive, MercenaryKind.Act2Defensive, AreaId.LutGholein),
        Belt = new BeltLayout(HealingColumns: 2, ManaColumns: 2, RejuvenationColumns: 0),
        UsesMana = true,
        Buffs = [new BuffSpec(SkillId.FrozenArmor, StateId.FrozenArmor)],
        MobilityManaReserve = [SkillId.Blizzard],
        Immunity = new ImmunityFallback(Mercenary: true),
        // The runewords the guides give the build: made and worn before others the scoring alone likes as much.
        GuideRunewords = ["Stealth", "Lore", "Spirit", "Ancients' Pledge"],
    };
    #endregion

    #region Register
    public static IServiceCollection AddMyProfiles(this IServiceCollection services) => services
        .AddCharacterProfiles()                         // the built-in ones, one a class
        .AddCharacterProfile(BlizzardSorceress);        // the last one registered for a class is the one played
    #endregion

    #region Variation
    // A built-in build with one thing changed.
    public static CharacterProfile CarefulHammerdin { get; } = Profiles.Hammerdin with
    {
        Build = "Careful Hammerdin",
        Belt = new BeltLayout(HealingColumns: 3, ManaColumns: 1, RejuvenationColumns: 0) { SpareHealing = 10 },
    };
    #endregion
}
