using D2Dotnet;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// Stage 11 of the architecture's migration: pure facts move from the SampleBot into the library: <see cref="CubeRecipes"/>
/// (<c>RuneUpgrades</c>' recipes, the rejuvenation and Khalim's Will), <see cref="MonsterTraits.ShocksWhenHit"/>,
/// <see cref="QuestStatusExtensions.IsGoalMet"/> (<c>Act3.GoalMet</c>) and the <see cref="InventoryExtensions"/>
/// (<c>Bot.KeysCarried</c>, <c>Bot.TownPortals</c>, <c>Bot.LowestDurability</c>). The old code is kept here verbatim and
/// must answer as the library (and the SampleBot's forwarders) do: on every key, and over every recorded moment.
/// </summary>
public sealed class PureFactsGoldenTests
{
    // ---- The old code, verbatim ----

    // RuneUpgrades: gem colours by their chipped grade.
    private static readonly ItemId[] OldColours =
        [ItemId.ChippedAmethyst, ItemId.ChippedTopaz, ItemId.ChippedSapphire, ItemId.ChippedEmerald, ItemId.ChippedRuby, ItemId.ChippedDiamond, ItemId.ChippedSkull];

    // RuneUpgrades: the gem each rune from Thul to Lem wants with it.
    private static readonly (ItemId Rune, ItemId Gem)[] OldRuneGems =
    [
        (ItemId.ThulRune, ItemId.ChippedTopaz), (ItemId.AmnRune, ItemId.ChippedAmethyst), (ItemId.SolRune, ItemId.ChippedSapphire),
        (ItemId.ShaelRune, ItemId.ChippedRuby), (ItemId.DolRune, ItemId.ChippedEmerald), (ItemId.HelRune, ItemId.ChippedDiamond),
        (ItemId.IoRune, ItemId.FlawedTopaz), (ItemId.LumRune, ItemId.FlawedAmethyst), (ItemId.KoRune, ItemId.FlawedSapphire),
        (ItemId.FalRune, ItemId.FlawedRuby), (ItemId.LemRune, ItemId.FlawedEmerald),
    ];

    // RuneUpgrades.Recipes, as (Main, Gem, Output).
    private static readonly IReadOnlyList<(ItemId Main, ItemId? Gem, ItemId Output)> OldRecipes =
    [
        .. Enumerable.Range(0, ItemId.OrtRune - ItemId.ElRune + 1).Select(n => (ItemId.ElRune + n, (ItemId?)null, ItemId.ElRune + n + 1)),
        .. OldRuneGems.Select(r => (r.Rune, (ItemId?)r.Gem, r.Rune + 1)),
        .. OldColours.SelectMany(c => Enumerable.Range(0, 4).Select(g => (c + g, (ItemId?)null, c + g + 1))),
    ];

    private static bool OldIsGem(ItemId item) => OldColours.Any(c => item >= c && item <= c + 4);

    // Shop.CubeRejuvenations: the output, the gem chipped or standard.
    private static ItemId OldRejuvenation(Item gem) => gem.IsChippedGem ? ItemId.RejuvenationPotion : ItemId.FullRejuvenationPotion;

    // Act3.GoalMet and ClearAreaQuest.GoalMet.
    private static bool OldGoalMet(QuestStatus status) =>
        status.IsCompleted() || (status & (QuestStatus.RewardGranted | QuestStatus.RewardPending | QuestStatus.PrimaryGoalCompleted)) != 0;

    // Bot.ShocksWhenHit.
    private const int LightningEnchantedMod = 17, ScarabMod = 20;

    private static bool OldShocksWhenHit(Monster monster) =>
        monster.Mods.Contains(LightningEnchantedMod) || monster.Mods.Contains(ScarabMod)
        || monster.Class is MonsterId.DungSoldier or MonsterId.SandWarrior or MonsterId.Scarab or MonsterId.SteelWeevil
            or MonsterId.AlbinoRoach or MonsterId.Scarab2 or MonsterId.SteelWeevil2 or MonsterId.SteelWeevil3;

    // Bot.KeysCarried, Bot.TownPortals and Bot.LowestDurability, over one read of the inventory.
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

    // ---- On every key ----

    [Fact]
    public void TheRecipes_AreTheOldOnes_InOrder()
    {
        Assert.Equal(OldRecipes, CubeRecipes.Upgrades.Select(u => (u.Main, u.Gem, u.Output)));
        foreach (var upgrade in CubeRecipes.Upgrades)
            Assert.Equal(upgrade.Gem is { } gem ? [upgrade.Main, upgrade.Main, upgrade.Main, gem] : [upgrade.Main, upgrade.Main, upgrade.Main], upgrade.Inputs);
        foreach (var item in Enum.GetValues<ItemId>())
            Assert.Equal(OldIsGem(item), CubeRecipes.IsGem(item));
    }

    [Fact]
    public void TheRejuvenationAndKhalimsWill_AreTheOldOnes()
    {
        foreach (var gem in Enum.GetValues<ItemId>().Select(i => new Item { Class = i }).Where(i => i.IsChippedGem || i.IsStandardGem))
            Assert.Equal(OldRejuvenation(gem), CubeRecipes.RejuvenationFrom(gem));
        // TransmuteWillQuest's inputs, in their order.
        Assert.Equal([ItemId.KhalimsFlail, ItemId.KhalimsEye, ItemId.KhalimsBrain, ItemId.KhalimsHeart], CubeRecipes.KhalimsWill.Inputs);
        Assert.Equal(ItemId.KhalimsWill, CubeRecipes.KhalimsWill.Output);
    }

    [Fact]
    public void Next_PicksAsBefore()
    {
        // The first recipe with Reserve + 3 of its main input (and its gem), the skipped left out.
        var owned = new Dictionary<ItemId, int> { [ItemId.TalRune] = 5, [ItemId.ThulRune] = 6, [ItemId.ChippedTopaz] = 1, [ItemId.ChippedRuby] = 9 };
        Assert.Equal(new CubeUpgrade(ItemId.TalRune, null, ItemId.RalRune), D2Dotnet.Automation.Town.CubeUpgrades.Next(owned));
        var skipped = new HashSet<CubeUpgrade> { D2Dotnet.Automation.Town.CubeUpgrades.Next(owned)! };
        Assert.Equal(new CubeUpgrade(ItemId.ThulRune, ItemId.ChippedTopaz, ItemId.AmnRune), D2Dotnet.Automation.Town.CubeUpgrades.Next(owned, skipped));
        skipped.Add(D2Dotnet.Automation.Town.CubeUpgrades.Next(owned, skipped)!);
        Assert.Equal(new CubeUpgrade(ItemId.ChippedRuby, null, ItemId.FlawedRuby), D2Dotnet.Automation.Town.CubeUpgrades.Next(owned, skipped));
    }

    [Fact]
    public void TheGoalMet_IsTheOldRule_ForEveryStatus()
    {
        for (var value = 0; value <= ushort.MaxValue; value++)
            Assert.Equal(OldGoalMet((QuestStatus)value), ((QuestStatus)value).IsGoalMet());
    }

    // ---- Over the recordings ----

    [GoldenFact]
    public void OverEveryRecordedMoment_TheFactsAnswerAsTheOldCode()
    {
        var checkedMonsters = 0;
        foreach (var moment in GoldenMoments.All)
        {
            var inventory = moment.Snapshot.Inventory;
            Assert.True(OldKeys(inventory) == inventory.KeyCount(), $"{moment}: keys");
            Assert.True(OldTownPortals(inventory) == inventory.TownPortalCharges(), $"{moment}: town portals");
            Assert.True(OldLowestDurability(inventory) == inventory.LowestDurability(), $"{moment}: durability");
            foreach (var monster in moment.Snapshot.Monsters)
            {
                Assert.True(OldShocksWhenHit(monster) == MonsterQueries.ShocksWhenHit(monster), $"{moment}: {monster.Class} [{string.Join(", ", monster.Mods)}]");
                checkedMonsters++;
            }

            foreach (var (quest, status) in moment.Snapshot.Quests)
                Assert.True(OldGoalMet(status) == status.IsGoalMet(), $"{moment}: {quest} {status}");
        }

        Assert.True(checkedMonsters > 0);
    }
}
