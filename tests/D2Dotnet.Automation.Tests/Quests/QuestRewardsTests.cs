using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Quests;

/// <summary>The rewards' talks, with room made first and what came checked, and the line of what still waits (<see cref="QuestRewards"/>).</summary>
public sealed class QuestRewardsTests
{

    private static (FakeQuestBot Bot, QuestServices Services, ListLogger Log) World(DataFolder? folder = null)
    {
        var bot = new FakeQuestBot(AreaId.Harrogath) { Folder = folder };
        bot.RecordsMakeRoom = true;
        var log = new ListLogger();
        return (bot, bot.Services(log), log);
    }

    [Fact]
    public async Task Qual_Kehk_s_three_runes_have_room_and_the_one_at_their_feet_is_picked_up()
    {
        var (bot, services, log) = World();
        bot.Carry(ItemId.TalRune);
        bot.OnTalk = _ =>
        {
            bot.Carry(ItemId.TalRune);
            bot.Carry(ItemId.RalRune);
            bot.DropOnGround(ItemId.OrtRune, bot.Player().Position);
        };

        await services.Rewards.TalkAsync(MonsterId.QualKehk);

        Assert.Equal(["MakeRoom 3x1", "TalkTo QualKehk 5", "PickUpNearby 10"], bot.Calls);
        Assert.True(bot.HasItem(ItemId.OrtRune));
        Assert.Equal(["Qual-Kehk gave TalRune, RalRune, OrtRune."], log.Lines);
        Assert.Empty(bot.Clock.Waits);
    }

    [Fact]
    public async Task Malah_s_scroll_has_room_and_a_giver_of_no_item_is_only_talked_to()
    {
        var (bot, services, log) = World();

        await services.Rewards.TalkAsync(MonsterId.Malah);
        await services.Rewards.TalkAsync(MonsterId.Atma);

        Assert.Equal(["MakeRoom 2x2", "TalkTo Malah 5", "TalkTo Atma 5"], bot.Calls);
        Assert.Equal(["Malah gave nothing."], log.Lines);
    }

    [Fact]
    public async Task An_item_that_falls_to_the_ground_all_the_same_is_picked_up()
    {
        var (bot, services, log) = World();
        bot.OnTalk = _ => bot.DropOnGround(ItemId.MalahsPotion, bot.Player().Position);

        await services.Rewards.TakeFromAsync(MonsterId.Malah, ItemId.MalahsPotion);

        Assert.Equal(["MakeRoom 1x1", "TalkTo Malah 5", "PickUpNearby 10"], bot.Calls);
        Assert.True(bot.HasItem(ItemId.MalahsPotion));
        Assert.Equal(["Malah gave MalahsPotion."], log.Lines);
    }

    [Fact]
    public void The_line_says_what_waits_here_and_what_waited_in_the_other_difficulties()
    {
        var path = Path.Combine(Path.GetTempPath(), "D2Dotnet-rewards", Guid.NewGuid().ToString("N"));
        try
        {
            var (bot, services, _) = World(new DataFolder(path));
            Assert.Equal("Rewards waiting: none.", services.Rewards.Line());

            bot.SetQuest(QuestId.Act5SiegeOnHarrogath, QuestStatus.RewardPending);
            bot.SetQuest(QuestId.Act2RadamentsLair, QuestStatus.RewardPending);
            Assert.Equal("Rewards waiting: Atma's reward for Radament's Lair, Larzuk's sockets (kept for a runeword's base).", services.Rewards.Line());

            bot.On = Difficulty.Nightmare;
            bot.SetQuest(QuestId.Act5SiegeOnHarrogath, QuestStatus.None);
            bot.SetQuest(QuestId.Act2RadamentsLair, QuestStatus.RewardGranted);
            Assert.Equal("Rewards waiting: none; in Normal: Atma's reward for Radament's Lair, Larzuk's sockets.", services.Rewards.Line());
        }
        finally
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public void Each_reward_has_a_name_a_player_says()
    {
        foreach (var quest in TownNpcs.RewardGivers.Keys)
            Assert.DoesNotMatch("[0-9]|Drehya|Act", QuestRewards.NameOf(quest));
    }
}
