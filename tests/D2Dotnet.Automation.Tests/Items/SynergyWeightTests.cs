using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>
/// A skill maxed for its synergy is weighed as one: the game counts the points spent in it (skills.txt:
/// <c>skill('Fire Bolt'.blvl)</c>), so its levels from items add nothing to the attacks the character casts.
/// </summary>
public sealed class SynergyWeightTests
{
    private static GameDatabase Data => GoldenGame.Install!.Data;

    [GoldenFact]
    public void The_tables_name_the_skills_that_feed_an_attack()
    {
        Assert.Equal([SkillId.FireBolt, SkillId.Meteor], Data.SkillTraits.Find(SkillId.FireBall)!.Synergies);
        Assert.Equal([SkillId.Vigor, SkillId.BlessedAim], Data.SkillTraits.Find(SkillId.BlessedHammer)!.Synergies);
        Assert.Empty(Data.SkillTraits.Find(SkillId.Teleport)!.Synergies);
    }

    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress, new[] { SkillId.FireBall, SkillId.Meteor }, new[] { SkillId.FireBolt })]
    [InlineData(CharacterClass.Amazon, new[] { SkillId.LightningFury }, new[] { SkillId.ChargedStrike, SkillId.LightningBolt, SkillId.PowerStrike })]
    [InlineData(CharacterClass.Assassin, new[] { SkillId.LightningSentry }, new[] { SkillId.ChargedBoltSentry, SkillId.ShockWeb })]
    [InlineData(CharacterClass.Barbarian, new[] { SkillId.WarCry }, new[] { SkillId.BattleCry, SkillId.Taunt, SkillId.Howl })]
    [InlineData(CharacterClass.Druid, new[] { SkillId.Tornado }, new[] { SkillId.Twister })]
    [InlineData(CharacterClass.Necromancer, new[] { SkillId.BoneSpear }, new[] { SkillId.Teeth, SkillId.BoneWall, SkillId.BonePrison })]
    [InlineData(CharacterClass.Paladin, new[] { SkillId.BlessedHammer }, new[] { SkillId.Vigor, SkillId.BlessedAim })]
    [InlineData(CharacterClass.Warlock, new[] { SkillId.Abyss, SkillId.MiasmaChains }, new[] { SkillId.MiasmaBolt })]
    public void Each_build_s_attacks_weigh_most_and_what_only_feeds_them_least(CharacterClass characterClass, SkillId[] attacks, SkillId[] feeds)
    {
        var needs = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default).NeedsOf(characterClass);
        // (A level of one, the damage it adds: 1.5% of it at least, a main attack among several the least.)
        Assert.All(attacks, s => Assert.True(needs.Skills[s] > 8, $"{s}: {needs.Skills[s]:F1}"));
        Assert.All(feeds, s => Assert.Equal(1, needs.Skills[s]));
    }

    [GoldenFact]
    public void A_mastery_weighs_the_damage_it_adds_and_an_aura_and_a_buff_half_an_attack()
    {
        var gear = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default);
        // (Fire Mastery at 20, 163%: 7 more a level, 2.6% of their damage, at 600 life 15 points.)
        Assert.InRange(gear.NeedsOf(CharacterClass.Sorceress).Skills[SkillId.FireMastery], 13, 18);
        var paladin = gear.NeedsOf(CharacterClass.Paladin).Skills;
        Assert.Equal(paladin[SkillId.BlessedHammer] / 2, paladin[SkillId.Concentration], 6);
        var druid = gear.NeedsOf(CharacterClass.Druid).Skills;
        Assert.Equal(druid[SkillId.Tornado] / 2, druid[SkillId.Hurricane], 6);
    }

    /// <summary>The staff the character wore on 14 December (Leaf, score 240 of which 72 for Fire Bolt) against a Spirit.</summary>
    [GoldenFact]
    public void A_Spirit_is_clearly_better_than_their_Leaf()
    {
        var gear = GearEvaluator.FromProfiles(Data, new CharacterProfileProvider([Profiles.FireSorceress]));
        gear.Difficulty = Difficulty.Nightmare;
        var leaf = Made("Leaf", "cst", GemSlot.Weapon);
        var spirit = Made("Spirit", "bsd", GemSlot.Weapon);
        var character = new MainPlayer
        {
            Class = CharacterClass.Sorceress, Stats = new StatList([new Stat(StatId.Level, 59)]),
            BaseStats = new StatList([new Stat(StatId.Level, 59), new Stat(StatId.Strength, 55), new Stat(StatId.Dexterity, 25)]),
        };
        // (Leaf is one of the runewords their guides name: 40 more since 2026-12-16, GearEvaluator.GuidePick.)
        Assert.InRange(gear.Score(leaf, CharacterClass.Sorceress)!.Value, 240, 300);
        // (Its 30% faster casts reach the step at 20, its 55% recovery the one at 42: what is past a step is worth nothing.)
        Assert.True(gear.Gain(spirit, character, [leaf with { Location = ItemLocation.Equipped, Position = new Point(4, 0) }]) > 60);
    }

    private static Item Made(string runeword, string code, GemSlot slot) => Data.RunewordCatalog.Simulate(
        Data.Runewords.First(r => r.Name == runeword), RunewordPlanner.Planned(Data.FindItem(code)!, 2), slot);
}
