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

    private static Item Potion(ItemId id, string type, int column) => new()
    {
        Class = id, Info = new ItemInfo(id, ItemKind.Misc, "", "", "", "", "", "", type, 1, 1, 0, 0), Position = new Point(column, 0),
    };

    // (Run4019 19:31:00, 24 December 2026: a rejuvenation drunk at full life for a thawing potion.)
    [Theory]
    [InlineData(ItemId.ThawingPotion, "wpot", false)]
    [InlineData(ItemId.AntidotePotion, "apot", false)]
    [InlineData(ItemId.LightManaPotion, "mpot", true)] // no mana in the belt at all
    public void A_rejuvenation_is_drunk_for_room_only_for_healing_or_mana_with_no_column(ItemId waits, string type, bool drunk)
    {
        List<Item> belt = [Potion(ItemId.LightHealingPotion, "hpot", 0), Potion(ItemId.RejuvenationPotion, "rpot", 1), Potion(ItemId.RejuvenationPotion, "rpot", 2)];
        // (No column is empty: one that is would take the mana, run4564 02:46:11, 31 December 2026.)
        belt.Add(drunk ? Potion(ItemId.ThawingPotion, "wpot", 3) : Potion(ItemId.LightManaPotion, "mpot", 3));
        Assert.Equal(drunk ? [1] : [], BeltRefiller.ToClear(belt, [PotionType.Healing, PotionType.Rejuvenation, PotionType.Mana, PotionType.Thawing],
            new HashSet<int> { 1 }, [Potion(waits, type, 0)]));
    }

    // (Three lay in the bag for two minutes, and the character left a fight for want of one: run4089 12:41:21-12:43:48, 25 December 2026.)
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void A_rejuvenation_in_the_bag_waits_for_a_belt_that_has_none(bool inBag, bool inBelt, bool waits)
    {
        List<Item> belt = [Potion(ItemId.LightHealingPotion, "hpot", 0)];
        if (inBelt)
            belt.Add(Potion(ItemId.RejuvenationPotion, "rpot", 3));
        List<Item> bag = [Potion(ItemId.LightManaPotion, "mpot", 0) with { Location = ItemLocation.Inventory }];
        if (inBag)
            bag.Add(Potion(ItemId.FullRejuvenationPotion, "rpot", 1) with { Location = ItemLocation.Inventory });
        Assert.Equal(waits, BeltRefiller.RejuvenationWaits(new Inventory { Belt = new Belt { Equipped = ItemId.Sash, Items = belt }, Items = bag }));
    }

    // (Run3983 08:39:22, 24 December 2026: a fifth mana potion clicked for a second with an antidote in the column planned for it.)
    [Theory]
    [InlineData(ItemId.AntidotePotion, 1)] // only the place left over the one column of mana
    [InlineData(null, 3)] // that place and the empty column's two
    public void A_kind_has_the_places_of_its_own_columns_and_of_the_empty_ones(ItemId? third, int mana)
    {
        List<Item> held = [Potion(ItemId.LightHealingPotion, "hpot", 0), Potion(ItemId.LightHealingPotion, "hpot", 1), Potion(ItemId.LightManaPotion, "mpot", 3)];
        if (third is { } other)
            held.Add(Potion(other, "apot", 2));
        var places = BeltRefiller.Places(new Belt { Equipped = ItemId.Sash, Items = held }, [PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Mana]);
        Assert.Equal((2, mana), (places[PotionType.Healing], places[PotionType.Mana]));
    }
}
