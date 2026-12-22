using D2Dotnet;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// Bot.Player() after stage 16 of the architecture's migration (the heartbeat and the cached state) against what it did before,
/// over every recorded moment: it returns the moment's player from one read of the game per call (each call still
/// reads afresh), notes the area the character came into and publishes it, and a dead player throws <c>Died</c> (now the
/// library's <see cref="CharacterDiedException"/>) with the same message, after a "died" key moment, unless the character is
/// being brought back to life. The old exception names are the library's types.
/// </summary>
public sealed class PlayerHeartbeatGoldenTests
{
    [Fact]
    public void TheOldExceptionNames_AreTheLibrarysInterrupts()
    {
        // (BotStopped, Died and, from stage 30, Stuck were the SampleBot's aliases until stage 69: Stuck was the
        // library's NavigationStuckException, which derives from the stop.)
        Assert.Equal(typeof(AutomationStoppedException), typeof(NavigationStuckException).BaseType);
        Assert.Equal($"Died in {AreaId.BloodMoor} at {new Point(1, 2)}.", new CharacterDiedException(AreaId.BloodMoor, new Point(1, 2)).Message);
    }

    [GoldenFact]
    public void Player_ReadsOnceACall_AndNotesTheArea_OverEveryMoment()
    {
        foreach (var moment in GoldenMoments.All)
        {
            var test = GoldenServices.At(moment);
            var entered = new List<AreaEntered>();
            test.Get<AutomationEventBus>().Subscribe<AreaEntered>(entered.Add);
            test.Get<D2Dotnet.Automation.Survival.SurvivalCheck>().ChecksAtBeats = false; // (its decision reads them once more)
            var dead = (moment.Player.GetStat(StatId.Life) ?? 0) == 0;
            if (dead)
            {
                Assert.Throws<CharacterDiedException>(() => test.Player());
                continue;
            }

            var player = test.Player();
            Assert.Same(moment.Player, player);
            Assert.Equal(1, test.Source.Reads["MainPlayer"]);
            Assert.Equal(moment.Player.Area, test.Get<AreaArrivalGuard>().LastArea);
            Assert.Equal([new AreaEntered(moment.Player.Area)], entered);

            // A second call reads again (the player replayed may have changed between), and enters nothing new.
            test.Source.Player = moment.Player with { Position = new Point(moment.Player.Position.X + 1, moment.Player.Position.Y) };
            Assert.Equal(moment.Player.Position.X + 1, test.Player().Position.X);
            Assert.Equal(2, test.Source.Reads["MainPlayer"]);
            Assert.Single(entered);
        }
    }

    [GoldenFact]
    public void Player_WhenDead_ThrowsDiedAfterTheMoment_UnlessComingBack()
    {
        var moment = GoldenMoments.All[0];
        var test = GoldenServices.At(moment);
        var seen = new List<AutomationEvent>();
        test.Get<AutomationEventBus>().Subscribe<AutomationEvent>(seen.Add);
        var player = moment.Player;
        test.Source.Player = player with { Stats = StatList.Empty, BaseStats = StatList.Empty };
        var died = Assert.Throws<CharacterDiedException>(() => test.Player());
        Assert.Equal($"Died in {player.Area} at {player.Position}.", died.Message);
        Assert.Equal((player.Area, player.Position), (died.Area, died.Position));
        Assert.Equal([new CharacterDied(player.Area, player.Position)], seen);

        test.Get<DeathGuard>().Suspended = true;
        Assert.Equal(player.Area, test.Player().Area);
    }

    [GoldenFact]
    public void Player_WithoutAGame_StopsAsBefore()
    {
        var test = GoldenServices.At(GoldenMoments.All[0]);
        test.Source.Player = null;
        // (A null in the source falls back to the moment's player: a moment with none stands for no game.)
        test.Source.Moment = test.Source.Moment with { Snapshot = test.Source.Moment.Snapshot with { Player = null } };
        // (Its own kind of stop since a1ad0ef6: a game that ends under a beat ends the beat, and leaving a game no longer
        // stops the bot.)
        var stop = Assert.Throws<NotInGameException>(() => test.Player());
        Assert.Equal("Not in a game any more.", stop.Message);
    }

    [GoldenFact]
    public void Proof_WithoutATrail_TakesNothing()
    {
        var test = GoldenServices.At(GoldenMoments.All[0]);
        var moments = new List<KeyMoment>();
        test.Get<AutomationEventBus>().Subscribe<KeyMoment>(moments.Add);
        test.Get<ProofTrail>().Proof("Duriel dead");
        test.Get<ProofTrail>().Proof("", log: false);
        Assert.Equal([new KeyMoment("Duriel dead"), new KeyMoment("", false)], moments);
        Assert.Null(test.Get<ProofTrail>().Folder);
    }
}
