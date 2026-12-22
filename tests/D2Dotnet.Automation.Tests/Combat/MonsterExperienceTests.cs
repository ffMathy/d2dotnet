using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Xunit;

namespace D2Dotnet.Automation.Tests.Combat;

/// <summary>
/// What a kill gives, by the game's tables and the rules of Maxroll's experience page and the D2R Experience Calculations
/// reference (read 2026-12-14). Nothing of it asks for their class: every class's experience is counted the same.
/// </summary>
public class MonsterExperienceTests
{
    [Theory]
    [InlineData(65, 65, 1)]
    [InlineData(65, 60, 1)]
    [InlineData(65, 59, 207 / 256.0)]
    [InlineData(65, 57, 110 / 256.0)]
    [InlineData(65, 55, 13 / 256.0)]
    [InlineData(65, 30, 13 / 256.0)]
    [InlineData(40, 50, 0.8)]
    [InlineData(24, 50, 5 / 256.0)]
    [InlineData(12, 18, 225 / 256.0)]
    public void The_gap_between_the_levels_leaves_this_share(int character, int monster, double share) =>
        Assert.Equal(share, MonsterExperience.GapShare(character, monster), 6);

    [Fact]
    public void A_champion_or_a_unique_is_worth_it_where_the_rest_is_not()
    {
        // Level 65 in Nightmare's Durance of Hate, monsters of 55: a twentieth; the uniques there stand at 58.
        Assert.True(MonsterExperience.Worth(MonsterType.Normal, 55, 65) < 0.06);
        Assert.Equal(3 * 110 / 256.0, MonsterExperience.Worth(MonsterType.Champion, 55, 65), 6);
        Assert.Equal(5 * 159 / 256.0, MonsterExperience.Worth(MonsterType.Unique, 55, 65), 6);
        Assert.Equal(MonsterExperience.Worth(MonsterType.Unique, 55, 65), MonsterExperience.Worth(MonsterType.Minion, 55, 65));
    }

    [GoldenFact]
    public void The_tables_give_the_rest()
    {
        var gives = new MonsterExperience(GoldenGame.Install!.Data);
        // monstats.txt's 100% of monlvl.txt's 9,477 for level 56, in Nightmare; a twentieth of it ten levels above.
        Assert.Equal(9477, gives.Of(MonsterId.DoomKnight, MonsterType.Normal, Difficulty.Nightmare, 56, 60), 0);
        Assert.Equal(9477 * 13 / 256.0, gives.Of(MonsterId.DoomKnight, MonsterType.Normal, Difficulty.Nightmare, 56, 66), 0);
        // A boss keeps their own level, wherever they stand.
        Assert.Equal(62, gives.LevelOf(MonsterId.Diablo, MonsterType.Normal, Difficulty.Nightmare, 58));
        Assert.Equal(61, gives.LevelOf(MonsterId.DoomKnight, MonsterType.Unique, Difficulty.Nightmare, 58));
        Assert.Equal(1, gives.LateShare(69));
        Assert.Equal(976 / 1024.0, gives.LateShare(70), 6);
    }
}
