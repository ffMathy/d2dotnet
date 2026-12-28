using D2Dotnet.Automation.Town;

namespace D2Dotnet.Automation.Tests.Town;

/// <summary>When the town's healer is seen.</summary>
public sealed class HealInTownTests
{
    [Theory]
    [InlineData(100, 100, 100, false)]
    [InlineData(100, 100, null, false)] // no mercenary
    [InlineData(100, 100, 0, false)] // a dead one is hired again, not healed
    [InlineData(89, 100, 100, true)]
    [InlineData(100, 50, 100, true)]
    [InlineData(100, 100, 74, true)] // (at 15 % they drank what the trip had bought: run4337 11:03:11, 28 December 2026)
    [InlineData(100, 100, 75, false)]
    [InlineData(null, 100, 100, true)] // not known: seen to be sure
    public void The_healer_is_seen_for_the_character_and_for_the_mercenary(int? life, int? mana, int? mercenary, bool seen) =>
        Assert.Equal(seen, HealInTownHandler.Wanted(90, life, mana, mercenary));
}
