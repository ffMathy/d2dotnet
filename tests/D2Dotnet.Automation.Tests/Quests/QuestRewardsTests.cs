using D2Dotnet.Automation.Quests;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Quests;

/// <summary>The rewards' talks, with room made first and what came checked, and the line of what still waits (<see cref="QuestRewards"/>).</summary>
public sealed class QuestRewardsTests
{
    private static (FakeQuestBot Bot, QuestServices Services, ListLogger Log) World()
    {
        var bot = new FakeQuestBot(AreaId.Harrogath);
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

    // (Anya's rare gift fell beside a full bag and was left lying, for three characters; run4116 21:56:54, 25 December 2026.)
    [Theory]
    [InlineData(MonsterId.Drehya, "2x4", "Drehya")]
    [InlineData(MonsterId.QualKehk, "3x1", "QualKehk")]
    public async Task A_full_bag_is_sold_and_stashed_before_the_giver_is_talked_to(MonsterId giver, string size, string name)
    {
        var (bot, services, _) = World();
        bot.FillBag();
        bot.OnVisit = bot.EmptyBag;

        await services.Rewards.TalkAsync(giver);

        Assert.Equal([$"MakeRoom {size}", $"Park for {size}", "Visit selling", $"MakeRoom {size}", $"TalkTo {name} 5"], bot.Calls);
    }

    // (Charms all over the bag: the shops make no room, and Malah gives no scroll without it; run4525 16:56:35.)
    [Theory]
    [InlineData(MonsterId.Malah, "2x2", "Malah")]
    [InlineData(MonsterId.Drehya, "2x4", "Drehya")]
    public async Task Charms_are_parked_before_the_giver_is_spoken_to_and_no_shop_is_visited(MonsterId giver, string size, string name)
    {
        var (bot, services, _) = World();
        bot.FillBag();
        bot.OnPark = bot.EmptyBag;

        await services.Rewards.TalkAsync(giver);

        Assert.Equal([$"MakeRoom {size}", $"Park for {size}", $"TalkTo {name} 5"], bot.Calls);
    }

    // (Two Grand Charms parked, the free cells apart from each other; run4666 10:57:30.)
    [Fact]
    public async Task What_stays_in_the_bag_is_moved_together_after_the_parking()
    {
        var (bot, services, _) = World();
        bot.FillBag();
        bot.OnPark = () => { };
        bot.OnVisit = () => bot.OnPark = bot.EmptyBag; // (the visit took the parked back: parked once more, right before the talk)

        await services.Rewards.TalkAsync(MonsterId.Drehya);

        Assert.Equal(["MakeRoom 2x4", "Park for 2x4", "MakeRoom 2x4", "Visit selling", "MakeRoom 2x4", "Park for 2x4", "TalkTo Drehya 5"], bot.Calls);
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
    public void The_line_says_what_waits_here_and_what_waits_in_the_other_difficulties()
    {
        var (bot, services, _) = World();
        Assert.Equal("Rewards waiting: none.", services.Rewards.Line());

        bot.SetQuest(QuestId.Act5SiegeOnHarrogath, QuestStatus.RewardPending);
        bot.SetQuest(QuestId.Act2RadamentsLair, QuestStatus.RewardPending);
        bot.Save = Saves.Of("Ayla").Waiting(Difficulty.Normal, QuestId.Act5SiegeOnHarrogath, QuestId.Act2RadamentsLair);
        Assert.Equal("Rewards waiting: Atma's reward for Radament's Lair, Larzuk's sockets (kept for a runeword's base).", services.Rewards.Line());

        bot.On = Difficulty.Nightmare;
        bot.SetQuest(QuestId.Act5SiegeOnHarrogath, QuestStatus.None);
        bot.SetQuest(QuestId.Act2RadamentsLair, QuestStatus.RewardGranted);
        Assert.Equal("Rewards waiting: none; in Normal: Atma's reward for Radament's Lair, Larzuk's sockets.", services.Rewards.Line());
    }

    [Fact]
    public void Each_reward_has_a_name_a_player_says()
    {
        foreach (var quest in TownNpcs.RewardGivers.Keys)
            Assert.DoesNotMatch("[0-9]|Drehya|Act", QuestRewards.NameOf(quest));
    }
}
