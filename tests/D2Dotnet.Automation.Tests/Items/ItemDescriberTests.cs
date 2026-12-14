using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>An item in the game's own words: the stats as the reader gives them (the sorceress's own gear), the lines as the tooltip has them.</summary>
public sealed class ItemDescriberTests
{
    private static ItemDescriber Describer => new(GoldenGame.Install!.Data);

    private static Item Of(ItemId item, ItemQuality quality, params (StatId Id, int Value, int Layer)[] stats) => new()
    {
        Class = item,
        Info = GoldenGame.Install!.Data.Items.Find(item),
        Quality = quality,
        IsIdentified = true,
        Stats = new StatList(stats.Select(s => new Stat(s.Id, s.Value, (ushort)s.Layer))),
    };

    private static int UniqueIndex(string name) => GoldenGame.Install!.Data.UniqueItems.First(u => u.Name == name).Index;

    [GoldenFact]
    public void A_unique_has_its_own_name_and_the_lines_of_its_tooltip()
    {
        var gloves = Of(ItemId.LightGauntlets, ItemQuality.Unique, (StatId.ManaRecoveryBonus, 25, 0), (StatId.Defense, 24, 0),
            (StatId.FireMinDamage, 1, 0), (StatId.FireMaxDamage, 6, 0), (StatId.FasterCastRate, 20, 0), (StatId.FireSkills, 1, 1))
            with { FileIndex = UniqueIndex("Magefist") };
        Assert.Equal("Magefist", Describer.Name(gloves));
        Assert.Equal("Light Gauntlets", Describer.Base(gloves));
        Assert.Equal(["Defense 24", "+1 to Fire Skills", "+20% Faster Cast Rate", "Adds 1-6 fire damage", "Regenerate Mana 25%"], Describer.Lines(gloves));
    }

    [GoldenFact]
    public void Four_equal_resistances_are_one_line()
    {
        var amulet = Of(ItemId.Amulet, ItemQuality.Magic, (StatId.FireResist, 21, 0), (StatId.LightningResist, 21, 0), (StatId.ColdResist, 21, 0), (StatId.PoisonResist, 21, 0));
        Assert.Equal("Amulet", Describer.Name(amulet));
        Assert.Equal(["All Resistances +21"], Describer.Lines(amulet));
    }

    [GoldenFact]
    public void A_runeword_is_named_by_its_stats_and_gives_its_skills_by_name()
    {
        var staff = Of(ItemId.GnarledStaff, ItemQuality.Normal, (StatId.TwoHandedMinDamage, 4, 0), (StatId.TwoHandedMaxDamage, 12, 0),
            (StatId.Defense, 126, 0), (StatId.ColdResist, 33, 0), (StatId.FireMinDamage, 5, 0), (StatId.FireMaxDamage, 30, 0), (StatId.AttackRate, -10, 0),
            (StatId.SingleSkill, 3, 36), (StatId.SingleSkill, 3, 37), (StatId.SingleSkill, 3, 41), (StatId.FireSkills, 3, 1),
            (StatId.ManaAfterKill, 2, 0), (StatId.NumSockets, 2, 0), (StatId.DefensePerLevel, 2, 0)) with { IsRuneword = true };
        Assert.Equal("Leaf", Describer.Name(staff));
        Assert.Equal(["Damage 4-12", "Defense 126", "+3 to Fire Skills", "Adds 5-30 fire damage", "+3 to Fire Bolt", "+3 to Warmth", "+3 to Inferno",
            "+2 Defense per level", "Cold Resist +33%", "+2 to Mana after each Kill", "Socketed (2)"], Describer.Lines(staff).ToArray());
    }

    [GoldenFact]
    public void A_potion_and_an_unidentified_item_say_no_more_than_they_give()
    {
        Assert.Empty(Describer.Lines(Of(ItemId.SuperHealingPotion, ItemQuality.Normal)));
        Assert.Equal(["Unidentified"], Describer.Lines(Of(ItemId.Ring, ItemQuality.Rare, (StatId.MaxLife, 20, 0)) with { IsIdentified = false }));
    }

    [GoldenFact]
    public void Every_stat_the_game_describes_fills_its_line()
    {
        foreach (var stat in GoldenGame.Install!.Data.StatIds.Values)
        {
            foreach (var line in Describer.Lines(Of(ItemId.Ring, ItemQuality.Magic, (stat, 5, 0))))
                Assert.DoesNotContain("%d", line, StringComparison.Ordinal);
        }
    }
}
