using D2Dotnet;

namespace D2Dotnet.Automation.Tests;

/// <summary>
/// The row of Trade in an NPC's menu (<c>Shop.TradeOption</c>): under Talk, but under Hire for a hireling who trades
/// (Asheara), and under Resurrect and Hire when her mercenary is dead (run2611: Talk, Resurrect Alhizeer, Hire, Trade).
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
    [InlineData(MonsterId.Jamella, true, 1)]
    public void Trade_is_under_Talk_or_under_the_hireling_rows(MonsterId npc, bool mercenaryDead, int row) =>
        Assert.Equal(row, Shop.TradeOption(npc, mercenaryDead));
}
