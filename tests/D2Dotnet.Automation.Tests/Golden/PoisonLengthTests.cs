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
