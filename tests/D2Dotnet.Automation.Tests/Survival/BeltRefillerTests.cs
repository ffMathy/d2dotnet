using D2Dotnet.Automation.Survival;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Xunit;

namespace D2Dotnet.Automation.Tests.Survival;

/// <summary>Which potions go from the bag into the belt, and how many.</summary>
public sealed class BeltRefillerTests
{
    private static readonly Item[] Healing = [.. Enumerable.Range(0, 5).Select(_ => new Item())];
    private static readonly Item[] Mana = [.. Enumerable.Range(0, 3).Select(_ => new Item())];

    [Fact]
    public void All_that_have_room_go_kind_by_kind()
        => Assert.Equal([.. Healing, Mana[0]], BeltRefiller.InOrder([Healing, Mana], room: 6, most: int.MaxValue), ReferenceEqualityComparer.Instance);

    [Fact]
    public void A_few_in_a_fight_are_one_of_each_kind_in_turn()
        => Assert.Equal([Healing[0], Mana[0], Healing[1]], BeltRefiller.InOrder([Healing, Mana], room: 8, most: 3), ReferenceEqualityComparer.Instance);

    // (Run3983 08:39:22, 24 December 2026: a fifth mana potion clicked for a second with an antidote in the column planned for it.)
    [Theory]
    [InlineData(ItemId.AntidotePotion, 1)] // only the place left over the one column of mana
    [InlineData(null, 3)] // that place and the empty column's two
    public void A_kind_has_the_places_of_its_own_columns_and_of_the_empty_ones(ItemId? third, int mana)
    {
        static Item Potion(ItemId id, string type, int column) => new()
        {
            Class = id, Info = new ItemInfo(id, ItemKind.Misc, "", "", "", "", "", "", type, 1, 1, 0, 0), Position = new Point(column, 0),
        };
        List<Item> held = [Potion(ItemId.LightHealingPotion, "hpot", 0), Potion(ItemId.LightHealingPotion, "hpot", 1), Potion(ItemId.LightManaPotion, "mpot", 3)];
        if (third is { } other)
            held.Add(Potion(other, "apot", 2));
        var places = BeltRefiller.Places(new Belt { Equipped = ItemId.Sash, Items = held }, [PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Mana]);
        Assert.Equal((2, mana), (places[PotionType.Healing], places[PotionType.Mana]));
    }
}
