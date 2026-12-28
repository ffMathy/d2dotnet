using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// Stage 12 of the architecture's migration: <see cref="RunewordCatalog"/> over the installed game's runes.txt and gems.txt
/// (what <c>Runewords</c> forwards to; its decisions stay pinned by <c>DecisionGoldenTests.Runewords_decisions</c>).
/// </summary>
public sealed class RunewordCatalogTests
{
    private static GameDatabase Data => GoldenGame.Install!.Data;

    private static Item Rune(ItemId rune, ItemLocation location) =>
        new() { Class = rune, Info = Data.Items.Find(rune), Quality = ItemQuality.Normal, Location = location };

    private static Item Base(string code, ItemQuality quality, int sockets)
    {
        var info = Data.FindItem(code) ?? throw new InvalidOperationException($"No item {code}.");
        return new Item
        {
            Id = new UnitId(1), Class = info.Id, Info = info, Quality = quality, IsIdentified = true, IsSocketed = sockets > 0,
            Location = ItemLocation.Inventory,
            Stats = new StatList([new Stat(StatId.NumSockets, sockets), new Stat(StatId.Defense, info.MaxDefense)]),
        };
    }

    private static RunewordInfo Named(string name) => Data.Runewords.Single(r => r.Name == name && r.Enabled);

    [GoldenFact]
    public void OwnedRunes_CountsTheCarried_Stashed_AndCubed_NotTheSocketed()
    {
        var owned = RunewordCatalog.OwnedRunes(
        [
            Rune(ItemId.TirRune, ItemLocation.Inventory), Rune(ItemId.TirRune, ItemLocation.Stash), Rune(ItemId.RalRune, ItemLocation.Cube),
            Rune(ItemId.TalRune, ItemLocation.Socket), Rune(ItemId.EthRune, ItemLocation.Equipped),
            new Item { Class = ItemId.Ruby, Location = ItemLocation.Inventory },
        ]);

        Assert.Equal(new Dictionary<ItemId, int> { [ItemId.TirRune] = 2, [ItemId.RalRune] = 1 }, owned);
    }

    [GoldenFact]
    public void Makeable_NeedsEveryRune_AsManyTimesAsTheRunewordHasIt()
    {
        var catalog = Data.RunewordCatalog;

        Assert.Contains(catalog.Makeable(new Dictionary<ItemId, int> { [ItemId.TirRune] = 1, [ItemId.RalRune] = 1 }), r => r.Name == "Leaf");
        Assert.DoesNotContain(catalog.Makeable(new Dictionary<ItemId, int> { [ItemId.TirRune] = 1 }), r => r.Name == "Leaf");
        Assert.All(catalog.Makeable(new Dictionary<ItemId, int> { [ItemId.TirRune] = 1, [ItemId.RalRune] = 1 }),
            r => Assert.All(r.Runes, rune => Assert.True(rune is ItemId.TirRune or ItemId.RalRune)));
    }

    [GoldenFact]
    public void Fits_APlainBaseOfTheTypes_WithAsManySocketsAsRunes()
    {
        var catalog = Data.RunewordCatalog;
        var leaf = Named("Leaf");

        Assert.True(catalog.Fits(leaf, Base("sst", ItemQuality.Normal, 2)));
        Assert.True(catalog.Fits(leaf, Base("sst", ItemQuality.Superior, 2)));
        Assert.False(catalog.Fits(leaf, Base("sst", ItemQuality.Normal, 3)));
        Assert.False(catalog.Fits(leaf, Base("qui", ItemQuality.Normal, 2))); // not a staff
        Assert.False(catalog.Fits(leaf, Base("sst", ItemQuality.Normal, 2) with { IsRuneword = true }));
        // A magic base is no base: its socket count is not even asked for.
        Assert.False(catalog.Fits(leaf, Base("sst", ItemQuality.Magic, 2), _ => throw new InvalidOperationException("Sockets asked for.")));
        // The socket count the caller knows (a carried item's may not read).
        Assert.True(catalog.Fits(leaf, Base("sst", ItemQuality.Normal, 0), _ => 2));
    }

    [GoldenFact]
    public void Simulate_AddsTheRunewordsProperties_AndTheRunesBonusesOfTheSlot()
    {
        var catalog = Data.RunewordCatalog;
        var leaf = Named("Leaf");
        var staff = Base("sst", ItemQuality.Normal, 2);

        var made = catalog.Simulate(leaf, staff, GemSlot.Weapon);

        Assert.True(made.IsRuneword);
        Assert.Null(made.GetStat(StatId.NumSockets));
        Assert.Equal(staff.Id, made.Id);
        // Leaf: +3 to Fire Skills; Ral in a weapon adds fire damage, in a helm or armour fire resistance.
        Assert.Equal(3, made.GetStat(StatId.FireSkills, 1));
        Assert.Null(made.GetStat(StatId.FireResist));
        Assert.True(catalog.Simulate(leaf, staff, GemSlot.Helm).GetStat(StatId.FireResist) > 0);
    }

    [GoldenFact]
    public void Simulate_RaisesTheBasesDefense_ByItsEnhancedDefense()
    {
        var catalog = Data.RunewordCatalog;
        var withDefense = Data.Runewords.First(r => r.Enabled && r.Types.Contains("tors")
                                                     && Data.StatsOf(r.Properties).Any(s => s.Id == StatId.EnhancedDefense && s.Value > 0));
        var armor = Base("qui", ItemQuality.Normal, withDefense.Runes.Count);

        var made = catalog.Simulate(withDefense, armor, GemSlot.Helm);

        var more = made.GetStat(StatId.EnhancedDefense)!.Value;
        Assert.Equal((armor.GetStat(StatId.Defense)!.Value + Data.StatsOf(withDefense.Properties).Where(s => s.Id == StatId.Defense).Sum(s => s.Value)) * (100 + more) / 100,
            made.GetStat(StatId.Defense));

        // (One whose defense is not read yet, just dropped: run4298 02:24:02, 28 December 2026.)
        Assert.Null(catalog.Simulate(withDefense, armor with { Stats = new StatList([]) }, GemSlot.Helm).GetStat(StatId.Defense));
    }
}
