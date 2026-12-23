using D2Dotnet.Automation.Town;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Town;

/// <summary>What a town visit needs of their gold: the potions priced by the table, the strongest the difficulty's shops sell.</summary>
public sealed class UpkeepTests
{
    private static int Cost(ItemId id) => id switch
    {
        ItemId.SuperHealingPotion => 500,
        ItemId.SuperManaPotion => 1_000,
        ItemId.GreaterHealingPotion => 250,
        ItemId.HealingPotion => 125,
        _ => 0,
    };

    [Theory]
    [InlineData(PotionType.Healing, Difficulty.Hell, 500)]
    [InlineData(PotionType.Mana, Difficulty.Hell, 1_000)]
    [InlineData(PotionType.Healing, Difficulty.Nightmare, 250)]
    [InlineData(PotionType.Healing, Difficulty.Normal, 125)]
    [InlineData(PotionType.Rejuvenation, Difficulty.Hell, 0)]
    public void A_potion_costs_its_table_cost_of_the_strongest_sold_there(PotionType type, Difficulty difficulty, int expected) =>
        Assert.Equal(expected, Upkeep.PotionCost(type, difficulty, Cost));

    // (Act 1 of Normal sells Minor potions only: a belt priced as plain ones kept the mercenary dead, run3901 08:23:31.)
    [Theory]
    [InlineData(PotionType.Healing, ItemId.MinorHealingPotion, 30)]
    [InlineData(PotionType.Mana, ItemId.MinorManaPotion, 60)]
    public void In_Normal_it_is_the_strongest_the_act_s_shop_sells(PotionType type, ItemId sold, int expected) =>
        Assert.Equal(expected, Upkeep.PotionCost(type, Difficulty.Normal, id => id switch { ItemId.MinorHealingPotion => 30, ItemId.MinorManaPotion => 60, _ => 999 }, id => id == sold));
}
