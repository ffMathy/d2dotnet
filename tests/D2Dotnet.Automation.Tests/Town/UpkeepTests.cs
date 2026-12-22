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
}
