using D2Dotnet.Automation.Survival;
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
}
