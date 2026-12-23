using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// Stage 12 of the architecture's migration: <see cref="SkillTraits"/>, read from the installed game's skills.txt and
/// missiles.txt, says of the Sorceress's attack skills what <c>ClassCombat</c>'s hand tables say (the library's SkillTableAttack since stage 36) (<c>Elements</c>,
/// <c>PassOver</c>, <c>AreaSkills</c>, over <c>AttackSkills</c>), and ties the ground fire the bot takes for their own
/// (<c>Bot.OwnFire</c>, the profile's <c>OwnGroundFire</c> since stage 41) to their skills. The tables are read from the SampleBot itself, so a change to either shows here.
/// </summary>
public sealed class SkillTraitsTests
{
    private static SkillTraits Traits => GoldenGame.Install!.Data.SkillTraits;

    // (Stage 40: the attack table is the profile's.)
    private static IReadOnlyList<SkillId> SorceressAttacks => D2Dotnet.Automation.Characters.Profiles.FireSorceress.Skills.Attacks;

    [GoldenFact]
    public void Elements_AreCombatsElements()
    {
        var elements = Privates.Field<IReadOnlyDictionary<SkillId, StatId>>(typeof(D2Dotnet.Automation.Combat.SkillTableAttack), "Elements");
        foreach (var skill in SorceressAttacks.Concat(elements.Keys).Distinct())
        {
            var expected = elements.TryGetValue(skill, out var stat) ? stat : (StatId?)null;
            Assert.True(expected == Traits.Find(skill)?.Resistance, $"{skill}: Combat's element {expected?.ToString() ?? "none"}, SkillTraits' {Traits.Find(skill)?.Resistance?.ToString() ?? "none"}.");
        }
    }

    // (A new Necromancer cast their wand's Raise Skeleton at Zombies, run3890, 23 December 2026.)
    [GoldenFact]
    public void Attacks_IsWhatHurtsAMonsterItIsCastAt()
    {
        SkillId[] none = [SkillId.RaiseSkeleton, SkillId.ClayGolem, SkillId.AmplifyDamage, SkillId.IronMaiden, SkillId.BoneArmor, SkillId.CorpseExplosion,
            SkillId.Enchant, SkillId.HolyFire, SkillId.Teleport, SkillId.CloakOfShadows, SkillId.Unsummon];
        SkillId[] attacks = [SkillId.Teeth, SkillId.BoneSpear, SkillId.FireBolt, SkillId.Meteor, SkillId.MagicArrow, SkillId.Zeal, SkillId.Bash, SkillId.Firestorm, SkillId.MiasmaBolt, SkillId.BlessedHammer];
        Assert.All(none, s => Assert.False(Traits.Find(s)?.Attacks, $"{s}"));
        Assert.All(attacks, s => Assert.True(Traits.Find(s)?.Attacks, $"{s}"));
    }

    [GoldenFact]
    public void Pierces_IsCombatsPassOver()
    {
        var passOver = Privates.Field<IReadOnlySet<SkillId>>(typeof(D2Dotnet.Automation.Combat.SkillTableAttack), "PassOver");
        foreach (var skill in SorceressAttacks.Concat(passOver).Distinct())
        {
            var trait = Traits.Find(skill);
            Assert.True(passOver.Contains(skill) == trait?.Pierces,
                $"{skill}: Combat's PassOver {passOver.Contains(skill)}, SkillTraits' Pierces {trait?.Pierces} (missiles {string.Join(", ", trait?.Missiles ?? [])}).");
        }
    }

    [GoldenFact]
    public void Area_IsCombatsAreaSkills()
    {
        var area = Privates.Field<IReadOnlySet<SkillId>>(typeof(D2Dotnet.Automation.Combat.SkillTableAttack), "AreaSkills");
        foreach (var skill in SorceressAttacks.Concat(area).Distinct())
        {
            var trait = Traits.Find(skill);
            Assert.True(area.Contains(skill) == trait?.Area,
                $"{skill}: Combat's AreaSkills {area.Contains(skill)}, SkillTraits' Area {trait?.Area} (missiles {string.Join(", ", trait?.Missiles ?? [])}).");
        }
    }

    [GoldenFact]
    public void OwnOwnGroundFire_IsMadeByOwnSkills()
    {
        var data = GoldenGame.Install!.Data;
        // (Stage 34 moved Bot.OwnFire to the library's HazardService, a frozen set; stage 41 to the profile.)
        var ownFire = D2Dotnet.Automation.Characters.Profiles.FireSorceress.OwnGroundFire;
        foreach (var missile in ownFire)
        {
            var owners = Traits.OwnersOf(missile);
            Assert.True(owners.Any(s => data.Skills.Find(s)?.CharacterClass == "sor"),
                $"{missile}: made by {(owners.Count == 0 ? "no skill" : string.Join(", ", owners))}, none of them the Sorceress's.");
        }
    }
}
