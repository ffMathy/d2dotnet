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
    public async Task The_monsters_as_far_off_as_one_shoots_from_are_in_the_context()
    {
        var game = new FakeGame { Player = FakeGame.Alive(AreaId.BloodMoor) with { Class = CharacterClass.Sorceress } };
        foreach (var (id, distance) in new[] { (1u, 40), (2u, 44), (3u, 60) })
            game.Monsters.Add(new Monster { Id = new UnitId(id), Class = MonsterId.Zombie, Position = new Point(100 + distance, 100), Stats = new StatList([new Stat(StatId.Life, 100)]) });
        await using var provider = TestHost.Over(game, s => s.AddSingleton<IActMap>(new Act1()).AddSingleton(FakeGame.NoCombatQueries(game.Reader)));

        var context = provider.GetRequiredService<SurvivalContextReader>().Read(game.Player);
        Assert.Equal([40, 44], context.EnemiesWithin(45).Select(m => (int)context.Position.DistanceTo(m.Position)));

        // Their life falling with only those about: something shoots, and the character gets out.
        var falling = context with { Vitals = null, Life = 12, LifeSeen = [new LifeReading(context.Now.AddSeconds(-1), 40), new LifeReading(context.Now, 12)] };
        Assert.Equal(SurvivalAction.LeaveGame, provider.GetRequiredService<ISurvivalPolicy>().Evaluate(falling).Action);
    }

    [Fact]
    public async Task Their_life_and_mana_are_read_in_points_with_the_game_s_forecast_of_the_potions_at_work()
    {
        var alive = FakeGame.Alive(AreaId.BloodMoor) with
        {
            Class = CharacterClass.Sorceress,
            Stats = new StatList([new Stat(StatId.Life, 300), new Stat(StatId.MaxLife, 700), new Stat(StatId.Mana, 50), new Stat(StatId.MaxMana, 240), new Stat(StatId.ReplenishLife, 7)]),
            BaseStats = new StatList([new Stat(StatId.ManaRecovery, 90)]),
        };
        var game = new FakeGame { Player = alive };
        await using var provider = TestHost.Over(game, s => s.AddSingleton<IActMap>(new Act1()).AddSingleton(FakeGame.NoCombatQueries(game.Reader)));

        var vitals = provider.GetRequiredService<SurvivalContextReader>().Read(alive).Vitals!.Value;
        Assert.Equal((300, 700, null), (vitals.LifePoints!.Value.Points, vitals.LifePoints.Value.Max, vitals.LifePoints.Value.Forecast)); // (7: their gear's)
        Assert.Equal((50, 240, 90), (vitals.ManaPoints!.Value.Points, vitals.ManaPoints.Value.Max, vitals.ManaPoints.Value.Forecast));
    }

    private sealed class Act1 : IActMap
    {
        public GeneratedAct Act => new() { Levels = [new MapLevel { Id = AreaId.BloodMoor }] };

        public GeneratedAct? KnownAct => Act;
    }
}
