using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Tests.Data;

public class SetBonusTests
{
    // A three-piece set: each piece's own bonus with two of the set worn (aprop1), the set's with two (PCode2a) and
    // three (PCode3a), and its full bonus.
    private static GameDatabase Database() => new(SyntheticGame.Files()
        .Add("data/global/excel/properties.txt",
            "code\t*Enabled\tfunc1\tstat1\tset1\tval1\n" +
            "res-fire\t1\t1\tfireresist\t\t\nhp\t1\t1\tmaxhp\t\t\nstr\t1\t1\tstrength\t\t\nlifesteal\t1\t1\tlifedrainmindam\t\t\nac\t1\t1\tarmorclass\t\t\n")
        .Add("data/global/excel/itemstatcost.txt", "Stat\t*ID\nstrength\t0\nmaxhp\t7\narmorclass\t31\nfireresist\t39\nlifedrainmindam\t60\n")
        .Add("data/global/excel/setitems.txt",
            "index\t*ID\tset\titem\tadd func\tprop1\tpar1\tmin1\tmax1\taprop1a\tapar1a\tamin1a\tamax1a\taprop2a\tapar2a\tamin2a\tamax2a\n" +
            "Steel Gage\t0\tComplete Steel\thgl\t2\tstr\t\t10\t10\tres-fire\t\t20\t20\t\t\t\t\n" +
            "Steel Wrap\t1\tComplete Steel\thbl\t2\thp\t\t20\t20\thp\t\t15\t15\tstr\t\t5\t5\n" +
            "Steel Guard\t2\tComplete Steel\ttow\t2\tstr\t\t1\t1\t\t\t\t\t\t\t\t\n" +
            "Lone Ring\t3\tOther Set\trin\t2\tstr\t\t1\t1\t\t\t\t\t\t\t\t\n")
        .Add("data/global/excel/sets.txt",
            "index\tname\tPCode2a\tPParam2a\tPMin2a\tPMax2a\tPCode3a\tPParam3a\tPMin3a\tPMax3a\tFCode1\tFParam1\tFMin1\tFMax1\n" +
            "Complete Steel\tComplete Steel\tlifesteal\t\t10\t10\tac\t\t100\t100\tres-fire\t\t12\t12\n"));

    private static int Sum(GameDatabase db, IEnumerable<int> worn, StatId stat) =>
        db.StatsOf(db.SetBonuses(worn)).Where(s => s.Id == stat).Sum(s => s.Value);

    [Fact]
    public void OnePiece_HasNoBonus()
    {
        Assert.Empty(Database().SetBonuses([0]));
    }

    [Fact]
    public void TwoPieces_GiveTheirTwoPieceBonuses_AndTheSets()
    {
        var db = Database();
        // Gage's aprop1 (fire 20), Wrap's aprop1 (life 15), the set's two-piece bonus (life steal 10).
        Assert.Equal(20, Sum(db, [0, 1], StatId.FireResist));
        Assert.Equal(15, Sum(db, [0, 1], StatId.MaxLife));
        Assert.Equal(10, Sum(db, [0, 1], StatId.LifeSteal));
        Assert.Equal(0, Sum(db, [0, 1], StatId.Defense));
    }

    [Fact]
    public void TheWholeSet_AddsTheThreePieceAndFullBonuses_AndAPieceCountsOnce()
    {
        var db = Database();
        Assert.Equal(100, Sum(db, [0, 1, 2], StatId.Defense));
        Assert.Equal(20 + 12, Sum(db, [0, 1, 2], StatId.FireResist)); // Gage's and the full set's
        Assert.Equal(5, Sum(db, [0, 1, 2], StatId.Strength)); // Wrap's aprop2, with three worn
        Assert.Equal(Sum(db, [0, 1], StatId.LifeSteal), Sum(db, [0, 0, 1], StatId.LifeSteal));
        Assert.Empty(db.SetBonuses([3])); // another set's lone piece
    }
}
