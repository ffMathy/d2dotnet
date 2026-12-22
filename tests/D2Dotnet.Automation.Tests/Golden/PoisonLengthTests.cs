using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>The poison lengths read from monstats' El1Dur to El3Dur, as the survival check counts them.</summary>
public sealed class PoisonLengthTests
{
    [GoldenFact]
    public void The_Chaos_Sanctuarys_kinds_have_their_poison_lengths_by_difficulty()
    {
        var data = GoldenGame.Install!.Data;
        // (The Oblivion Knights' skills poison for 14 s, Andariel's for 32 s; the Venom Lords, the Infector among them, not at all.)
        foreach (var id in new[] { MonsterId.VenomLord, MonsterId.DoomKnight, MonsterId.StormCaster, MonsterId.Diablo })
            Assert.Equal(default, data.Monsters.Find(id)!.PoisonFrames);
        Assert.Equal(new PoisonFrames(350, 350, 350), data.Monsters.Find(MonsterId.OblivionKnight)!.PoisonFrames);
        Assert.Equal(new PoisonFrames(800, 800, 800), data.Monsters.Find(MonsterId.Andariel)!.PoisonFrames);
    }
}

/// <summary>The poisons' drain a second, as the survival check counts it beside their length.</summary>
public sealed class PoisonDrainTests
{
    [GoldenFact]
    public void The_poisons_drain_a_second_is_read_from_the_tables()
    {
        var data = GoldenGame.Install!.Data;
        var strength = new MonsterStrength(data);
        var level = data.Levels.Find(AreaId.ChaosSanctuary)!.MonsterLevelIn(Difficulty.Nightmare);
        var knight = strength.Of(MonsterId.OblivionKnight, Difficulty.Nightmare, level, MonsterType.Normal)!.PoisonPerSecond;
        var andariel = strength.Of(MonsterId.Andariel, Difficulty.Nightmare, 0, MonsterType.Normal)!.PoisonPerSecond;
        Assert.InRange(knight, 6.5, 7); // (6.84 a second, before their resistance)
        Assert.InRange(andariel, 15.5, 16); // (15.8)
        Assert.Equal(0, strength.Of(MonsterId.DoomKnight, Difficulty.Nightmare, level, MonsterType.Normal)!.PoisonPerSecond);
    }
}
