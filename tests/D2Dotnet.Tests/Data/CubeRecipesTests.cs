using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Tests.Data;

/// <summary>
/// <see cref="CubeRecipes"/> against cubemain.txt (libd2's classic table; these recipes are the same in D2R), the item
/// codes from d2go's D2R item tables, which the <see cref="ItemId"/> rows follow.
/// </summary>
public sealed class CubeRecipesTests
{
    private static readonly Lazy<GameDatabase> _db = new(() => new GameDatabase(Fixtures.D2GoFiles));

    private static readonly Lazy<IReadOnlyList<(bool Enabled, string Description, string[] Inputs, string Output)>> _cubeMain = new(() =>
    {
        var table = ExcelTable.Parse(File.ReadAllBytes(Path.Combine(Fixtures.LibD2ExcelDirectory, "CubeMain.txt")), "cubemain.txt");
        var rows = new List<(bool, string, string[], string)>();
        foreach (var row in table.Rows)
        {
            // Each input as one entry per item: "r01,qty=3" is three of r01.
            var inputs = new List<string>();
            for (var n = 1; n <= 7; n++)
            {
                var input = row[$"input {n}"].Trim('"');
                if (input.Length == 0)
                    continue;
                var parts = input.Split(',');
                var count = parts.FirstOrDefault(p => p.StartsWith("qty=", StringComparison.Ordinal)) is { } qty ? int.Parse(qty[4..]) : 1;
                inputs.AddRange(Enumerable.Repeat(string.Join(",", parts.Where(p => !p.StartsWith("qty=", StringComparison.Ordinal))), count));
            }

            rows.Add((row["enabled"] == "1", row["description"], inputs.Order(StringComparer.Ordinal).ToArray(), row["output"].Trim('"')));
        }

        return rows;
    });

    // d2go's tables have no rows for Reign of the Warlock's 15 new items (ItemId 508 to 522, see IdEnumOracleTests): its
    // rows from 508 are the ItemIds from 523.
    private const int WarlockItems = 15, FirstWarlockItem = 508;

    private static string Code(ItemId item) =>
        _db.Value.Items.Find((int)item >= FirstWarlockItem + WarlockItems ? item - WarlockItems : item)?.Code
        ?? throw new InvalidOperationException($"No code for {item}.");

    private static ItemId? ItemOf(string code) =>
        _db.Value.FindItem(code) is { } info ? (int)info.Id >= FirstWarlockItem ? info.Id + WarlockItems : info.Id : null;

    // The enabled cubemain.txt row with exactly these inputs, its output.
    private static string? OutputOf(IEnumerable<string> inputs)
    {
        var sorted = inputs.Order(StringComparer.Ordinal).ToArray();
        return _cubeMain.Value.Where(r => r.Enabled && r.Inputs.SequenceEqual(sorted)).Select(r => r.Output).SingleOrDefault();
    }

    [Fact]
    public void EachUpgrade_IsACubeMainRecipe_WithItsInputsAndOutput()
    {
        foreach (var upgrade in CubeRecipes.Upgrades)
            Assert.True(OutputOf(upgrade.Inputs.Select(Code)) == Code(upgrade.Output), $"{upgrade}: cubemain.txt makes {OutputOf(upgrade.Inputs.Select(Code)) ?? "nothing"} of {string.Join(", ", upgrade.Inputs)}.");
    }

    [Fact]
    public void Upgrades_CoverTheRunesFromElToLem_ThenEveryGemGrade_LowestFirst()
    {
        var runes = CubeRecipes.Upgrades.TakeWhile(u => u.Main is >= ItemId.ElRune and <= ItemId.LemRune).ToList();
        Assert.Equal(Enumerable.Range(0, ItemId.LemRune - ItemId.ElRune + 1).Select(n => ItemId.ElRune + n), runes.Select(u => u.Main));
        Assert.All(runes, u => Assert.Equal(u.Main >= ItemId.ThulRune, u.Gem is not null));

        // The cubemain.txt rows of three gems of one grade into the next: every one of them, and nothing else, follows.
        var gemRows = _cubeMain.Value.Where(r => r.Enabled && r.Inputs.Length == 3 && r.Inputs.Distinct().Count() == 1
                                                 && ItemOf(r.Inputs[0]) is { } item && CubeRecipes.IsGem(item))
            .Select(r => (r.Inputs[0], r.Output)).ToHashSet();
        var gems = CubeRecipes.Upgrades.Skip(runes.Count).ToList();
        Assert.Equal(gemRows, gems.Select(u => (Code(u.Main), Code(u.Output))).ToHashSet());
        Assert.Equal(7 * 4, gems.Count);
    }

    [Fact]
    public void IsGem_IsEveryGradeOfTheSevenGems_SkullsIncluded()
    {
        var gems = Enum.GetValues<ItemId>().Where(CubeRecipes.IsGem).ToHashSet();
        Assert.Equal(35, gems.Count);
        Assert.Contains(ItemId.ChippedAmethyst, gems);
        Assert.Contains(ItemId.PerfectSkull, gems);
        Assert.DoesNotContain(ItemId.ElRune, gems);
        Assert.All(gems, g => Assert.Contains(Code(g)[0], "gs"));
    }

    [Fact]
    public void TheQuestRecipes_AreCubeMains()
    {
        Assert.Equal(Code(ItemId.HoradricStaff), OutputOf(CubeRecipes.HoradricStaff.Inputs.Select(Code)));
        Assert.Equal(Code(ItemId.KhalimsWill), OutputOf(CubeRecipes.KhalimsWill.Inputs.Select(Code)));
    }

    [Fact]
    public void Rejuvenations_AreCubeMains_AChippedGemARejuvenation_AStandardOneAFullOne()
    {
        string[] potions = [.. Enumerable.Repeat("hpot", CubeRecipes.RejuvenationHealingPotions), .. Enumerable.Repeat("mpot", CubeRecipes.RejuvenationManaPotions)];
        Assert.Equal(Code(ItemId.RejuvenationPotion), OutputOf([.. potions, "gem0"]));
        Assert.Equal(Code(ItemId.FullRejuvenationPotion), OutputOf([.. potions, "gem2"]));

        Assert.Equal(ItemId.RejuvenationPotion, CubeRecipes.RejuvenationFrom(new Item { Class = ItemId.ChippedSkull }));
        Assert.Equal(ItemId.FullRejuvenationPotion, CubeRecipes.RejuvenationFrom(new Item { Class = ItemId.Ruby }));
        Assert.Null(CubeRecipes.RejuvenationFrom(new Item { Class = ItemId.FlawedRuby }));

        var healing = Enumerable.Range(0, 3).Select(_ => new Item { Class = ItemId.MinorHealingPotion }).ToList();
        var mana = Enumerable.Range(0, 3).Select(_ => new Item { Class = ItemId.LightManaPotion }).ToList();
        var recipe = CubeRecipes.Rejuvenation(healing, mana, new Item { Class = ItemId.ChippedTopaz });
        Assert.Equal([.. Enumerable.Repeat(ItemId.MinorHealingPotion, 3), .. Enumerable.Repeat(ItemId.LightManaPotion, 3), ItemId.ChippedTopaz], recipe.Inputs);
        Assert.Equal(ItemId.RejuvenationPotion, recipe.Output);
        Assert.Throws<ArgumentException>(() => CubeRecipes.Rejuvenation(healing.Take(2).ToList(), mana, new Item { Class = ItemId.ChippedTopaz }));
        Assert.Throws<ArgumentException>(() => CubeRecipes.Rejuvenation(healing, mana, new Item { Class = ItemId.PerfectTopaz }));
    }
}
