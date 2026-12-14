using D2Dotnet.Automation.Activities;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Goals;

// What an area whose ordinary monsters are too low is gone through for: its packs with a champion or a unique.
public sealed class LeaderPacksFoundTests
{
    private static Monster One(uint id, MonsterType type, int x, int life, MonsterId kind = MonsterId.Mauler) => new()
    {
        Id = new UnitId(id), Class = kind, Type = type, Position = new Point(x, 100), Mode = life > 0 ? 1u : 12u,
        Stats = new StatList([new Stat(StatId.Life, life * 32768 / 100)]),
    };

    [Fact]
    public void A_unique_with_its_minions_is_one_pack_and_so_are_champions_together()
    {
        var found = new LeaderPacksFound();
        found.See([One(1, MonsterType.Unique, 100, 100), One(2, MonsterType.Minion, 102, 100), One(3, MonsterType.Normal, 103, 100)]);
        found.See([One(4, MonsterType.Champion, 200, 100, MonsterId.Cadaver), One(5, MonsterType.Champion, 204, 100, MonsterId.Cadaver), One(1, MonsterType.Unique, 160, 50)]);
        Assert.Equal(2, found.Count);
        found.See([One(6, MonsterType.Champion, 400, 100, MonsterId.Cadaver), One(7, MonsterType.SuperUnique, 400, 100)]);
        Assert.Equal(3, found.Count);
    }

    [Fact]
    public void They_are_all_dead_only_with_the_minions()
    {
        var found = new LeaderPacksFound();
        found.See([One(1, MonsterType.Unique, 100, 100), One(2, MonsterType.Minion, 102, 100)]);
        Assert.False(found.AllDead);
        found.See([One(1, MonsterType.Unique, 100, 0)]);
        Assert.False(found.AllDead);
        found.See([One(2, MonsterType.Minion, 102, 0), One(3, MonsterType.Normal, 103, 100)]);
        Assert.True(found.AllDead);
        Assert.Equal(1, found.Count);
    }
}
