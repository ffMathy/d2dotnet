using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.Tests.Steps;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Town;

/// <summary>A find or two read with the tome instead of a walk to Cain; Cain where the tome does not do it.</summary>
public sealed class IdentifyTests
{
    [Theory]
    [InlineData(20, true, 0)]
    [InlineData(0, true, 1)] // an empty tome
    [InlineData(20, false, 1)] // the clicks do nothing: Cain after all
    public async Task One_find_is_read_with_the_tome_and_at_Cain_only_when_it_is_not(int scrolls, bool works, int atCain)
    {
        var scene = new PanelScene();
        scene.Game.Menus = new OpenMenus { Inventory = true };
        scene.Game.Inventory = new Inventory
        {
            Items =
            [
                Carried(1, ItemId.TomeOfIdentify, ItemQuality.Normal, new Point(0, 0)) with { Stats = new StatList([new Stat(StatId.Quantity, scrolls)]) },
                Carried(2, ItemId.Ring, ItemQuality.Magic, new Point(4, 0)),
            ],
        };
        void Known() => scene.Change(new UnitId(2), i => i with { IsIdentified = true });
        scene.OnClick = (kind, _) =>
        {
            if (works && kind == "LeftClick")
                Known();
        };
        var cain = new Cain(Known);
        var service = TestHost.Over(scene.Game, s => s.AddSingleton<IGameClock>(scene.Clock).AddSingleton<IGameInput>(scene.Input).AddSingleton<INpcMenu>(cain).AddSingleton<IActMap>(new Fortress()))
            .GetRequiredService<IdentifyService>();
        await service.IdentifyAsync(scene.Ui);
        Assert.Equal(atCain, cain.Talks);
        Assert.True(scene.Game.Inventory.Items[1].IsIdentified);
    }

    private static Item Carried(uint id, ItemId item, ItemQuality quality, Point cell) => new()
    {
        Id = new UnitId(id), Class = item, Quality = quality, Location = ItemLocation.Inventory, Position = cell,
        Info = new ItemInfo(item, ItemKind.Misc, item.ToString(), "", "", "", "", "", "misc", 1, 1, 0, 0),
    };

    private sealed class Fortress : IActMap
    {
        public GeneratedAct Act => new() { Act = ActId.Act4, Levels = [new MapLevel { Id = AreaId.PandemoniumFortress, Bounds = new Rect(0, 0, 400, 400) }] };

        public GeneratedAct? KnownAct => Act;
    }

    private sealed class Cain(Action reads) : INpcMenu
    {
        public int Talks { get; private set; }

        public Task<bool> ChooseOptionUntilAsync(MonsterId npc, Func<CancellationToken, Task<bool>> done, double settle, int option, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> ChooseOptionByKeysAsync(MonsterId npc, Func<bool> done, double settle, int option, CancellationToken cancellationToken = default)
        {
            Assert.Equal(MonsterId.DeckardCain4, npc);
            Talks++;
            reads();
            return Task.FromResult(true);
        }
    }
}
