using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// Stage 12 of docs/architecture.md: <see cref="SkillTraits"/>, read from the installed game's skills.txt and
/// missiles.txt, says of the Sorceress's attack skills what <c>ClassCombat</c>'s hand tables say (the library's SkillTableAttack since stage 36) (<c>Elements</c>,
/// <c>PassOver</c>, <c>AreaSkills</c>, over <c>AttackSkills</c>), and ties the ground fire the bot takes for her own
/// (<c>Bot.OwnFire</c>) to her skills. The tables are read from the SampleBot itself, so a change to either shows here.
/// </summary>
public sealed class SkillTraitsTests
{
    private static SkillTraits Traits => GoldenGame.Install!.Data.SkillTraits;

    private static IReadOnlyList<SkillId> SorceressAttacks =>
        TestBot.Field<Dictionary<CharacterClass, SkillId[]>>(typeof(D2Dotnet.Automation.Combat.SkillTableAttack), "AttackSkills")[CharacterClass.Sorceress];

    [GoldenFact]
    public void Elements_AreCombatsElements()
    {
        var elements = TestBot.Field<Dictionary<SkillId, StatId>>(typeof(D2Dotnet.Automation.Combat.SkillTableAttack), "Elements");
        foreach (var skill in SorceressAttacks.Concat(elements.Keys).Distinct())
        {
            var expected = elements.TryGetValue(skill, out var stat) ? stat : (StatId?)null;
            Assert.True(expected == Traits.Find(skill)?.Resistance, $"{skill}: Combat's element {expected?.ToString() ?? "none"}, SkillTraits' {Traits.Find(skill)?.Resistance?.ToString() ?? "none"}.");
        }
    }

    [GoldenFact]
    public void Pierces_IsCombatsPassOver()
    {
        var passOver = TestBot.Field<HashSet<SkillId>>(typeof(D2Dotnet.Automation.Combat.SkillTableAttack), "PassOver");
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
        var area = TestBot.Field<HashSet<SkillId>>(typeof(D2Dotnet.Automation.Combat.SkillTableAttack), "AreaSkills");
        foreach (var skill in SorceressAttacks.Concat(area).Distinct())
        {
            var trait = Traits.Find(skill);
            Assert.True(area.Contains(skill) == trait?.Area,
                $"{skill}: Combat's AreaSkills {area.Contains(skill)}, SkillTraits' Area {trait?.Area} (missiles {string.Join(", ", trait?.Missiles ?? [])}).");
        }
    }

    [GoldenFact]
    public void HerOwnGroundFire_IsMadeByHerSkills()
    {
        var data = GoldenGame.Install!.Data;
        // (Stage 34 moved Bot.OwnFire to the library's HazardService, a frozen set.)
        var ownFire = TestBot.Field<IEnumerable<string>>(typeof(D2Dotnet.Automation.Combat.HazardService), "OwnFire");
        foreach (var missile in ownFire)
        {
            var owners = Traits.OwnersOf(missile);
            Assert.True(owners.Any(s => data.Skills.Find(s)?.CharacterClass == "sor"),
                $"{missile}: made by {(owners.Count == 0 ? "no skill" : string.Join(", ", owners))}, none of them the Sorceress's.");
        }
    }
}
