using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Survival;

/// <summary>What the survival check is given of the game: everything its policy asks about.</summary>
public sealed class SurvivalContextReaderTests
{
    [Fact]
    public void The_monsters_as_far_off_as_one_shoots_from_are_in_the_context()
    {
        var game = new FakeGame { Player = FakeGame.Alive(AreaId.BloodMoor) with { Class = CharacterClass.Sorceress } };
        foreach (var (id, distance) in new[] { (1u, 40), (2u, 44), (3u, 60) })
            game.Monsters.Add(new Monster { Id = new UnitId(id), Class = MonsterId.Zombie, Position = new Point(100 + distance, 100), Stats = new StatList([new Stat(StatId.Life, 100)]) });
        using var provider = TestHost.Over(game, s => s.AddSingleton<IActMap>(new Act1()).AddSingleton(FakeGame.NoCombatQueries(game.Reader)));

        var context = provider.GetRequiredService<SurvivalContextReader>().Read(game.Player);
        Assert.Equal([40, 44], context.EnemiesWithin(45).Select(m => (int)context.Position.DistanceTo(m.Position)));

        // Her life falling with only those about: something shoots, and she gets out.
        var falling = context with { Life = 12, LifeSeen = [new LifeReading(context.Now.AddSeconds(-1), 40), new LifeReading(context.Now, 12)] };
        Assert.Equal(SurvivalAction.LeaveGame, provider.GetRequiredService<ISurvivalPolicy>().Evaluate(falling).Action);
    }

    private sealed class Act1 : IActMap
    {
        public GeneratedAct Act => new() { Levels = [new MapLevel { Id = AreaId.BloodMoor }] };

        public GeneratedAct? KnownAct => Act;
    }
}
