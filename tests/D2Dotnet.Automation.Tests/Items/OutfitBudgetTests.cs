using D2Dotnet.Automation.Items;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>What of a shop's offers is bought with the gold there is, and what is saved up for.</summary>
public sealed class OutfitBudgetTests
{
    // (Boots worth a little for 9,000 gold, armour worth much for 60,000: the budgets are those of 30,000, 80,000 and 300,000 gold.)
    [Theory]
    [InlineData(10_500, 27_000, 45, 9_000, null)] // the boots; the armour is out of reach, and the next look asks for it
    [InlineData(25_000, 77_000, 45, 60_000, null)] // the armour, beyond the look's budget
    [InlineData(25_000, 77_000, 20, 9_000, null)] // not for a small gain
    [InlineData(8_000, 8_500, 45, null, 60_000)] // nothing within reach: saved for
    [InlineData(8_000, 8_500, 20, null, null)]
    [InlineData(-1_000, 77_000, 45, 60_000, null)] // the budget spent already
    public void Clearly_better_gear_may_take_all_the_gold_and_is_saved_for(int budget, int purse, int armourGain, int? bought, int? savedFor)
    {
        OutfitPurchase[] offers = [Offer(9_000, 12), Offer(60_000, armourGain)];
        var (buy, save) = BaseHunter.Choose(most => offers.Where(o => o.Price <= most).MaxBy(o => o.Gain.Gain), budget, purse);
        Assert.Equal(bought, buy?.Price);
        Assert.Equal(savedFor, save?.Price);
    }

    private static OutfitPurchase Offer(int price, double gain) => new(new List<Item>(), price, new OutfitGain(gain, null!, null!));
}
