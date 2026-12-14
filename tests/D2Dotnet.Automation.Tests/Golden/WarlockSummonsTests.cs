using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// Stage 11: <see cref="Monster.IsPet"/> holds the Warlock's summons. Which monsters they are comes from the installed
/// game's tables (Reign of the Warlock is not in the test fixtures): skills.txt's <c>summon</c> column of the Warlock's
/// summoning skills names a monstats.txt row, which must be a pet.
/// </summary>
public sealed class WarlockSummonsTests
{
    [GoldenFact]
    public void TheWarlocksSummons_ArePets()
    {
        var files = GoldenGame.Install!.Files;
        var skills = ExcelTable.Parse(files.ReadFile("data/global/excel/skills.txt")!, "skills.txt");
        var monsters = ExcelTable.Parse(files.ReadFile("data/global/excel/monstats.txt")!, "monstats.txt");
        // monstats.txt game rows: the Expansion divider is not counted (as MonsterId numbers them).
        var rows = monsters.Rows.Where(r => r["Id"].Length > 0 && r["Id"] != "Expansion").Select(r => r["Id"]).ToList();

        var summons = new List<(string Skill, string Monster, MonsterId Id)>();
        foreach (var skill in new[] { SkillId.SummonGoatman, SkillId.SummonTainted, SkillId.SummonDefiler })
        {
            var row = skills.Rows.Single(r => r["*Id"] == ((int)skill).ToString());
            var monster = row["summon"];
            summons.Add((row["skill"], monster, (MonsterId)rows.IndexOf(monster)));
        }

        Assert.All(summons, s => Assert.True(new Monster { Class = s.Id }.IsPet, $"{s.Skill} summons {s.Monster}, row {(int)s.Id} ({s.Id}), not a pet."));
        Assert.Equal([MonsterId.WarlockGoatman, MonsterId.WarlockTainted, MonsterId.WarlockDefiler], summons.Select(s => s.Id));
    }
}
