using D2Dotnet.Data;

namespace D2Dotnet.Tests.Data;

/// <summary><see cref="TreasureClassOdds"/> over libd2's classic treasureclassex.txt (the Countess's rune classes).</summary>
public sealed class TreasureClassOddsTests
{
    private static readonly Lazy<GameDatabase> _db = new(() => new GameDatabase(Fixtures.LibD2Files));

    private static double Chance(string treasureClass, string code) =>
        _db.Value.TreasureClassOdds.Chances(treasureClass).GetValueOrDefault(_db.Value.FindItem(code)!.Id);

    // At least one in three picks, each with the chance p.
    private static double InThree(double p) => 1 - Math.Pow(1 - p, 3);

    [Fact]
    public void NormalCountess_DropsUpToRal_ByTheWeights()
    {
        // "Countess Rune": three picks of "Runes 4" (El to Ral, each pair or the class below).
        Assert.Equal(InThree(0.05), Chance("Countess Rune", "r01"), 9);
        Assert.Equal(InThree(1 / 6.0), Chance("Countess Rune", "r08"), 9);
        Assert.Equal(0, Chance("Countess Rune", "r09"));
    }

    [Fact]
    public void NightmareAndHell_ReachIoAndIst()
    {
        Assert.True(Chance("Countess Rune (N)", "r16") > 0);
        Assert.Equal(0, Chance("Countess Rune (N)", "r17"));
        Assert.True(Chance("Countess Rune (H)", "r24") > 0);
        Assert.Equal(0, Chance("Countess Rune (H)", "r25"));
    }

    [Fact]
    public void CountessChance_NamesTheDifficultysClass()
    {
        var odds = _db.Value.TreasureClassOdds;
        var ral = _db.Value.FindItem("r08")!.Id;

        Assert.Equal("Countess Rune (N)", TreasureClassOdds.CountessRune(Difficulty.Nightmare));
        Assert.Equal(Chance("Countess Rune", "r08"), odds.CountessChance(ral, Difficulty.Normal));
        Assert.Equal(Chance("Countess Rune (H)", "r08"), odds.CountessChance(ral, Difficulty.Hell));
    }

    [Fact]
    public void AnUnknownClass_HasNoChances() => Assert.Empty(_db.Value.TreasureClassOdds.Chances("No such class"));
}
