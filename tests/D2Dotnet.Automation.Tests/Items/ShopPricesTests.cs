using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>What a vendor asks, worked out from the game's tables, against what the shop itself showed.</summary>
public sealed class ShopPricesTests
{
    private static GameDatabase Data => GoldenGame.Install!.Data;

    // (Fara's shop, 19 December 2026: "Light Healing Potion | Cost: 67" and "Light Mana Potion | Cost: 135", Radament's
    // reward had; npc.txt lowers their prices to 922/1024 for it.)
    [GoldenTheory]
    [InlineData("hp2", true, 67)]
    [InlineData("mp2", true, 135)]
    [InlineData("hp2", false, 75)]
    public void A_vendor_asks_the_tables_price_lowered_by_the_quest_reward_had(string code, bool radamentDone, int price)
    {
        var info = Data.Items.First(i => i.Code == code);
        var potion = new Item { Class = info.Id, Info = info, Quality = ItemQuality.Normal, Location = ItemLocation.Vendor, IsIdentified = true };
        var quests = new Dictionary<QuestId, QuestStatus> { [QuestId.Act2RadamentsLair] = radamentDone ? QuestStatus.RewardGranted : QuestStatus.None };
        Assert.Equal(price, Data.ShopPrices.Price(potion, MonsterId.Fara, quests));
    }

    // (Malah's shop, 24 December 2026: sixteen portals for 3,200 gold with the siege not lifted.)
    [GoldenFact]
    public void Harrogath_asks_double_until_its_siege_is_lifted()
    {
        var lifted = new Dictionary<QuestId, QuestStatus> { [QuestId.Act5SiegeOnHarrogath] = QuestStatus.RewardGranted };
        Assert.Equal(2, Data.ShopPrices.Asks(MonsterId.Malah, new Dictionary<QuestId, QuestStatus>()));
        Assert.Equal(1, Data.ShopPrices.Asks(MonsterId.Malah, lifted));
        Assert.Equal(1, Data.ShopPrices.Asks(MonsterId.Jamella, lifted));
    }

    [GoldenFact]
    public void A_superior_or_magic_piece_costs_more_than_its_plain_base_and_armour_goes_by_its_defence()
    {
        var info = Data.Items.First(i => i.Code == "lea");
        var quests = new Dictionary<QuestId, QuestStatus>();
        Item Armour(int defense) => new()
        {
            Class = info.Id, Info = info, Quality = ItemQuality.Normal, IsIdentified = true,
            BaseStats = new StatList([new Stat(StatId.Defense, defense)]), Stats = new StatList([new Stat(StatId.Defense, defense)]),
        };
        var (worst, best) = (Data.ShopPrices.Price(Armour(info.MinDefense), MonsterId.Fara, quests), Data.ShopPrices.Price(Armour(info.MaxDefense), MonsterId.Fara, quests));
        Assert.Equal(info.Cost, best);
        Assert.True(worst < best);
        var superior = Armour(info.MaxDefense) with { Quality = ItemQuality.Superior, Stats = new StatList([new Stat(StatId.Defense, info.MaxDefense), new Stat(StatId.EnhancedDefense, 10)]) };
        Assert.True(Data.ShopPrices.Price(superior, MonsterId.Fara, quests) > best);
    }
}
