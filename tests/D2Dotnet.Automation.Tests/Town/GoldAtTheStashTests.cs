using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Town;

/// <summary>The walk to the stash for gold, made only for gold the shops cannot take from there by themselves.</summary>
public sealed class GoldAtTheStashTests
{
    [Theory]
    [InlineData(1_000, 40_000, 90_000, false)] // the personal tab pays
    [InlineData(1_000, 0, 90_000, true)]
    [InlineData(1_000, 2_000, 0, false)] // nothing to take out
    public async Task The_character_goes_to_the_stash_for_a_purchase_only_when_its_shared_pages_hold_what_the_character_lacks(int carried, int personal, int shared, bool goes)
    {
        var bank = new NoBank();
        var game = new FakeGame
        {
            Player = FakeGame.Alive(AreaId.RogueEncampment),
            Inventory = new Inventory { Gold = carried, StashGold = [personal, shared] },
        };
        await using var host = TestHost.Over(game, services => services.AddSingleton<IGameClock>(new FakeClock()).AddSingleton<IObjectUse>(bank));
        var gold = host.GetRequiredService<GoldService>();
        await gold.BringWithinReachAsync(host.GetRequiredService<GameUi>(), 5_000);
        Assert.Equal(goes ? 1 : 0, bank.Uses);
        await gold.StashGoldAsync(host.GetRequiredService<GameUi>());
        Assert.Equal(goes ? 2 : 0, bank.Uses);
    }

    private sealed class NoBank : IObjectUse
    {
        public int Uses { get; private set; }

        public Task<bool> UseObjectAsync(ObjectId objectClass, Func<bool>? until = null, UnitId? only = null, CancellationToken cancellationToken = default)
        {
            Uses++;
            return Task.FromResult(false);
        }
    }
}
