using D2Dotnet.Game;

namespace D2Dotnet.Tests.Game;

/// <summary>
/// The facts moved out of the SampleBot in stage 11 that live on the game model: <see cref="QuestStatusExtensions.IsGoalMet"/>
/// (the SampleBot's <c>Act3.GoalMet</c>) and the <see cref="InventoryExtensions"/> (<c>Bot.KeysCarried</c>,
/// <c>Bot.TownPortals</c>, <c>Bot.LowestDurability</c>), each against its old code kept here verbatim.
/// </summary>
public sealed class PureFactsTests
{
    // Act3.GoalMet's (and ClearAreaQuest.GoalMet's) rule before it moved, verbatim.
    private static bool OldGoalMet(QuestStatus status) =>
        status.IsCompleted() || (status & (QuestStatus.RewardGranted | QuestStatus.RewardPending | QuestStatus.PrimaryGoalCompleted)) != 0;

    [Fact]
    public void IsGoalMet_AnswersAsTheOldRule_ForEveryStatus()
    {
        for (var value = 0; value <= ushort.MaxValue; value++)
            Assert.Equal(OldGoalMet((QuestStatus)value), ((QuestStatus)value).IsGoalMet());
        Assert.False(QuestStatus.None.IsGoalMet());
        Assert.True(QuestStatus.RewardPending.IsGoalMet());
    }

    private static Item Item(ItemId id, ItemLocation location, params Stat[] stats) =>
        new() { Class = id, Location = location, Stats = new StatList(stats) };

    // Bot.KeysCarried, Bot.TownPortals and Bot.LowestDurability before they moved, verbatim over one inventory.
    private static int OldKeys(Inventory inventory) =>
        inventory.Items.Where(i => i.Location == ItemLocation.Inventory && i.Class == ItemId.Key)
            .Sum(i => i.GetStat(StatId.Quantity) ?? 1);

    private static int OldTownPortals(Inventory inventory) =>
        inventory.Items.Where(i => i.Location == ItemLocation.Inventory)
            .Sum(i => i.Class == ItemId.TomeOfTownPortal ? i.GetStat(StatId.Quantity) ?? 0 : i.Class == ItemId.ScrollOfTownPortal ? 1 : 0);

    private static double OldLowestDurability(Inventory inventory) =>
        inventory.Items.Any(i => i.Location == ItemLocation.Equipped && i.IsBroken) ? 0 :
        inventory.Items.Where(i => i.Location == ItemLocation.Equipped && i.GetStat(StatId.Durability) is not null)
            .Select(i => (Now: i.GetStat(StatId.Durability) ?? 0, Max: i.GetStat(StatId.MaxDurability) ?? 0))
            .Where(d => d.Max > 0).Select(d => (double)d.Now / d.Max).DefaultIfEmpty(1).Min();

    public static TheoryData<string> Inventories => ["empty", "keys", "portals", "worn", "broken", "unread durability", "everything"];

    private static Inventory InventoryOf(string name) => new()
    {
        Items = name switch
        {
            "empty" => [],
            "keys" => [Item(ItemId.Key, ItemLocation.Inventory, new Stat(StatId.Quantity, 6)), Item(ItemId.Key, ItemLocation.Inventory),
                Item(ItemId.Key, ItemLocation.Stash, new Stat(StatId.Quantity, 12))],
            "portals" => [Item(ItemId.TomeOfTownPortal, ItemLocation.Inventory, new Stat(StatId.Quantity, 17)), Item(ItemId.ScrollOfTownPortal, ItemLocation.Inventory),
                Item(ItemId.ScrollOfTownPortal, ItemLocation.Inventory), Item(ItemId.TomeOfTownPortal, ItemLocation.Stash, new Stat(StatId.Quantity, 20)),
                Item(ItemId.TomeOfTownPortal, ItemLocation.Inventory)],
            "worn" => [Item(ItemId.QuiltedArmor, ItemLocation.Equipped, new Stat(StatId.Durability, 10), new Stat(StatId.MaxDurability, 40)),
                Item(ItemId.Cap, ItemLocation.Equipped, new Stat(StatId.Durability, 12), new Stat(StatId.MaxDurability, 12)),
                Item(ItemId.Cap, ItemLocation.Inventory, new Stat(StatId.Durability, 1), new Stat(StatId.MaxDurability, 12))],
            "broken" => [Item(ItemId.Cap, ItemLocation.Equipped, new Stat(StatId.Durability, 12), new Stat(StatId.MaxDurability, 12)),
                new Item { Class = ItemId.QuiltedArmor, Location = ItemLocation.Equipped, IsBroken = true }],
            "unread durability" => [Item(ItemId.HeavyGloves, ItemLocation.Equipped, new Stat(StatId.MaxDurability, 8)),
                Item(ItemId.Cap, ItemLocation.Equipped, new Stat(StatId.Durability, 3), new Stat(StatId.MaxDurability, 0))],
            _ => [.. new[] { "keys", "portals", "worn" }.SelectMany(n => InventoryOf(n).Items)],
        },
    };

    [Theory]
    [MemberData(nameof(Inventories))]
    public void InventoryExtensions_CountAsTheBotsOldMembers(string name)
    {
        var inventory = InventoryOf(name);
        Assert.Equal(OldKeys(inventory), inventory.KeyCount());
        Assert.Equal(OldTownPortals(inventory), inventory.TownPortalCharges());
        Assert.Equal(OldLowestDurability(inventory), inventory.LowestDurability());
    }

    [Fact]
    public void InventoryExtensions_CountWhatIsCarried()
    {
        Assert.Equal(7, InventoryOf("keys").KeyCount());
        Assert.Equal(19, InventoryOf("portals").TownPortalCharges());
        Assert.Equal(0.25, InventoryOf("worn").LowestDurability());
        Assert.Equal(0, InventoryOf("broken").LowestDurability());
        Assert.Equal(1, InventoryOf("unread durability").LowestDurability());
        Assert.Equal(1, InventoryOf("empty").LowestDurability());
    }

    [Fact]
    public void A_broken_ethereal_item_is_no_reason_for_the_smith_who_cannot_repair_it()
    {
        var boots = new Item { Class = ItemId.LightPlatedBoots, Location = ItemLocation.Equipped, IsBroken = true, IsEthereal = true, Stats = new StatList([new Stat(StatId.MaxDurability, 10)]) };
        Assert.Equal(1, new Inventory { Items = [boots] }.LowestDurability());
        Assert.Equal(0.25, new Inventory { Items = [boots, .. InventoryOf("worn").Items] }.LowestDurability());
    }
}
