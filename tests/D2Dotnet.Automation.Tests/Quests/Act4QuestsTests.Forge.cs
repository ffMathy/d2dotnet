using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Quests.Act4;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Quests;

// The Hellforge's reward, safe against what comes between the last blow and the pick-up.
public sealed partial class Act4QuestsTests
{
    private sealed class RoomMaker(FakeQuestBot bot) : IRoomMaker
    {
        public Task MakeRoomForAsync(int width, int height, bool dropKept = false, bool keepPotions = false, CancellationToken cancellationToken = default)
        {
            bot.Calls.Add($"MakeRoom {width}x{height}");
            return Task.CompletedTask;
        }

        public Item? GivenUpFor(int width, int height, bool dropKept = false, bool keepPotions = false) => null;
    }

    [Fact]
    public async Task Before_the_forge_is_struck_the_monsters_about_are_fought_and_room_is_made_for_its_reward()
    {
        var (bot, _, _) = World();
        ForgeWorld(bot);
        bot.Carry(ItemId.MephistosSoulstone);
        bot.Room = new RoomMaker(bot);
        var fight = bot.OnFight!;
        bot.OnFight = range =>
        {
            fight(range);
            if (range == 30 && bot.Worn() == ItemId.HellforgeHammer)
                bot.Put("Monsters", new List<Monster>());
        };
        bot.OnWield = () => bot.Put("Monsters", new List<Monster> { Unit(MonsterId.Balrog, Forge) });

        await new HellsForge(bot.Services(new ListLogger())).RunAsync(Context);

        var from = bot.Calls.IndexOf("WearInHand HellforgeHammer");
        Assert.Equal(["FightNearby 30", "TopUpMana 50", "MakeRoom 4x2", "StrikeObject HellForge"], bot.Calls.Skip(from + 1).Take(4));
    }

    [Fact]
    public async Task Hurt_she_heals_before_the_forge_is_smashed_not_after()
    {
        var (bot, services, _) = World();
        ForgeWorld(bot);
        bot.Carry(ItemId.MephistosSoulstone);
        bot.OnWield = () => bot.Put("MainPlayer", bot.Player() with { Stats = new StatList([new Stat(StatId.Life, 50), new Stat(StatId.MaxLife, 100)]) });

        await Assert.ThrowsAsync<NeedTownException>(() => new HellsForge(services).RunAsync(Context));

        Assert.DoesNotContain("StrikeObject HellForge", bot.Calls);
        Assert.Null(services.Acts.Owed.Drop);
    }

    [Fact]
    public async Task Back_from_town_with_the_stone_on_the_forge_it_is_struck_though_Cain_has_none()
    {
        var (bot, services, _) = World();
        ForgeWorld(bot);
        bot.Show(new GameObject { Id = new UnitId(80), Class = ObjectId.HellForge, Position = Forge, Mode = 2 });

        var quest = new HellsForge(services);
        await quest.RunAsync(Context);

        Assert.DoesNotContain("UseObject HellForge", bot.Calls);
        Assert.True(quest.IsDone(Context));
    }

    [Fact]
    public async Task Interrupted_while_the_souls_rise_she_goes_back_for_the_forge_s_reward()
    {
        var (bot, services, log) = World();
        ForgeWorld(bot);
        bot.Carry(ItemId.MephistosSoulstone);
        var strike = bot.OnUse!;
        bot.OnUse = used =>
        {
            strike(used);
            if (bot.ReadItems().Any(i => i.Class == ItemId.LemRune))
                throw new NeedTownException("no potions left");
        };

        await Assert.ThrowsAsync<NeedTownException>(() => new HellsForge(services).RunAsync(Context));
        Assert.Equal(new OwedDrop("the Hellforge", AreaId.RiverOfFlame, Forge), services.Acts.Owed.Drop);

        bot.OnFight = null;
        bot.MoveTo(AreaId.PandemoniumFortress);
        await services.BossLoot.GoBackAsync();

        Assert.True(bot.HasItem(ItemId.LemRune));
        Assert.Contains("Looted the Hellforge: 1 thing taken (LemRune), 0 left.", log.Lines);
    }

    [Fact]
    public async Task A_rune_lying_there_before_the_strike_is_not_the_reward()
    {
        var (bot, services, _) = World();
        ForgeWorld(bot);
        bot.Carry(ItemId.MephistosSoulstone);
        var strike = bot.OnUse!;
        bot.OnUse = used =>
        {
            strike(used);
            bot.SetItemsTo(bot.ReadItems().Where(i => i.Class != ItemId.LemRune).ToList());
        };
        bot.OnWield = () => bot.DropOnGround(ItemId.ElRune, Forge);
        bot.Clock.OnWait = () =>
        {
            if (bot.Clock.Waits.Count(w => w == "HellForgeQuest.Reward") == 3)
                bot.DropOnGround(ItemId.LemRune, Forge);
        };

        await new HellsForge(services).RunAsync(Context);

        Assert.True(bot.HasItem(ItemId.LemRune));
    }
}
