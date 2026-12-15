using D2Dotnet.Automation.Quests;
using D2Dotnet.Game;
using Xunit;

namespace D2Dotnet.Automation.Tests.Quests;

// "Always only open seals when all monsters have been cleared around it": what is still about an object that calls a
// boss, and so has to be killed before it is opened (run2782: Doom Knights stood by Lord De Seis's seal when it opened).
public sealed class ClearBeforeCallingTests
{
    private static Monster At(int id, int x, int y, MonsterId kind = MonsterId.DoomKnight, int life = 100) => new()
    {
        Id = new UnitId((uint)id), Class = kind, Position = new Point(x, y),
        Stats = new StatList([new Stat(StatId.Life, Monster.FullLife * life / 100)]),
    };

    [Fact]
    public void ThoseAboutTheSealAndWhereItsBossComesOutAreLeft()
    {
        Point seal = new(100, 100), lair = new(140, 100);
        var left = QuestServices.LeftAbout([At(1, 110, 100), At(2, 160, 100), At(3, 100, 160), At(4, 110, 100, life: 0)], [seal, lair], null);
        Assert.Equal([1u, 2u], left.Select(m => m.Id.Value));
    }

    [Fact]
    public void WhatTheObjectCallsItselfIsNotCleared()
    {
        var left = QuestServices.LeftAbout([At(1, 105, 100, MonsterId.Diablo), At(2, 106, 100)], [new Point(100, 100)], m => m.Class == MonsterId.Diablo);
        Assert.Equal([2u], left.Select(m => m.Id.Value));
    }
}
