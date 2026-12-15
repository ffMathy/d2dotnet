using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>The poison lengths read from monstats' El1Dur to El3Dur, as the survival check counts them.</summary>
public sealed class PoisonLengthTests
{
    [GoldenFact]
    public void The_Chaos_Sanctuarys_kinds_have_their_poison_lengths_by_difficulty()
    {
        var data = GoldenGame.Install!.Data;
        // (The Venom Lords, the Infector among them, hit with no poison by the tables: their name is the only poison about them.)
        foreach (var id in new[] { MonsterId.VenomLord, MonsterId.OblivionKnight, MonsterId.DoomKnight, MonsterId.StormCaster, MonsterId.Diablo })
            Assert.Equal([0, 0, 0], data.Monsters.Find(id)!.PoisonFrames);
        Assert.Equal([30, 33, 225], data.Monsters.Find(MonsterId.Andariel)!.PoisonFrames);
    }
}
