using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Survival;

/// <summary><see cref="PotionEffects"/> and <see cref="PotionsAtWork"/>: what a potion gives, and what several do together.</summary>
public sealed class PotionEffectsTests
{
    private static readonly ItemId[] Potions =
    [
        ItemId.MinorHealingPotion, ItemId.LightHealingPotion, ItemId.HealingPotion, ItemId.GreaterHealingPotion, ItemId.SuperHealingPotion,
        ItemId.MinorManaPotion, ItemId.LightManaPotion, ItemId.ManaPotion, ItemId.GreaterManaPotion, ItemId.SuperManaPotion,
        ItemId.RejuvenationPotion, ItemId.FullRejuvenationPotion,
    ];

    [GoldenFact]
    public void The_built_in_numbers_are_the_game_s_tables()
    {
        var tables = new PotionEffects(GoldenGame.Install!.Data);
        foreach (var potion in Potions)
        {
            Assert.Equal(tables.KindOf(potion), PotionEffects.BuiltIn.KindOf(potion));
            foreach (var @class in new[] { CharacterClass.Amazon, CharacterClass.Sorceress, CharacterClass.Necromancer, CharacterClass.Paladin,
                         CharacterClass.Barbarian, CharacterClass.Druid, CharacterClass.Assassin, CharacterClass.Warlock })
                Assert.Equal(tables.Of(potion, @class), PotionEffects.BuiltIn.Of(potion, @class));
        }
    }

    [Fact]
    public void What_a_potion_gives_depends_on_the_class()
    {
        var of = PotionEffects.BuiltIn;
        Assert.Equal(new PotionEffect(180, 7.68, 0), of.Of(ItemId.GreaterHealingPotion, CharacterClass.Sorceress));
        Assert.Equal(360, of.Of(ItemId.GreaterHealingPotion, CharacterClass.Barbarian)!.Value.Amount);
        Assert.Equal(300, of.Of(ItemId.GreaterManaPotion, CharacterClass.Sorceress)!.Value.Amount);
        Assert.Equal(new PotionEffect(0, 0, 35), of.Of(ItemId.RejuvenationPotion, CharacterClass.Sorceress));
        Assert.Null(of.Of(ItemId.AntidotePotion, CharacterClass.Sorceress));
        Assert.Equal(2 * 320 / 10.24, of.FastestFor(PotionType.Healing, CharacterClass.Sorceress), 6);
    }

    [Fact]
    public void Another_of_the_same_heals_longer_a_stronger_one_faster_and_a_weaker_one_slower()
    {
        PotionEffect Of(ItemId id) => PotionEffects.BuiltIn.Of(id, CharacterClass.Sorceress)!.Value;
        var one = default(PotionsAtWork).With(Of(ItemId.GreaterHealingPotion));
        Assert.Equal(23.4, one.Rate, 1);
        var two = one.With(Of(ItemId.GreaterHealingPotion));
        Assert.Equal(one.Rate, two.Rate, 6);
        Assert.Equal(2 * one.Seconds, two.Seconds, 6);
        Assert.True(one.With(Of(ItemId.SuperHealingPotion)).Rate > one.Rate);
        Assert.True(one.With(Of(ItemId.MinorHealingPotion)).Rate < one.Rate);
        Assert.Equal(one.Amount, one.In(3) + one.After(3).Amount, 6);
        Assert.Equal(default, one.After(8));
        Assert.Equal(one.Amount, one.In(60));
    }
}
