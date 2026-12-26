using D2Dotnet.Automation.Farming;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>The smith of an easier difficulty who always has a weapon their attack is cast with, by the game's own tables.</summary>
public sealed class LowerDifficultyWeaponsTests
{
    private static GameDatabase Data => GoldenGame.Install!.Data;

    // An Amazon's javelins and bow, and a Barbarian's axe: whichever class asks.
    [GoldenTheory]
    [InlineData(CharacterClass.Amazon, "jave", Difficulty.Nightmare)]
    [InlineData(CharacterClass.Amazon, "jave", Difficulty.Hell)]
    [InlineData(CharacterClass.Amazon, "bow", Difficulty.Nightmare)]
    [InlineData(CharacterClass.Barbarian, "axe", Difficulty.Nightmare)]
    public void Charsi_in_Normal_always_has_one(CharacterClass of, string type, Difficulty here)
    {
        var found = LowerDifficultyWeapons.SmithFor(Data, Character(of, 118, 128), [type], here);
        Assert.Equal((Difficulty.Normal, MonsterId.Charsi), (found!.Value.Where, found.Value.Town.Smith));
    }

    [GoldenFact]
    public void Nobody_is_asked_from_Normal_for_a_type_no_smith_always_has_or_for_what_is_too_heavy()
    {
        Assert.Null(LowerDifficultyWeapons.SmithFor(Data, Character(CharacterClass.Amazon, 118, 128), ["jave"], Difficulty.Normal));
        Assert.Null(LowerDifficultyWeapons.SmithFor(Data, Character(CharacterClass.Amazon, 118, 128), ["ajav"], Difficulty.Nightmare));
        Assert.Null(LowerDifficultyWeapons.SmithFor(Data, Character(CharacterClass.Amazon, 0, 0), ["bow"], Difficulty.Nightmare));
    }

    private static MainPlayer Character(CharacterClass of, int strength, int dexterity) => new()
    {
        Class = of, IsMainPlayer = true, Name = "Ayla", Area = AreaId.RogueEncampment,
        Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.Level, 38)]),
        BaseStats = new StatList([new Stat(StatId.Level, 38), new Stat(StatId.Strength, strength), new Stat(StatId.Dexterity, dexterity)]),
    };
}
