using D2Dotnet;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Tests;

/// <summary>
/// The row of Trade in an NPC's menu (<see cref="VendorPanel.TradeOption"/>): under Talk, but under Hire for a hireling who trades
/// (Asheara), and under Resurrect and Hire when their mercenary is dead (run2611: Talk, Resurrect Alhizeer, Hire, Trade).
/// </summary>
public sealed class ShopMenuTests
{
    [Theory]
    [InlineData(MonsterId.Asheara, false, 2)]
    [InlineData(MonsterId.Asheara, true, 3)]
    [InlineData(MonsterId.Hratli, true, 1)]
    [InlineData(MonsterId.Ormus, false, 1)]
    [InlineData(MonsterId.Charsi, true, 1)]
    [InlineData(MonsterId.Elzix, false, 1)]
    [InlineData(MonsterId.Jamella, true, 0)]
    [InlineData(MonsterId.Halbu, false, 0)]
    public void Trade_is_under_Talk_or_under_the_hireling_rows(MonsterId npc, bool mercenaryDead, int row) =>
        Assert.Equal(row, VendorPanel.TradeOption(npc, mercenaryDead));

    [Theory]
    [InlineData("\uf7321Unidentified\n\uf7320War Scythe\nCost: 27179", 27179)] // (as read from the game's shop)
    [InlineData("Cruel Scimitar\nCost: 495", 495)]
    [InlineData("Breast Plate\nCost: 25,975\nDefense: 68", 25975)]
    [InlineData("Mana Cost: 12\nCost: 80", 80)]
    [InlineData("Breast Plate\nSell value: 1200", null)]
    [InlineData(null, null)]
    public void The_price_is_the_one_the_shop_shows(string? shown, int? price) => Assert.Equal(price, GameReader.PriceIn(shown));
}
