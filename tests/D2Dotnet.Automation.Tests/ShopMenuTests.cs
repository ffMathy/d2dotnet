using D2Dotnet;

namespace D2Dotnet.Automation.Tests;

/// <summary>
/// The row of Trade in an NPC's menu (<c>Shop.TradeOption</c>): under Talk, but under Hire for a hireling who trades
/// (Asheara), and under Resurrect and Hire when her mercenary is dead (run2611: Talk, Resurrect Alhizeer, Hire, Trade).
/// </summary>
public sealed class ShopMenuTests
{
    [Theory]
    [InlineData(MonsterId.Asheara, true, 2)]
    [InlineData(MonsterId.Asheara, false, 3)]
    [InlineData(MonsterId.Hratli, false, 1)]
    [InlineData(MonsterId.Ormus, true, 1)]
    [InlineData(MonsterId.Charsi, false, 1)]
    [InlineData(MonsterId.Elzix, true, 1)]
    [InlineData(MonsterId.Jamella, false, 1)]
    public void Trade_is_under_Talk_or_under_the_hireling_rows(MonsterId npc, bool mercenaryAlive, int row) =>
        Assert.Equal(row, Shop.TradeOption(npc, mercenaryAlive));
}
