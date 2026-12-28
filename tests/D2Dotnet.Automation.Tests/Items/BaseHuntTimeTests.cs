using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>When the next round of every town's shops for a runeword's base is due: kept for each character and difficulty.</summary>
public sealed class BaseHuntTimeTests
{
    private static readonly DateTime Due = new(2026, 12, 14, 12, 30, 0, DateTimeKind.Utc);

    [Fact]
    public void One_character_s_round_holds_back_no_other_s_nor_their_own_on_the_next_difficulty()
    {
        var (game, act) = (new FakeGame { Player = FakeGame.Alive(AreaId.RogueEncampment) with { Name = "Ayla" } }, new TownAct());
        var hunter = Hunter(game, act);
        Assert.Equal(DateTime.MinValue, hunter.NextHunt);
        hunter.NextHunt = Due;

        game.Player = game.Player with { Name = "Bram" };
        Assert.Equal(DateTime.MinValue, hunter.NextHunt);
        game.Player = game.Player with { Name = "Ayla" };
        act.Difficulty = Difficulty.Nightmare;
        Assert.Equal(DateTime.MinValue, hunter.NextHunt);
        act.Difficulty = Difficulty.Normal;
        Assert.Equal(Due, hunter.NextHunt);
    }

    private BaseHunter Hunter(FakeGame game, IActMap act) =>
        TestHost.Over(game, s => s.AddSingleton(act)).GetRequiredService<BaseHunter>();

    private sealed class TownAct : IActMap
    {
        public Difficulty Difficulty { get; set; } = Difficulty.Normal;

        public GeneratedAct Act => new() { Difficulty = Difficulty, Levels = [new MapLevel { Id = AreaId.RogueEncampment }] };

        public GeneratedAct? KnownAct => Act;
    }
}
