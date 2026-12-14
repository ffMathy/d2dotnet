using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Tests.Game;

/// <summary><see cref="MonsterMod"/> against monumod.txt, and <see cref="MonsterTraits"/> against the SampleBot's old rule.</summary>
public sealed class MonsterTraitsTests
{
    [Fact]
    public void MonsterMod_IsMonUModByItsIds()
    {
        var table = ExcelTable.Parse(File.ReadAllBytes(Path.Combine(Fixtures.LibD2ExcelDirectory, "MonUMod.txt")), "monumod.txt");
        var rows = table.Rows.Where(r => r["uniquemod"].Length > 0).Select(r => (Name: r["uniquemod"], Id: int.Parse(r["id"]))).ToList();

        Assert.Equal(rows.Select(r => r.Id).Order(), Enum.GetValues<MonsterMod>().Select(m => (int)m).Order());
        var byName = rows.ToDictionary(r => r.Name, r => (MonsterMod)r.Id);
        Assert.Equal(MonsterMod.MagicResistant, byName["resist"]);
        Assert.Equal(MonsterMod.FireEnchanted, byName["fire"]);
        Assert.Equal(MonsterMod.LightningEnchanted, byName["lightning"]);
        Assert.Equal(MonsterMod.ColdEnchanted, byName["cold"]);
        Assert.Equal(MonsterMod.Scarab, byName["scarab"]);
        Assert.Equal(MonsterMod.ManaBurn, byName["manahit"]);
        Assert.Equal(MonsterMod.Teleport, byName["teleport"]);
        Assert.Equal(MonsterMod.LightningDeath, byName["lightningdeath"]);
    }

    [Fact]
    public void Those_that_can_submerge_are_those_with_the_skill()
    {
        var table = ExcelTable.Parse(File.ReadAllBytes(Path.Combine(Fixtures.LibD2ExcelDirectory, "MonStats.txt")), "monstats.txt");
        var divers = table.Rows.Where(r => string.Equals(r["Skill1"], "Submerge", StringComparison.OrdinalIgnoreCase)).ToList();

        Assert.Equal(9, divers.Count);
        Assert.Equal(divers.Select(r => (MonsterId)int.Parse(r["hcIdx"])).Order(), Enum.GetValues<MonsterId>().Where(id => new Monster { Class = id }.CanSubmerge).Order());
        // Under the water no target; surfaced, one like any other.
        Assert.True(new Monster { Class = MonsterId.SlimePrince, Mode = 14 }.IsUntargetable);
        Assert.False(new Monster { Class = MonsterId.SlimePrince, Mode = 1 }.IsUntargetable);
        Assert.False(new Monster { Class = MonsterId.Zombie, Mode = 14 }.IsUntargetable);
    }

    // The SampleBot's Bot.ShocksWhenHit before it moved (stage 11), verbatim.
    private const int LightningEnchantedMod = 17, ScarabMod = 20;

    private static bool OldShocksWhenHit(Monster monster) =>
        monster.Mods.Contains(LightningEnchantedMod) || monster.Mods.Contains(ScarabMod)
        || monster.Class is MonsterId.DungSoldier or MonsterId.SandWarrior or MonsterId.Scarab or MonsterId.SteelWeevil
            or MonsterId.AlbinoRoach or MonsterId.Scarab2 or MonsterId.SteelWeevil2 or MonsterId.SteelWeevil3;

    [Fact]
    public void ShocksWhenHit_AnswersAsTheBotsOldRule_ForEveryClassAndModifiers()
    {
        int[][] mods = [[], [17], [20], [8], [9, 17], [26], [6, 20, 8]];
        foreach (var id in Enum.GetValues<MonsterId>())
        {
            foreach (var set in mods)
            {
                var monster = new Monster { Class = id, Mods = set };
                Assert.True(OldShocksWhenHit(monster) == monster.ShocksWhenHit(), $"{id} [{string.Join(", ", set)}]");
            }
        }

        Assert.True(new Monster { Class = MonsterId.FallenShaman, Mods = [(int)MonsterMod.LightningEnchanted] }.ShocksWhenHit());
        Assert.True(new Monster { Class = MonsterId.Scarab }.ShocksWhenHit());
        Assert.False(new Monster { Class = MonsterId.FallenShaman, Mods = [(int)MonsterMod.FireEnchanted] }.ShocksWhenHit());
        Assert.True(new Monster { Mods = [8, 25] }.HasMod(MonsterMod.ManaBurn));
    }
}
