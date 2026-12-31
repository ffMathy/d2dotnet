using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Quests.Act3;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Tests.Quests;

/// <summary>
/// Stage 56 of the architecture's migration: Act 3's quests in the library (Quests.Act3: Khalim's eye, brain, heart and flail, theirs
/// will transmuted and the Compelling Orb, the Blackened Temple through the CouncilTactic, Lam Esen's Tome, the Blade of
/// the Old Religion, the Golden Bird, the Guardian with the MephistoMoatTactic, the Hell Gate), each step the old quest's,
/// over a <see cref="FakeGameState"/> the fake bot reads and answers each step in.
/// </summary>
public sealed class Act3QuestsTests
{
    private static readonly ActivityContext Context = new(new ActivityReporter());

    // The moat's spots (MephistoMoatTactic: a fixed map).
    private static readonly Point Stand = new(17610, 8094);
    private static readonly Point Bait = new(17563, 8072);

    [Fact]
    public async Task Khalim_s_eye_is_fetched_from_whichever_Khalim_chest_the_level_places()
    {
        var (bot, services, log) = World(AreaId.KurastDocks);
        bot.Presets[ObjectId.KhalimChest2] = new Point(1200, 1300);
        bot.Drops[ObjectId.KhalimChest2] = ItemId.KhalimsEye;
        var quest = new FetchKhalimsEye(services);

        Assert.False(quest.IsDone(Context));
        Assert.Equal(QuestId.Act3KhalimsWill, quest.Quest);
        Assert.Equal("Khalim's Eye", quest.Title);
        await quest.RunAsync(Context);

        Assert.Equal(
        [
            "KeepQuestItem KhalimsEye", "TravelTo SpiderCavern", "KeepQuestItem KhalimsEye", "WalkTo (1200, 1300) within 8", "FightNearby 25",
            "Proof at the KhalimChest2", "UseObject KhalimChest2", "PickUpNearby 8", "Proof got the KhalimsEye",
        ], bot.Calls);
        Assert.Equal(
            ["Act3KhalimsWill: the KhalimsEye from the KhalimChest2 in SpiderCavern.", "Act3KhalimsWill: got the KhalimsEye."], log.Lines);
        Assert.True(quest.IsDone(Context));
    }

    [Fact]
    public async Task A_level_without_a_Khalim_chest_is_stuck_and_the_brain_and_heart_go_to_their_levels()
    {
        var (_, services, _) = World(AreaId.KurastDocks);

        var none = await Assert.ThrowsAsync<NavigationStuckException>(async () => await new FetchKhalimsBrain(services).RunAsync(Context));

        Assert.Equal("FlayerDungeonLevel3 has no KhalimChest1.", none.Message);
        var (heartBot, heartServices, _) = World(AreaId.KurastDocks);
        await Assert.ThrowsAsync<NavigationStuckException>(async () => await new FetchKhalimsHeart(heartServices).RunAsync(Context));
        Assert.Contains("TravelTo SewersLevel2Act3", heartBot.Calls);
    }

    [Fact]
    public void Khalim_s_parts_are_wanted_until_carried_the_will_made_or_the_orb_smashed()
    {
        var (bot, services, _) = World(AreaId.KurastDocks);
        Assert.False(new FetchKhalimsBrain(services).IsDone(Context));
        Assert.False(new KhalimsFlail(services, new CouncilTactic(services)).IsDone(Context));

        bot.Carry(ItemId.KhalimsBrain);
        Assert.True(new FetchKhalimsBrain(services).IsDone(Context));
        Assert.False(new FetchKhalimsHeart(services).IsDone(Context));

        var (made, madeServices, _) = World(AreaId.KurastDocks);
        made.Carry(ItemId.KhalimsWill);
        Assert.True(KhalimsWillProgress.WillMade(madeServices));
        Assert.False(KhalimsWillProgress.OrbSmashed(madeServices));
        Assert.True(new FetchKhalimsHeart(madeServices).IsDone(Context));
        Assert.True(new TransmuteKhalimsWill(madeServices).IsDone(Context));
        Assert.False(new CompellingOrb(madeServices).IsDone(Context));

        var (smashed, smashedServices, _) = World(AreaId.KurastDocks);
        smashed.SetQuest(QuestId.Act3KhalimsWill, QuestStatus.RewardGranted);
        Assert.True(KhalimsWillProgress.OrbSmashed(smashedServices));
        Assert.True(new FetchKhalimsEye(smashedServices).IsDone(Context));
        Assert.True(new KhalimsFlail(smashedServices, new CouncilTactic(smashedServices)).IsDone(Context));
        Assert.True(new CompellingOrb(smashedServices).IsDone(Context));
    }

    [Fact]
    public async Task Khalim_s_flail_is_fought_for_round_the_temple_a_portal_left_standing_when_the_council_is_near()
    {
        var (bot, services, log) = World(AreaId.KurastDocks);
        CouncilWorld(bot);
        var quest = new KhalimsFlail(services, new CouncilTactic(services));

        await quest.RunAsync(Context);

        Assert.Equal(
        [
            // (Stopped at the temple's edge once they are in sight, never walked on in among them: 17 December 2026.)
            "KeepQuestItem KhalimsFlail", "TravelTo Travincal",
            // (What stands before the temple first: 27 December 2026. The walk of this world ends at the orb, past the second stop.)
            "WalkTo (1300, 1300) within 110", "FightNearbyWorth 35",
            "WalkTo (1300, 1300) within 40", "OpenPortalHere",
            "FightNearbyWorth 40", "PickUpNearby 30", "PickUpNearby 40", "Proof got Khalim's Flail",
        ], bot.Calls);
        Assert.Equal(
        [
            "Khalim's Will: the flail from the High Council at Travincal.", "The High Council near: a town portal left standing for the fight.",
            "Khalim's Will: got Khalim's Flail.",
        ], log.Lines);
        Assert.True(quest.IsDone(Context));
        Assert.Equal("Khalim's Flail", quest.Title);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(3, false)] // a pack about: they would come back to it alone
    public async Task The_mercenary_is_fetched_before_the_council_is_met(int about, bool fetched)
    {
        var (bot, services, _) = World(AreaId.KurastDocks);
        CouncilWorld(bot);
        // (Those about stand where the character does, at the temple's edge.)
        bot.Put("Monsters", Enumerable.Range(0, about).Select(i => Unit(MonsterId.Zealot, new Point(1300 + i, 1300), MonsterType.Normal, id: 900u + (uint)i)).ToList());
        bot.BringBack = "their mercenary is dead";
        var quest = new KhalimsFlail(services, new CouncilTactic(services));

        var town = await Record.ExceptionAsync(async () => await quest.RunAsync(Context));

        Assert.Equal(fetched, town is NeedTownException { Errand: true, Message: "their mercenary is dead; the High Council is next" });
    }

    [Fact]
    public async Task The_mercenary_is_fetched_between_two_rounds_once_the_pack_about_is_dead()
    {
        var (bot, services, _) = World(AreaId.KurastDocks);
        CouncilWorld(bot);
        List<Monster> Zealots(int count) => [.. Enumerable.Range(0, count).Select(i => Unit(MonsterId.Zealot, new Point(1300 + i, 1300), MonsterType.Normal, id: 900u + (uint)i))];
        var geleb = Unit(MonsterId.CouncilMember2, new Point(1310, 1310), MonsterType.SuperUnique, id: 21);
        bot.Put("Monsters", new List<Monster>([geleb, .. Zealots(3)]));
        var rounds = 0;
        bot.OnFight = range =>
        {
            if (range >= 40 && ++rounds == 2)
                bot.Put("Monsters", new List<Monster>([geleb]));
        };
        bot.BringBack = "their mercenary is dead";

        var town = await Assert.ThrowsAsync<NeedTownException>(async () => await new KhalimsFlail(services, new CouncilTactic(services)).RunAsync(Context));

        Assert.True(town.Errand);
        Assert.Equal(2, rounds);
    }

    [Fact]
    public async Task The_council_s_members_are_followed_one_by_one_and_no_flail_is_stuck()
    {
        var (bot, services, _) = World(AreaId.Travincal);
        bot.Presets[ObjectId.CompellingOrb] = new Point(1300, 1300);
        // (One wandered off: never dies, nothing drops.)
        bot.Put("Monsters", new List<Monster> { Unit(MonsterId.CouncilMember, new Point(1400, 1400), MonsterType.SuperUnique) });

        var stuck = await Assert.ThrowsAsync<NavigationStuckException>(async () => await new KhalimsFlail(services, new CouncilTactic(services)).RunAsync(Context));

        Assert.Equal("No Khalim's Flail after the council.", stuck.Message);
        // (Not near at first: no portal; six rounds, each after the nearest member.)
        Assert.DoesNotContain("OpenPortalHere", bot.Calls);
        Assert.Equal(6, bot.Calls.Count(c => c == "FightNearbyWorth 40"));
        // (Into the fight's reach, then right up to it: each round after that found no fight from where the character stood.)
        Assert.Equal([30, 10, 10, 10, 10, 10], bot.Calls.Where(c => c.StartsWith("WalkTo (1400, 1400) within ", StringComparison.Ordinal))
            .Select(c => int.Parse(c["WalkTo (1400, 1400) within ".Length..], System.Globalization.CultureInfo.InvariantCulture)));
    }

    // (Geleb Flamefinger, immune to fire and to lightning in Hell: a quarter of each blast of the dead hurts them.)
    [Fact]
    public void The_nearest_of_the_council_that_only_the_dead_hurt_is_fought_with_them()
    {
        static Monster One(uint id, MonsterId kind, int x, int life) =>
            Unit(kind, new Point(x, 100), id: id) with { Stats = new StatList([new Stat(StatId.Life, Monster.FullLife * life / 100)]) };
        Monster[] about = [One(1, MonsterId.CouncilMember, 101, 100), One(2, MonsterId.CouncilMember2, 120, 90), One(3, MonsterId.CouncilMember2, 110, 90), One(4, MonsterId.CouncilMember2, 104, 0),
            One(5, MonsterId.Zombie, 102, 100)];
        Assert.Equal(3u, CouncilTactic.ForTheDead(new Point(100, 100), about, m => m.Id.Value != 1)!.Id.Value);
        Assert.Null(CouncilTactic.ForTheDead(new Point(100, 100), about, _ => false));
    }

    // (The nearest alone, and four at 16 to 44 % were healed while others were gone up to: run4232 07:46:27, 27 December 2026.)
    [GoldenFact]
    public async Task The_next_member_gone_up_to_is_one_the_character_can_hurt_and_the_wounded_one_of_those()
    {
        var (bot, services, _) = World(AreaId.Travincal);
        (bot.Database, bot.On, bot.FireHurtsUpTo, bot.Profile) = (GoldenGame.Install!.Data, Difficulty.Hell, 99, Profiles.FireSorceress);
        CouncilWorld(bot);
        bot.StandAt(new Point(1300, 1300));
        Monster At(MonsterId kind, int x, uint id, int life) => Unit(kind, new Point(x, 1300), MonsterType.Minion, id) with { Stats = new StatList([new Stat(StatId.Life, Monster.FullLife * life / 100)]) };
        var rounds = 0;
        bot.OnFight = _ => { if (rounds++ == 0) bot.Put("Monsters", new List<Monster> { At(MonsterId.CouncilMember, 1322, 21, 30), At(MonsterId.CouncilMember2, 1325, 22, 90), At(MonsterId.CouncilMember2, 1331, 23, 20) }); };

        await new CouncilTactic(services).FightUntilAsync(() => rounds > 1);

        Assert.Contains(bot.Calls, c => c.StartsWith("WalkTo (1331, 1300)", StringComparison.Ordinal));
        // (And gone up to at once: the others heal it while it is waited for.)
        Assert.DoesNotContain(bot.Clock.Waits, w => w.Contains("CouncilTactic.Come", StringComparison.Ordinal));
        Assert.DoesNotContain(bot.Calls, c => c.StartsWith("WalkTo (1322, 1300)", StringComparison.Ordinal) || c.StartsWith("WalkTo (1325, 1300)", StringComparison.Ordinal));
    }

    // (Of thirty waits for one of the council to come twenty-two ran out with nobody coming: run4355 to run4360, 28 December 2026.)
    [Theory]
    [InlineData(1, 0.6)] // it stands
    [InlineData(15, 2)] // it runs, and is let come
    public async Task One_of_the_council_is_let_come_only_while_one_is_on_the_way(uint mode, double seconds)
    {
        var (bot, services, _) = World(AreaId.Travincal);
        bot.Profile = Profiles.FireSorceress;
        CouncilWorld(bot);
        bot.StandAt(new Point(1300, 1300));
        bot.Put("Monsters", new List<Monster> { Unit(MonsterId.CouncilMember, new Point(1334, 1300), id: 21) with { Mode = mode } });
        var (rounds, from, took) = (0, 0L, TimeSpan.Zero);
        bot.OnFight = _ =>
        {
            if (rounds++ == 0)
                from = bot.Clock.Time.GetTimestamp();
            else if (rounds == 2)
                took = bot.Clock.Time.GetElapsedTime(from);
        };

        await new CouncilTactic(services).FightUntilAsync(() => rounds > 1);

        Assert.Contains("CouncilTactic.Come", bot.Clock.Waits);
        Assert.InRange(took.TotalSeconds, seconds, seconds + 0.2);
    }

    // (Ismail Vilehand, immune to fire in Hell, for one whose skills are all fire. Any monster left for the mercenary was enough before, and the character farmed gold with the whole council to fight: run4221
    // 05:24:11, 27 December 2026.)
    [GoldenTheory]
    [InlineData(true, false, true)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    public async Task The_mercenary_is_needed_for_the_council_once_only_immune_members_are_left(bool dead, bool another, bool needed)
    {
        var (bot, services, _) = World(AreaId.Travincal);
        (bot.Database, bot.On, bot.FireHurtsUpTo, bot.Profile) = (GoldenGame.Install!.Data, Difficulty.Hell, 99, Profiles.FireSorceress);
        CouncilWorld(bot);
        var ismail = Unit(MonsterId.CouncilMember, new Point(1290, 1310), MonsterType.SuperUnique, id: 22);
        var left = another ? new List<Monster> { ismail, Unit(MonsterId.CouncilMember3, new Point(1300, 1310), id: 23) } : [ismail];
        bot.OnFight = _ => bot.Put("Monsters", left);
        bot.Mercenary.MercenaryDead = dead;
        await new CouncilTactic(services).FightUntilAsync(() => false);
        Assert.Equal((needed, needed), (bot.Mercenary.BossNeedsThem, bot.Mercenary.NeededAgainstImmunes));
    }

    // (Opened for the first one seen, it stood 43 steps behind when four of them closed in: run4355 14:35:09-14:37:49, 28 December 2026.)
    [Theory]
    [InlineData(40, 1400, 2)]
    [InlineData(10, 1400, 1)]
    [InlineData(40, 1345, 1)] // one of them beside the character
    public async Task The_portal_comes_along_with_the_fight_while_none_of_the_council_is_beside_the_character(int on, int member, int portals)
    {
        var (bot, services, _) = World(AreaId.Travincal);
        CouncilWorld(bot);
        bot.StandAt(new Point(1300, 1300));
        var rounds = 0;
        bot.OnFight = _ =>
        {
            if (rounds++ > 0)
                return;
            bot.StandAt(new Point(1300 + on, 1300));
            bot.Put("Monsters", new List<Monster> { Unit(MonsterId.CouncilMember, new Point(member, 1300), id: 21) });
        };

        await new CouncilTactic(services).FightUntilAsync(() => rounds > 1);

        Assert.Equal(portals, bot.Calls.Count(c => c == "OpenPortalHere"));
    }

    // (The way up to them and the fight at its end were one round, the portal 45 and 51 steps behind: run4358 16:21:03 and 16:23:12, 28 December 2026.)
    [Fact]
    public async Task One_who_walks_opens_the_portal_anew_before_the_fight_at_the_end_of_the_way_up_to_the_next()
    {
        var (bot, services, _) = World(AreaId.Travincal);
        CouncilWorld(bot);
        bot.StandAt(new Point(1300, 1300));
        var rounds = 0;
        bot.OnFight = _ =>
        {
            rounds++;
            if (rounds == 1)
                bot.Put("Monsters", new List<Monster> { Unit(MonsterId.CouncilMember, new Point(1400, 1300), id: 21) });
        };

        // (The walk ends where it is told to: 30 of the 100 steps on.)
        bot.OnWalk = () =>
        {
            if (rounds != 1)
                return;
            bot.StandAt(new Point(1320, 1300));
            Assert.False(bot.WalkUntil!());
            bot.StandAt(new Point(1330, 1300));
            Assert.True(bot.WalkUntil!());
        };

        await new CouncilTactic(services).FightUntilAsync(() => rounds > 2);

        var calls = bot.Calls.ToList();
        var second = calls.LastIndexOf("OpenPortalHere");
        Assert.True(second > calls.IndexOf("OpenPortalHere"), string.Join("; ", calls));
        Assert.True(second < calls.LastIndexOf("FightNearbyWorth 40"), string.Join("; ", calls));
    }

    // (63 steps from it twenty seconds after it was opened, by the fights alone: run4358 16:25:35-16:25:56, 28 December 2026.)
    [Theory]
    [InlineData(1330, 1400, false)]
    [InlineData(1320, 1400, true)]
    [InlineData(1330, 1335, true)] // one of them beside the character: fought on
    public async Task On_foot_no_other_fight_is_begun_once_the_portal_is_due(int at, int member, bool worth)
    {
        var (bot, services, _) = World(AreaId.Travincal);
        CouncilWorld(bot);
        bot.StandAt(new Point(1300, 1300));
        var asked = false;
        bot.OnFight = _ =>
        {
            if (bot.Worth is not { } worthIt || asked)
                return;
            bot.StandAt(new Point(at, 1300));
            var next = Unit(MonsterId.CouncilMember, new Point(member, 1300), id: 21);
            bot.Put("Monsters", new List<Monster> { next });
            Assert.Equal(worth, worthIt(next));
            asked = true;
        };

        await new CouncilTactic(services).FightUntilAsync(() => asked);

        Assert.True(asked);
    }

    // (All of Travincal was gone through for one last seen 16 steps away: run4026 21:07:12-21:09:30, 24 December 2026.)
    [Fact]
    public async Task A_council_member_out_of_sight_is_looked_for_where_it_was_last_seen()
    {
        var (bot, services, log) = World(AreaId.Travincal);
        CouncilWorld(bot);
        var away = Unit(MonsterId.CouncilMember3, new Point(1360, 1300), id: 23);
        services.Sightings.Read([away, Unit(MonsterId.CouncilMember, new Point(3000, 3000), id: 24)]); // (24: in the Durance)

        await new CouncilTactic(services).FightUntilAsync(() => false);

        Assert.Single(bot.Calls, c => c.StartsWith("WalkTo (1360, 1300)", StringComparison.Ordinal));
        Assert.True(bot.Calls.ToList().FindIndex(c => c.StartsWith("WalkTo (1360, 1300)", StringComparison.Ordinal))
            < bot.Calls.ToList().FindIndex(c => c.StartsWith("Explore", StringComparison.Ordinal)));
        Assert.Contains(log.Lines, l => l.Contains("is alive still, last seen", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_council_without_the_orb_s_temple_is_stuck()
    {
        var (bot, services, _) = World(AreaId.Travincal);

        var stuck = await Assert.ThrowsAsync<NavigationStuckException>(async () => await new CouncilTactic(services).FightUntilAsync(() => false));

        Assert.Equal("Travincal has no Compelling Orb.", stuck.Message);
    }

    [Fact]
    public async Task The_council_tactic_holds_in_Travincal_and_fights_until_the_boss_is_down()
    {
        var (bot, services, _) = World(AreaId.Travincal);
        CouncilWorld(bot);
        var tactic = new CouncilTactic(services);
        var ismail = new BossContext(m => m.Class == MonsterId.CouncilMember, "Ismail Vilehand", bot.Player());

        Assert.Equal(20, tactic.Priority);
        Assert.True(tactic.CanUse(ismail));
        Assert.False(tactic.CanUse(new BossContext(_ => true, "Mephisto", bot.Player() with { Area = AreaId.DuranceOfHateLevel3 })));
        Assert.True(await tactic.FightAsync(ismail));
    }

    [Fact]
    public async Task A_council_member_never_seen_is_not_taken_for_killed()
    {
        var (bot, services, _) = World(AreaId.Travincal);
        CouncilWorld(bot);

        Assert.False(await new CouncilTactic(services).FightAsync(new BossContext(m => m.Class == MonsterId.Mephisto, "Mephisto", bot.Player())));
    }

    [Fact]
    public async Task The_Blackened_Temple_is_the_council_then_Cain_when_the_log_has_not_moved_on()
    {
        var (bot, services, log) = World(AreaId.KurastDocks);
        CouncilWorld(bot);
        bot.OnTalk = npc => bot.SetQuest(QuestId.Act3TheBlackenedTemple, npc == MonsterId.DeckardCain3 ? QuestStatus.RewardPending : QuestStatus.None);
        var quest = new BlackenedTemple(services, new CouncilTactic(services));

        Assert.Equal([MonsterId.DeckardCain3], quest.RewardGivers);
        await quest.RunAsync(Context);

        Assert.Equal("The Blackened Temple: the High Council at Travincal.", log.Lines[0]);
        Assert.Equal(["TravelTo KurastDocks", "TalkTo DeckardCain3 6", "ProofQuestLog Act3TheBlackenedTemple (RewardPending)"], bot.Calls.TakeLast(3));
        Assert.True(quest.IsDone(Context));
    }

    // (The log moves on only at Cain: run4026 21:04:22-21:10:16, 24 December 2026.)
    [Fact]
    public async Task With_all_of_the_council_dead_Cain_is_told_and_Travincal_searched_only_when_that_did_not_count()
    {
        var (bot, services, _) = World(AreaId.KurastDocks);
        CouncilWorld(bot);
        bot.OnFight = _ =>
        {
            bot.Put("Corpses", bot.ReadMonsters().Concat(services.ReadCorpses()).ToList());
            bot.Put("Monsters", new List<Monster>());
        };
        var quest = new BlackenedTemple(services, new CouncilTactic(services));

        await quest.RunAsync(Context);
        Assert.DoesNotContain(bot.Calls, c => c.StartsWith("Explore", StringComparison.Ordinal));
        Assert.Contains("TalkTo DeckardCain3 6", bot.Calls);

        await quest.RunAsync(Context);
        Assert.Contains(bot.Calls, c => c.StartsWith("Explore", StringComparison.Ordinal));
    }

    // (Cain gone to with six of them round the character: run4229 07:06:50, 27 December 2026.)
    [Fact]
    public async Task With_one_of_the_council_alive_Cain_is_not_gone_to_and_rounds_that_hurt_it_go_on()
    {
        var (bot, services, _) = World(AreaId.KurastDocks);
        CouncilWorld(bot);
        var (fights, life) = (0, 100);
        bot.OnFight = range =>
        {
            if (range < 40)
                return;
            fights++;
            life = Math.Max(20, life - 10);
            bot.Put("Monsters", new List<Monster> { Unit(MonsterId.CouncilMember, new Point(1310, 1310), MonsterType.SuperUnique, id: 21) with { Stats = new StatList([new Stat(StatId.Life, Monster.FullLife * life / 100)]) } });
        };

        await new BlackenedTemple(services, new CouncilTactic(services)).RunAsync(Context);

        Assert.DoesNotContain(bot.Calls, c => c.StartsWith("TalkTo", StringComparison.Ordinal));
        Assert.InRange(fights, 13, 16); // (eight that hurt it, then six that did not)
    }

    // (Hopped clear at 49 % life, and back beside the member in the same second: run4230 07:32:27, 27 December 2026.)
    [Theory]
    [InlineData(1310, false)] // one of them beside the character: no wait there
    [InlineData(1330, true)]
    public async Task Hurt_and_clear_of_the_council_the_potion_heals_before_the_next_is_walked_up_to_and_nothing_is_picked_up_beside_them(int memberX, bool waits)
    {
        var (bot, services, _) = World(AreaId.Travincal);
        CouncilWorld(bot);
        bot.StandAt(new Point(1300, 1300));
        bot.OnFight = _ =>
        {
            bot.Put("Monsters", new List<Monster> { Unit(MonsterId.CouncilMember, new Point(memberX, 1300), MonsterType.SuperUnique, id: 21) });
            bot.Put("MainPlayer", bot.Player() with { States = [StateId.HealthPotion], Stats = new StatList([new Stat(StatId.Life, 49 << 8), new Stat(StatId.MaxLife, 100 << 8)]) });
        };
        var ended = false;
        bot.Clock.OnWait = () => ended = true;

        await new CouncilTactic(services).FightUntilAsync(() => ended);

        Assert.Equal(waits, bot.Clock.Waits.Contains("CouncilTactic.Healed"));
        Assert.DoesNotContain(bot.Calls, c => c.StartsWith("PickUp", StringComparison.Ordinal));
    }

    // (Hop by hop in among five who were on their way out: run4231 07:35:08, 27 December 2026.)
    [Theory]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)] // it stays where it is: gone up to
    [InlineData(false, true, true)] // at arm's length: gone up to at once
    public async Task Who_fights_from_afar_lets_the_council_come_before_going_up_to_one(bool fromAfar, bool comes, bool walks)
    {
        var (bot, services, _) = World(AreaId.Travincal);
        CouncilWorld(bot);
        bot.Profile = fromAfar ? Profiles.FireSorceress : Profiles.WarCryBarb;
        bot.StandAt(new Point(1300, 1300));
        bot.Ground = new MapGrid(new MapLevel { Id = AreaId.Travincal, Bounds = new Rect(250, 250, 20, 20), Collision = new CollisionMap(100, 100, new ushort[100 * 100]) });
        void At(int x) => bot.Put("Monsters", new List<Monster> { Unit(MonsterId.CouncilMember, new Point(x, 1300), MonsterType.SuperUnique, id: 21) });
        var rounds = 0;
        bot.OnFight = _ =>
        {
            if (rounds++ == 0)
                At(1330);
        };
        bot.Clock.OnWait = () =>
        {
            if (comes)
                At(1315);
        };

        await new CouncilTactic(services).FightUntilAsync(() => rounds > 1);

        Assert.Equal(walks, bot.Calls.Any(c => c.StartsWith("WalkTo (1330, 1300)", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task The_Blackened_Temple_done_at_the_council_needs_no_Cain()
    {
        var (bot, services, _) = World(AreaId.KurastDocks);
        CouncilWorld(bot);
        bot.OnFight = _ =>
        {
            bot.Put("Monsters", new List<Monster>());
            bot.SetQuest(QuestId.Act3TheBlackenedTemple, QuestStatus.PrimaryGoalCompleted);
        };

        await new BlackenedTemple(services, new CouncilTactic(services)).RunAsync(Context);

        Assert.DoesNotContain(bot.Calls, c => c.StartsWith("TalkTo", StringComparison.Ordinal));
        Assert.Equal("ProofQuestLog Act3TheBlackenedTemple (PrimaryGoalCompleted)", bot.Calls[^1]);
    }

    [Fact]
    public async Task Khalim_s_Will_is_the_four_parts_transmuted_in_town()
    {
        var (bot, services, log) = World(AreaId.Travincal);
        foreach (var part in new[] { ItemId.KhalimsEye, ItemId.KhalimsBrain, ItemId.KhalimsHeart, ItemId.KhalimsFlail })
            bot.Carry(part);
        var quest = new TransmuteKhalimsWill(services);

        Assert.False(quest.IsDone(Context));
        await quest.RunAsync(Context);

        Assert.Equal(["TravelTo KurastDocks", "Transmute KhalimsFlail, KhalimsEye, KhalimsBrain, KhalimsHeart into KhalimsWill", "Proof Khalim's Will"],
            bot.Calls);
        Assert.Equal(["Khalim's Will: the four parts into the cube.", "Khalim's Will is made."], log.Lines);
        Assert.True(quest.IsDone(Context));
        Assert.Equal("Khalim's Will", quest.Title);
    }

    [Fact]
    public async Task The_Compelling_Orb_is_smashed_with_the_will_in_hand_and_their_weapon_worn_again()
    {
        var (bot, services, log) = World(AreaId.KurastDocks);
        bot.Presets[ObjectId.CompellingOrb] = new Point(1300, 1300);
        bot.Wear(new UnitId(7), ItemId.ShortSword);
        bot.Carry(ItemId.KhalimsWill);
        bot.OnUse = used =>
        {
            if (used == ObjectId.CompellingOrb && bot.Worn() == ItemId.KhalimsWill)
                bot.SetQuest(QuestId.Act3KhalimsWill, QuestStatus.PrimaryGoalCompleted);
        };
        var quest = new CompellingOrb(services);

        Assert.False(quest.IsDone(Context));
        await quest.RunAsync(Context);

        Assert.Equal(
        [
            "TravelTo Travincal", "WalkTo (1300, 1300) within 6", "FightNearby 25", "WearInHand KhalimsWill", "StrikeObject CompellingOrb",
            "ProofQuestLog after the orb (PrimaryGoalCompleted)", "WearOldWeapon KhalimsWill 7",
        ], bot.Calls);
        Assert.Equal(["Khalim's Will: to the Compelling Orb.", "The Compelling Orb is smashed."], log.Lines);
        Assert.Equal(ItemId.ShortSword, bot.Worn());
        Assert.Empty(bot.Clock.Waits);
        Assert.True(quest.IsDone(Context));
    }

    // (Hell's High Council stood between Ysmira and Mephisto, game after game; run4236 08:42:56-08:43:59, 27 December 2026.)
    // (And with those that would not be led off beside it, not a blow was struck: run4237 08:54:25.)
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_character_who_can_hop_smashes_the_orb_with_the_council_led_off_or_not_and_changes_weapons_in_a_new_game(bool follow)
    {
        var (bot, services, log) = World(AreaId.KurastDocks);
        CouncilWorld(bot);
        var orb = bot.Presets[ObjectId.CompellingOrb];
        bot.Put("Monsters", Enumerable.Range(0, 5).Select(i => Unit(MonsterId.CouncilMember, new Point(orb.X + i % 3, orb.Y + 2 + i / 3), id: (uint)(500 + i)) with
        {
            Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
        }).ToList());
        bot.Wear(new UnitId(7), ItemId.ShortSword);
        bot.Carry(ItemId.KhalimsWill);
        bot.Lead = new D2Dotnet.Automation.Combat.LeadOff(new D2Dotnet.Automation.World.MonsterQueries(bot.Reader, bot.Database, bot, new Lazy<D2Dotnet.Automation.World.IHurtCheck>(() => bot)), bot.Heart, bot,
            new Mover(bot) { Hops = true }, new Diagnostics.TellingReporter(), bot.Clock);
        bot.OnWalkWithoutFighting = () => bot.StandAt(bot.Calls[^1].EndsWith("within 4", StringComparison.Ordinal) ? orb : new Point(orb.X + 19, orb.Y + 19));
        bot.Clock.OnWait = () =>
        {
            var me = bot.Player().Position;
            bot.Put("Monsters", bot.ReadMonsters().Select(m => !follow || m.Position.DistanceTo(me) <= 2 ? m
                : m with { Position = new Point(m.Position.X + Math.Sign(me.X - m.Position.X), m.Position.Y + Math.Sign(me.Y - m.Position.Y)) }).ToList());
        };
        bot.OnUse = used =>
        {
            if (used == ObjectId.CompellingOrb && bot.Worn() == ItemId.KhalimsWill)
                bot.SetQuest(QuestId.Act3KhalimsWill, QuestStatus.PrimaryGoalCompleted);
        };

        await new CompellingOrb(bot.Services(log)).RunAsync(Context);

        Assert.DoesNotContain(bot.Calls, c => c.StartsWith("FightNearby", StringComparison.Ordinal));
        var order = new[] { "WearInHand KhalimsWill", "StrikeObject CompellingOrb", "NewGame", "WearOldWeapon KhalimsWill 7" }.Select(c => bot.Calls.ToList().IndexOf(c)).ToList();
        Assert.DoesNotContain(-1, order);
        Assert.Equal(order.Order(), order);
        Assert.Equal(ItemId.ShortSword, bot.Worn());
    }

    // (Five visits fought, the three left that lightning does not hurt healed again each time: run4459 21:02:35-21:05:33, 29 December 2026.)
    [Theory]
    [InlineData(100, true)]
    [InlineData(70, false)] // too hurt for the run: fought for, as before
    public async Task One_who_walks_runs_to_the_orb_past_the_council_with_the_will_in_hand(int life, bool runs)
    {
        var (bot, _, log) = World(AreaId.Travincal);
        CouncilWorld(bot);
        bot.OnFight = _ => { };
        var orb = bot.Presets[ObjectId.CompellingOrb];
        bot.StandAt(new Point(orb.X + 35, orb.Y)); // (one stretch of a run)
        bot.Put("MainPlayer", bot.Player() with { Stats = new StatList([new Stat(StatId.Life, life << 8), new Stat(StatId.MaxLife, 100 << 8)]) });
        bot.Wear(new UnitId(7), ItemId.ShortSword);
        bot.Carry(ItemId.KhalimsWill);
        var ran = 0;
        bot.Past = new D2Dotnet.Automation.Navigation.RunPast(bot.Heart, RecordingBus.Of(command =>
        {
            if (command is not D2Dotnet.Automation.Navigation.WalkTo { Fight: false })
                return;
            ran++;
            bot.StandAt(orb);
        }), _ => true, _ => Task.CompletedTask);
        bot.OnUse = used =>
        {
            if (used == ObjectId.CompellingOrb && bot.Worn() == ItemId.KhalimsWill)
                bot.SetQuest(QuestId.Act3KhalimsWill, QuestStatus.PrimaryGoalCompleted);
        };
        var services = bot.Services(log);

        await new CompellingOrb(services) { Council = new CouncilTactic(services) }.RunAsync(Context);

        Assert.Equal(runs ? 1 : 0, ran);
        Assert.Equal(runs, bot.Calls.Contains("NewGame"));
        Assert.Equal(!runs, bot.Calls.Contains("FightNearby 25"));
        Assert.True(bot.Calls.ToList().IndexOf("WearInHand KhalimsWill") < bot.Calls.ToList().IndexOf("TravelTo Travincal"));
        Assert.Contains("The Compelling Orb is smashed.", log.Lines);
        Assert.Equal(ItemId.ShortSword, bot.Worn());
    }

    // (One hop from the open stairs at 100 % life, and a fight with the Council instead: run4238 09:03:58, 27 December 2026.)
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_character_who_can_hop_goes_down_to_Mephisto_past_the_council_until_the_waypoint_below_is_there(bool waypoint)
    {
        var (bot, services, _) = World(AreaId.KurastDocks);
        CouncilWorld(bot);
        if (waypoint)
            bot.Have.Add(AreaId.DuranceOfHateLevel2);
        bot.Lead = new D2Dotnet.Automation.Combat.LeadOff(new D2Dotnet.Automation.World.MonsterQueries(bot.Reader, bot.Database, bot, new Lazy<D2Dotnet.Automation.World.IHurtCheck>(() => bot)), bot.Heart, bot,
            new Mover(bot) { Hops = true }, new Diagnostics.TellingReporter(), bot.Clock);

        try
        {
            await new TheGuardian(bot.Services(new ListLogger()), Moat(services, bot)).RunAsync(Context);
        }
        catch (NavigationStuckException)
        {
            // (No Mephisto in this world: the way down is what is looked at.)
        }

        Assert.Equal(waypoint ? [] : ["TravelTo Travincal", "TravelTo DuranceOfHateLevel1"], bot.Calls.Take(2).Where(c => c is "TravelTo Travincal" or "TravelTo DuranceOfHateLevel1"));
    }

    // (Five new games in six minutes, all of the Council alive again in each: run4353 14:22:30-14:26:16, 28 December 2026.)
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task A_character_who_walks_fights_the_council_on_the_way_to_Mephisto_with_a_portal_standing_until_a_way_below_is_there(bool waypoint, bool portal)
    {
        var (bot, services, _) = World(AreaId.KurastDocks);
        CouncilWorld(bot);
        if (waypoint)
            bot.Have.Add(AreaId.DuranceOfHateLevel2);
        if (portal)
            bot.PortalTo = AreaId.DuranceOfHateLevel1;

        try
        {
            await new TheGuardian(services, Moat(services, bot)).RunAsync(Context);
        }
        catch (NavigationStuckException)
        {
            // (No Mephisto in this world: the way down is what is looked at.)
        }

        var order = new[] { "TravelTo Travincal", "OpenPortalHere", "FightNearbyWorth 40", "TravelTo DuranceOfHateLevel3" }.Select(c => bot.Calls.ToList().IndexOf(c)).ToList();
        // (Out of the game at 46 % life in the Durance with no portal in sight, and the council to fight again: run4358 16:18:38, 28 December 2026.)
        string[] marked = ["BehindABoss DuranceOfHateLevel2", "BehindABoss DuranceOfHateLevel3"];
        Assert.Equal(waypoint || portal ? marked : [.. marked, "BehindABoss Travincal", "BehindABoss DuranceOfHateLevel1"],
            bot.Calls.Where(c => c.StartsWith("BehindABoss", StringComparison.Ordinal)));
        if (waypoint || portal)
        {
            Assert.Equal([-1, -1], order.Take(3).Where((_, i) => i != 1));
            return;
        }

        Assert.DoesNotContain(-1, order);
        Assert.Equal(order.Order(), order);
    }

    // (Every visit to the High Council took one of them, the stairs open all the while: run4360 16:38-16:44, 28 December 2026.)
    [Theory]
    [InlineData(25, 100, false, true)]
    [InlineData(25, 60, false, false)] // too little life for it
    [InlineData(25, 100, true, false)] // cursed: every blow twice as hard
    [InlineData(80, 100, false, true)] // from the temple's edge, walked up to first
    public async Task One_who_walks_runs_for_the_open_stairs_past_the_council_when_near_them_and_hale(int off, int life, bool cursed, bool runs)
    {
        var (bot, services, _) = World(AreaId.Travincal);
        CouncilWorld(bot);
        bot.Put("MainPlayer", bot.Player() with
        {
            Position = new Point(1300 + off, 1300),
            Stats = new StatList([new Stat(StatId.Life, life << 8), new Stat(StatId.MaxLife, 100 << 8)]),
            States = cursed ? [StateId.AmplifyDamage] : [],
        });

        try
        {
            await new TheGuardian(services, Moat(services, bot)).RunAsync(Context);
        }
        catch (NavigationStuckException)
        {
            // (No Mephisto in this world: the way down is what is looked at.)
        }

        Assert.Equal(runs, !bot.Calls.Contains("FightNearbyWorth 40"));
        Assert.Equal(runs, bot.Calls.Contains("TravelTo DuranceOfHateLevel1"));
    }

    // (Up to the council at 80 % life, and driven out 15 s later: run4365 17:59:13-17:59:30, 28 December 2026.)
    [Theory]
    [InlineData(80, true, 1)]
    [InlineData(80, false, 2)] // none in the belt, looked for at the stop and at its end: on as they are
    [InlineData(95, true, 0)]
    public async Task Their_life_is_drunk_up_before_the_council_is_gone_near_to(int life, bool potion, int drunk)
    {
        var (bot, services, _) = World(AreaId.Travincal);
        CouncilWorld(bot);
        // (They stand on the temple's far side: not near to yet from where the approach ends.)
        bot.Put("Monsters", new List<Monster> { Unit(MonsterId.CouncilMember, new Point(1330, 1330), MonsterType.SuperUnique, id: 21) });
        bot.Put("MainPlayer", bot.Player() with { Position = new Point(1500, 1300) });
        void Life(int percent) => bot.Put("MainPlayer", bot.Player() with
        {
            Stats = new StatList([new Stat(StatId.Life, percent << 8), new Stat(StatId.MaxLife, 100 << 8)]),
        });
        Life(life);
        bot.OnDrink = () =>
        {
            if (potion)
                Life(100);
            return potion;
        };

        await new CouncilTactic(services).FightUntilAsync(() => bot.HasItem(ItemId.KhalimsFlail), allDeadIsEnough: true, runUp: false, default);

        Assert.Equal(drunk, bot.Calls.Count(c => c == "Drink Healing"));
    }

    // (Fights with what stands before the temple woke the council: past them after 47 s at most each time, after 76 and 108 never; 28 December 2026.)
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_stands_before_the_temple_is_run_past_by_one_who_only_wants_the_stairs(bool runUp)
    {
        var (bot, services, _) = World(AreaId.Travincal);
        CouncilWorld(bot);
        bot.Put("Monsters", new List<Monster> { Unit(MonsterId.CouncilMember, new Point(1330, 1330), MonsterType.SuperUnique, id: 21) });
        bot.Put("MainPlayer", bot.Player() with { Position = new Point(1500, 1300) });

        await new CouncilTactic(services).FightUntilAsync(() => bot.Calls.Contains("FightNearbyWorth 40"), allDeadIsEnough: true, runUp, default);

        Assert.Equal(runUp, bot.Calls.Contains("WalkWithoutFighting (1300, 1300) within 110"));
        Assert.Equal(!runUp, bot.Calls.Contains("FightNearbyWorth 35"));
    }

    // (Stopped for ten Zealots 75 off the temple, on the way to where the run past the council begins: run4461 21:20:00-21:21:13, 29 December 2026.)
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_last_steps_to_the_temple_are_run_too_by_one_who_only_wants_the_stairs(bool runUp)
    {
        var (bot, _, log) = World(AreaId.Travincal);
        CouncilWorld(bot);
        bot.Put("MainPlayer", bot.Player() with
        {
            Position = new Point(1370, 1300),
            Stats = new StatList([new Stat(StatId.Life, 100 << 8), new Stat(StatId.MaxLife, 100 << 8)]),
        });
        var there = false;
        bot.Past = new D2Dotnet.Automation.Navigation.RunPast(bot.Heart, RecordingBus.Of(command =>
        {
            if (command is D2Dotnet.Automation.Navigation.WalkTo { Fight: false })
                there = true;
        }), _ => true, _ => Task.CompletedTask);

        await new CouncilTactic(bot.Services(log)).FightUntilAsync(() => there || bot.HasItem(ItemId.KhalimsFlail), allDeadIsEnough: true, runUp, default);

        Assert.Equal(runUp, there);
        Assert.Equal(!runUp, bot.Calls.Contains("FightNearbyWorth 40"));
    }

    // (54 off the open stairs, well, in a fight of the approach that asked nothing: run4367 18:34:32-18:34:51, 28 December 2026.)
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_fight_on_the_way_to_the_council_ends_as_soon_as_what_is_waited_for_holds(bool holds)
    {
        var (bot, services, _) = World(AreaId.Travincal);
        CouncilWorld(bot);
        bot.Put("Monsters", new List<Monster> { Unit(MonsterId.CouncilMember, new Point(1330, 1330), MonsterType.SuperUnique, id: 21) });
        bot.Put("MainPlayer", bot.Player() with { Position = new Point(1500, 1300) });
        var near = false;
        bot.OnFightWorth = _ => near = holds;

        await new CouncilTactic(services).FightUntilAsync(() => near, allDeadIsEnough: true, runUp: false, default);

        Assert.Contains("FightNearbyWorth 35", bot.Calls);
        Assert.Equal(!holds, bot.Calls.Contains("WalkTo (1300, 1300) within 40"));
    }

    [Fact]
    public void The_Blackened_Temple_waits_behind_the_orb_while_one_of_the_named_three_is_beyond_the_character()
    {
        var (bot, services, _) = World(AreaId.KurastDocks);
        var temple = new BlackenedTemple(services, new CouncilTactic(services));
        Assert.True(temple.Readiness(Context).IsReady);

        bot.BossBeyond = AreaId.Travincal;
        Assert.Equal(D2Dotnet.Automation.Activities.ReadinessKind.PutOff, temple.Readiness(Context).Kind);
        Assert.True(new CompellingOrb(services).Readiness(Context).IsReady);
    }

    [Fact]
    public async Task An_orb_not_smashed_is_stuck_with_the_will_still_worn()
    {
        var (bot, services, _) = World(AreaId.KurastDocks);
        bot.Presets[ObjectId.CompellingOrb] = new Point(1300, 1300);
        bot.Wear(new UnitId(7), ItemId.ShortSword);
        bot.Carry(ItemId.KhalimsWill);

        var stuck = await Assert.ThrowsAsync<NavigationStuckException>(async () => await new CompellingOrb(services).RunAsync(Context));

        Assert.Equal("The Compelling Orb is not smashed.", stuck.Message);
        Assert.Equal(ItemId.KhalimsWill, bot.Worn());
        // (Kept for the town's chore that wears it again.)
        await services.Equipment!.PutBackAsync();
        Assert.Equal("WearOldWeapon KhalimsWill 7", bot.Calls[^1]);
        Assert.Equal(ItemId.ShortSword, bot.Worn());

        var (none, noneServices, _) = World(AreaId.KurastDocks);
        Assert.Equal("Travincal has no Compelling Orb.",
            (await Assert.ThrowsAsync<NavigationStuckException>(async () => await new CompellingOrb(noneServices).RunAsync(Context))).Message);
    }

    [Fact]
    public void The_moat_needs_a_blink_that_crosses_the_water()
    {
        var (bot, services, _) = World(AreaId.KurastDocks);
        var character = bot.Player();
        var mephisto = TheGuardian.Mephisto(character);

        Assert.True(Moat(services, bot, new Blink(MobilityKind.Blink, walls: true, has: true)).CanUse(mephisto));
        // (Blade Warp: not proven to cross it.)
        Assert.False(Moat(services, bot, new Blink(MobilityKind.Blink, walls: false, has: true)).CanUse(mephisto));
        // (Teleport without the mana for it.)
        Assert.False(Moat(services, bot, new Blink(MobilityKind.Blink, walls: true, has: false)).CanUse(mephisto));
        Assert.False(Moat(services, bot, new Blink(MobilityKind.Walk, walls: true, has: true)).CanUse(mephisto));
        Assert.Equal(20, Moat(services, bot).Priority);
        Assert.True(mephisto.IsBoss(Unit(MonsterId.Mephisto, Stand)));
    }

    [Fact]
    public async Task Without_a_blink_Mephisto_is_the_plain_fight()
    {
        var (bot, services, log) = World(AreaId.KurastDocks);
        bot.OnExplore = () => bot.Put("Monsters", new List<Monster> { Unit(MonsterId.Mephisto, new Point(1100, 1100)) });
        bot.OnTalk = npc => bot.SetQuest(QuestId.Act3TheGuardian, npc == MonsterId.DeckardCain3 ? QuestStatus.RewardPending : QuestStatus.None);
        bot.Have.Add(AreaId.DuranceOfHateLevel2);
        var quest = new TheGuardian(services, Moat(services, bot, new Blink(MobilityKind.Blink, walls: false, has: true)));

        Assert.Equal([MonsterId.DeckardCain3], quest.RewardGivers);
        await quest.RunAsync(Context);

        Assert.Equal(["BehindABoss DuranceOfHateLevel2", "BehindABoss DuranceOfHateLevel3", "TravelTo DuranceOfHateLevel3"], bot.Calls.Take(3));
        Assert.Contains("FightBoss Mephisto", bot.Calls);
        Assert.Contains("TalkTo DeckardCain3 6", bot.Calls);
        Assert.DoesNotContain(bot.Calls, c => c.StartsWith("TopUpMana", StringComparison.Ordinal) || c.StartsWith("MoveTo", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Lines, l => l.Contains("moat", StringComparison.Ordinal));
        Assert.True(quest.IsDone(Context));
    }

    [Fact]
    public async Task With_a_blink_Mephisto_is_lured_round_the_moat_and_fought_from_the_far_side()
    {
        var (bot, services, log) = World(AreaId.KurastDocks);
        // They wait by the water, within reach of the far side, out of reach of the near end.
        bot.Put("Monsters", new List<Monster> { Unit(MonsterId.Mephisto, new Point(17600, 8100), id: 30) });
        bot.OnTalk = npc => bot.SetQuest(QuestId.Act3TheGuardian, QuestStatus.RewardPending);
        bot.Have.Add(AreaId.DuranceOfHateLevel2);
        var quest = new TheGuardian(services, Moat(services, bot, new Blink(MobilityKind.Blink, walls: true, has: true)));

        await quest.RunAsync(Context);

        Assert.Equal(
        [
            "BehindABoss DuranceOfHateLevel2", "BehindABoss DuranceOfHateLevel3", // (nothing to lead a pack off with in this world)
            "TravelTo DuranceOfHateLevel3", "WalkTo (17566, 8069) within 25", "TopUpMana 80", "WalkTo (17566, 8069) within 4",
            "MoveTo (17563, 8072)", "MoveTo (17575, 8086)", "MoveTo (17584, 8091)", "MoveTo (17600, 8095)", "MoveTo (17610, 8094)",
            "OpenPortalHere", "FightNearby 10", "MoveTo (17610, 8094)", "Proof Mephisto at the moat", "OpenPortalHere", "Fight 30 60",
            "Proof Mephisto killed", "WalkTo (17600, 8100) within 6", "FightNearby 20", "PickUpNearby 30",
            "TravelTo KurastDocks", "TalkTo DeckardCain3 6",
        ], bot.Calls);
        Assert.Equal(
        [
            "Act3TheGuardian: to Mephisto, for the moat trick.", "A town portal standing at the moat.", "Mephisto lured to the moat (at Point { X = 17600, Y = 8100 }).",
            "A town portal standing for the fight with Mephisto.", "Mephisto killed.", "Looted Mephisto: nothing lay there.",
            "Act3TheGuardian: the goal is met.",
        ], log.Lines);
        Assert.True(quest.IsDone(Context));
    }

    [Fact]
    public async Task Back_at_the_moat_with_Mephisto_still_there_the_character_fights_at_once()
    {
        var (bot, services, log) = World(AreaId.DuranceOfHateLevel3);
        bot.StandAt(Stand);
        bot.Put("Monsters", new List<Monster> { Unit(MonsterId.Mephisto, new Point(17600, 8100), id: 30) });
        var tactic = Moat(services, bot, new Blink(MobilityKind.Blink, walls: true, has: true));

        Assert.Equal(MoatOutcome.Fought, await tactic.FightAtTheMoatAsync(TheGuardian.Mephisto(bot.Player())));

        Assert.Equal(["Proof Mephisto at the moat", "OpenPortalHere", "Fight 30 60"], bot.Calls);
        Assert.Equal("Back at the moat with Mephisto still there: fighting at once.", log.Lines[0]);
    }

    [Fact]
    public async Task Mephisto_not_lured_in_five_rounds_is_left_to_the_plain_fight()
    {
        var (bot, services, log) = World(AreaId.KurastDocks);
        // (Far from the water: they never follow.)
        bot.Put("Monsters", new List<Monster> { Unit(MonsterId.Mephisto, new Point(17400, 7900), id: 30) });
        bot.Have.Add(AreaId.DuranceOfHateLevel2);
        var quest = new TheGuardian(services, Moat(services, bot, new Blink(MobilityKind.Blink, walls: true, has: true)));

        await quest.RunAsync(Context);

        Assert.Equal(["TopUpMana 80", "TopUpMana 70", "TopUpMana 70", "TopUpMana 70", "TopUpMana 70"],
            bot.Calls.Where(c => c.StartsWith("TopUpMana", StringComparison.Ordinal)));
        Assert.Equal(5, log.Lines.Count(l => l.StartsWith("Mephisto not lured (round", StringComparison.Ordinal)));
        Assert.Contains("FightBoss Mephisto", bot.Calls);
        Assert.DoesNotContain("Proof Mephisto at the moat", bot.Calls);
    }

    [Fact]
    public async Task Mephisto_out_of_sight_from_the_moat_is_stuck()
    {
        var (bot, services, _) = World(AreaId.DuranceOfHateLevel3);
        var tactic = Moat(services, bot, new Blink(MobilityKind.Blink, walls: true, has: true));

        var stuck = await Assert.ThrowsAsync<NavigationStuckException>(async () => await tactic.FightAtTheMoatAsync(TheGuardian.Mephisto(bot.Player())));

        Assert.Equal("Mephisto is not in sight from the moat.", stuck.Message);
        Assert.Contains($"MoveTo ({Bait.X}, {Bait.Y})", bot.Calls);
        // (Waited for in one wait on them, its cap the 5.35 s of the twenty looks a quarter of a second apart it was.)
        Assert.Equal(1, bot.Clock.Waits.Count(w => w == "MephistoQuest.Run"));
    }

    [Fact]
    public async Task The_Hell_Gate_takes_them_to_the_Pandemonium_Fortress()
    {
        var (bot, services, log) = World(AreaId.KurastDocks);
        bot.Presets[ObjectId.HellGate] = new Point(1400, 1400);
        bot.PortalsTo[ObjectId.HellGate] = AreaId.PandemoniumFortress;
        var quest = new HellGate(services);

        Assert.False(quest.IsDone(Context));
        Assert.False(quest.WaitsForGuideLevel);
        Assert.Equal("To Act 4 through the Hell Gate", quest.Title);
        Assert.Equal(QuestId.Act3TheGuardian, quest.Quest);
        await quest.RunAsync(Context);

        Assert.Equal(
        [
            // (Past what stands on the way, not through it: the levels are full again in a later game than Mephisto's end.)
            "BehindABoss DuranceOfHateLevel2", "BehindABoss DuranceOfHateLevel3",
            "TravelTo DuranceOfHateLevel3", "WalkTo (1400, 1400) within 8", "UseObject HellGate", "WaitThroughCinematic PandemoniumFortress 300",
            "WaitForArea PandemoniumFortress 20", "Proof in the Pandemonium Fortress",
        ], bot.Calls);
        // (What the character saw by the gate's place and at it: the area read, the loading screen, the gates.)
        Assert.Equal(
        [
            "To the Pandemonium Fortress through the Hell Gate.", "By the Hell Gate's place: area DuranceOfHateLevel3, loading screen False, gates .",
            "At the Hell Gate (attempt 1): area PandemoniumFortress, loading screen False, gates .",
        ], log.Lines);
        bot.ActsBeen.Add(ActId.Act4);
        Assert.True(quest.IsDone(Context));
    }

    // (The flag is up for a moment after a hop too: the walk ended on it far from the gate, which was then called closed; run4162 11:37:52,
    // 26 December 2026.)
    [Fact]
    public async Task The_walk_to_the_Hell_Gate_does_not_end_on_the_loading_flag_alone()
    {
        var (bot, services, _) = World(AreaId.KurastDocks);
        bot.Presets[ObjectId.HellGate] = new Point(1400, 1400);
        bot.PortalsTo[ObjectId.HellGate] = AreaId.PandemoniumFortress;
        bool? ended = null;
        bot.OnWalk = () =>
        {
            bot.Put("Menus", new OpenMenus { LoadingScreen = true });
            ended = bot.WalkUntil?.Invoke();
            bot.Put("Menus", default(OpenMenus));
        };

        await new HellGate(services).RunAsync(Context);

        Assert.False(ended);
    }

    // (Fought for among five of the council's kind, and out of the game at 16 % life; run4375 20:01:50-20:02:02, 28 December 2026.)
    [Fact]
    public async Task One_who_walks_runs_to_the_Hell_Gate_past_what_stands_about()
    {
        var (bot, _, _) = World(AreaId.KurastDocks);
        bot.Presets[ObjectId.HellGate] = new Point(1400, 1400);
        bot.PortalsTo[ObjectId.HellGate] = AreaId.PandemoniumFortress;
        bot.Put("MainPlayer", bot.Player() with { Stats = new StatList([new Stat(StatId.Life, 100 << 8), new Stat(StatId.MaxLife, 100 << 8)]) });
        var ran = new List<D2Dotnet.Automation.Navigation.WalkTo>();
        bot.Past = new D2Dotnet.Automation.Navigation.RunPast(bot.Heart, RecordingBus.Of(command => ran.AddRange(command is D2Dotnet.Automation.Navigation.WalkTo walk ? [walk] : [])), _ => true, _ => Task.CompletedTask);

        await new HellGate(bot.Services()).RunAsync(Context);

        var run = Assert.Single(ran);
        Assert.Equal((new Point(1400, 1400), false), (run.Target, run.Fight));
        Assert.Contains("UseObject HellGate", bot.Calls);
    }

    [Fact]
    public async Task A_Hell_Gate_that_does_not_take_them_is_stuck()
    {
        var (bot, services, _) = World(AreaId.KurastDocks);

        var stuck = await Assert.ThrowsAsync<NavigationStuckException>(async () => await new HellGate(services).RunAsync(Context));

        Assert.Equal("The Hell Gate could not be taken: none open where the character stands.", stuck.Message);
        // (No gate placed: no walk, the click tried; no cinematic waited for when the character did not go through.)
        Assert.Equal(["BehindABoss DuranceOfHateLevel2", "BehindABoss DuranceOfHateLevel3", "TravelTo DuranceOfHateLevel3", "UseObject HellGate"], bot.Calls);
    }

    [Fact]
    public async Task Lam_Esen_s_Tome_is_fetched_from_the_temple_that_places_it_and_given_to_Alkor()
    {
        var (bot, services, log) = World(AreaId.KurastDocks);
        bot.Presets[ObjectId.LamEsensTome] = new Point(1250, 1250);
        bot.Drops[ObjectId.LamEsensTome] = ItemId.LamEsensTome;
        bot.OnTalk = npc => bot.SetQuest(QuestId.Act3LamEsensTome, npc == MonsterId.Alkor ? QuestStatus.RewardPending : QuestStatus.None);
        var quest = new LamEsensTome(services);

        Assert.Equal([MonsterId.Alkor], quest.RewardGivers);
        await quest.RunAsync(Context);

        Assert.Equal(
        [
            "KeepQuestItem LamEsensTome", "TravelTo RuinedTemple", "KeepQuestItem LamEsensTome", "WalkTo (1250, 1250) within 6", "FightNearby 25",
            "Proof at the LamEsensTome", "UseObject LamEsensTome", "PickUpNearby 8", "Proof got the LamEsensTome",
            "TravelTo KurastDocks", "TalkTo Alkor 6", "ProofQuestLog Act3LamEsensTome (RewardPending)",
        ], bot.Calls);
        Assert.Equal(
        [
            "Lam Esen's Tome: in RuinedTemple.", "Act3LamEsensTome: the LamEsensTome from the LamEsensTome in RuinedTemple.",
            "Act3LamEsensTome: got the LamEsensTome.",
        ], log.Lines);
        Assert.True(quest.IsDone(Context));
    }

    [Fact]
    public async Task No_temple_placing_Lam_Esen_s_Tome_stops_and_a_tome_carried_goes_straight_to_Alkor()
    {
        var (bot, services, _) = World(AreaId.KurastDocks);
        var stopped = await Assert.ThrowsAsync<AutomationStoppedException>(async () => await new LamEsensTome(services).RunAsync(Context));
        Assert.Equal("No Kurast temple places Lam Esen's Tome.", stopped.Message);

        var (carried, carriedServices, _) = World(AreaId.KurastDocks);
        carried.Carry(ItemId.LamEsensTome);
        await new LamEsensTome(carriedServices).RunAsync(Context);
        Assert.Equal(["TravelTo KurastDocks", "TalkTo Alkor 6", "ProofQuestLog Act3LamEsensTome (None)"], carried.Calls);
    }

    [Fact]
    public async Task The_Gidbinn_not_started_has_Ormus_first_then_its_altar_s_decoy_fought_at()
    {
        var (bot, services, log) = World(AreaId.Travincal);
        bot.Presets[ObjectId.GidbinnAltarDecoy] = new Point(1250, 1250);
        bot.Drops[ObjectId.GidbinnAltarDecoy] = ItemId.TheGidbinn;
        bot.OnTalk = npc => bot.SetQuest(QuestId.Act3BladeOfTheOldReligion, npc switch
        {
            MonsterId.Ormus when bot.HasItem(ItemId.TheGidbinn) => QuestStatus.InProgress1,
            MonsterId.Ormus => QuestStatus.QuestInitiated,
            MonsterId.Asheara when bot.QuestState(QuestId.Act3BladeOfTheOldReligion) == QuestStatus.InProgress1 => QuestStatus.RewardGranted,
            _ => bot.QuestState(QuestId.Act3BladeOfTheOldReligion),
        });
        var quest = new BladeOfTheOldReligion(services);

        Assert.Equal([MonsterId.Ormus], quest.RewardGivers);
        await quest.RunAsync(Context);

        Assert.Equal(
        [
            "TravelTo KurastDocks", "TalkTo Ormus 6", "KeepQuestItem TheGidbinn", "TravelTo FlayerJungle", "KeepQuestItem TheGidbinn",
            "WalkTo (1250, 1250) within 6", "FightNearby 25", "Proof at the GidbinnAltarDecoy", "UseObject GidbinnAltarDecoy",
            "PickUpNearby 8", "Proof got the TheGidbinn", "TravelTo KurastDocks", "TalkTo Ormus 6", "TalkTo Asheara 4",
            "ProofQuestLog Act3BladeOfTheOldReligion (RewardGranted)",
        ], bot.Calls);
        Assert.Equal(
        [
            "The Blade of the Old Religion is not started: Ormus first.", "The Blade of the Old Religion after Ormus: QuestInitiated.",
            "The Blade of the Old Religion: the Gidbinn in the Flayer Jungle.",
            "Act3BladeOfTheOldReligion: the TheGidbinn from the GidbinnAltarDecoy in FlayerJungle.", "Act3BladeOfTheOldReligion: got the TheGidbinn.",
        ], log.Lines);
        Assert.True(quest.IsDone(Context));
    }

    [Fact]
    public async Task The_Gidbinn_given_already_ends_with_Ormus_s_ring_after_Asheara()
    {
        var (bot, services, _) = World(AreaId.KurastDocks);
        bot.SetQuest(QuestId.Act3BladeOfTheOldReligion, QuestStatus.InProgress1);
        bot.OnTalk = npc => bot.SetQuest(QuestId.Act3BladeOfTheOldReligion, npc == MonsterId.Ormus ? QuestStatus.RewardGranted : QuestStatus.InProgress2);

        await new BladeOfTheOldReligion(services).RunAsync(Context);

        Assert.Equal(["TalkTo Asheara 4", "TalkTo Ormus 6", "ProofQuestLog Act3BladeOfTheOldReligion (RewardGranted)"], bot.Calls);
    }

    [Fact]
    public async Task The_Gidbinn_given_already_ends_with_Asheara_in_town()
    {
        var (bot, services, _) = World(AreaId.KurastDocks);
        bot.SetQuest(QuestId.Act3BladeOfTheOldReligion, QuestStatus.InProgress1);
        bot.OnTalk = npc => bot.SetQuest(QuestId.Act3BladeOfTheOldReligion, QuestStatus.RewardGranted);

        await new BladeOfTheOldReligion(services).RunAsync(Context);

        Assert.Equal(["TalkTo Asheara 4", "ProofQuestLog Act3BladeOfTheOldReligion (RewardGranted)"], bot.Calls);
    }

    [Fact]
    public async Task The_Golden_Bird_is_a_figurine_hunted_to_Meshif_the_bird_to_Alkor_and_the_potion_drunk()
    {
        var (bot, services, log) = World(AreaId.KurastDocks);
        // The Spider Forest has none; the Great Marsh's unique drops one.
        bot.OnExplore = () =>
        {
            if (bot.ReadPlayer()?.Area == AreaId.GreatMarsh)
                bot.DropOnGround(ItemId.AJadeFigurine, FakeQuestBot.Start);
        };
        bot.OnTalk = npc => Swap(bot, npc == MonsterId.Meshif2 ? ItemId.AJadeFigurine : ItemId.TheGoldenBird,
            npc == MonsterId.Meshif2 ? ItemId.TheGoldenBird : ItemId.PotionOfLife);
        bot.OnRightClick = potion =>
        {
            bot.SetItemsTo(bot.ReadItems().Where(i => i.Id != potion.Id).ToList());
            bot.SetQuest(QuestId.Act3TheGoldenBird, QuestStatus.RewardGranted);
        };
        var quest = new GoldenBird(services);

        Assert.False(quest.IsDone(Context));
        await quest.RunAsync(Context);

        Assert.Equal(
        [
            "KeepQuestItem AJadeFigurine", "KeepQuestItem TheGoldenBird", "KeepQuestItem PotionOfLife", "TravelTo SpiderForest", "ExploreLevel",
            "PickUpNearby 30", "TravelTo GreatMarsh", "ExploreLevel", "PickUpNearby 30", "TravelTo KurastDocks", "TalkTo Meshif2 6",
            "TalkTo Alkor 6", "OpenInventory", "RightClickInInventory PotionOfLife", "ClosePanels", "ProofQuestLog Act3TheGoldenBird (RewardGranted)",
        ], bot.Calls);
        Assert.Equal(
        [
            "The Golden Bird: hunting unique monsters for the Jade Figurine in SpiderForest.",
            "The Golden Bird: hunting unique monsters for the Jade Figurine in GreatMarsh.", "Drank the Potion of Life.",
        ], log.Lines);
        // (What the game shows at once is not waited for: the waits end on it, no fixed time after.)
        Assert.Empty(bot.Clock.Waits);
        Assert.True(quest.IsDone(Context));
    }

    // (Run3868 19:12, 22 December 2026: a member behind the temple's walls was neither shot nor walked to, and six rounds were gone in a second.)
    [Fact]
    public void A_council_member_that_no_round_fells_is_walked_nearer_to_but_never_in_among_them() =>
        Assert.Equal([30, 25, 20, 15, 10, 10], Enumerable.Range(0, 6).Select(CouncilTactic.Within));

    // (Run3867 18:54:07, 22 December 2026: the bird given, and a second figurine hunted for.)
    [Fact]
    public async Task With_the_bird_handed_over_Alkor_is_asked_until_the_potion_and_no_figurine_hunted()
    {
        var (bot, services, _) = World(AreaId.KurastDocks);
        bot.SetQuest(QuestId.Act3TheGoldenBird, QuestStatus.QuestInitiated | QuestStatus.InProgress2);
        var talks = 0;
        bot.OnTalk = _ =>
        {
            if (++talks == 1)
                bot.SetQuest(QuestId.Act3TheGoldenBird, QuestStatus.QuestInitiated | QuestStatus.InProgress2 | QuestStatus.RewardPending);
            else
                bot.Carry(ItemId.PotionOfLife);
        };
        bot.OnRightClick = potion => bot.SetItemsTo(bot.ReadItems().Where(i => i.Id != potion.Id).ToList());
        var quest = new GoldenBird(services);
        await quest.RunAsync(Context);
        Assert.Equal(2, talks);
        Assert.DoesNotContain("ExploreLevel", bot.Calls);
        Assert.True(quest.IsDone(Context));
        Assert.Equal([MonsterId.Alkor], quest.RewardGivers);
    }

    [Fact]
    public async Task Alkor_with_nothing_to_give_is_asked_once_and_a_figurine_hunted_the_next_time()
    {
        var (bot, services, _) = World(AreaId.KurastDocks);
        bot.SetQuest(QuestId.Act3TheGoldenBird, QuestStatus.InProgress2);
        var quest = new GoldenBird(services);
        await quest.RunAsync(Context);
        Assert.DoesNotContain("ExploreLevel", bot.Calls);
        await Assert.ThrowsAsync<NavigationStuckException>(async () => await quest.RunAsync(Context));
        Assert.Contains("TravelTo SpiderForest", bot.Calls);
    }

    [Fact]
    public async Task No_Jade_Figurine_in_the_four_wildernesses_is_stuck_and_a_potion_carried_is_not_done()
    {
        var (bot, services, _) = World(AreaId.KurastDocks);
        var stuck = await Assert.ThrowsAsync<NavigationStuckException>(async () => await new GoldenBird(services).RunAsync(Context));
        Assert.Equal("No Jade Figurine yet.", stuck.Message);
        Assert.Equal(["TravelTo SpiderForest", "TravelTo GreatMarsh", "TravelTo FlayerJungle", "TravelTo LowerKurast"],
            bot.Calls.Where(c => c.StartsWith("TravelTo", StringComparison.Ordinal)));

        var (carried, carriedServices, _) = World(AreaId.KurastDocks);
        carried.SetQuest(QuestId.Act3TheGoldenBird, QuestStatus.RewardGranted);
        carried.Carry(ItemId.PotionOfLife);
        Assert.False(new GoldenBird(carriedServices).IsDone(Context));
    }

    [Fact]
    public void Act3Quests_All_is_the_act_s_part_of_the_list_in_its_order()
    {
        var (bot, services, _) = World(AreaId.KurastDocks);
        var all = Act3Quests.All(services, new Wearable(), new Mover(bot), [new Blink(MobilityKind.Blink, walls: true, has: true)]);

        Assert.Equal(
        [
            "FetchKhalimsEye", "FetchKhalimsBrain", "FetchKhalimsHeart", "BladeOfTheOldReligion", "LamEsensTome", "GoldenBird", "KhalimsFlail",
            "TransmuteKhalimsWill", "BlackenedTemple", "CompellingOrb", "TheGuardian", "RewardsActivity", "CollectWaypointsActivity", "HellGate",
        ], all.Select(q => q.GetType().Name));
        Assert.Equal(
        [
            QuestId.Act3KhalimsWill, QuestId.Act3KhalimsWill, QuestId.Act3KhalimsWill, QuestId.Act3BladeOfTheOldReligion, QuestId.Act3LamEsensTome,
            QuestId.Act3TheGoldenBird, QuestId.Act3KhalimsWill, QuestId.Act3KhalimsWill, QuestId.Act3TheBlackenedTemple, QuestId.Act3KhalimsWill,
            QuestId.Act3TheGuardian,
        ], all.Take(11).Select(q => q.Quest));
        Assert.Equal(QuestId.Act3TheGuardian, all[^1].Quest);
        Assert.Equal(["Khalim's Eye", "Khalim's Brain", "Khalim's Heart"], all.OfType<FetchQuest>().Select(q => q.Title));
        Assert.All(all.Where(q => !q.IsErrand), q => Assert.Equal(q.Quest.ToString(), q.LogName));
    }

    private static (FakeQuestBot Bot, QuestServices Services, ListLogger Log) World(AreaId area)
    {
        var bot = new FakeQuestBot(area) { Act = ActId.Act3 };
        var log = new ListLogger();
        return (bot, bot.Services(log), log);
    }

    private static MephistoMoatTactic Moat(QuestServices services, FakeQuestBot bot, params IMobility[] mobilities) =>
        new(services, new Mover(bot), mobilities);

    // The Compelling Orb's temple; the High Council round it, near them once the character is there; their fight kills them and one
    // drops the flail at their feet.
    private static void CouncilWorld(FakeQuestBot bot)
    {
        bot.OnFightWorth = range => bot.OnFight?.Invoke(range); // (on foot the council is fought with a word on what is worth it)
        bot.Presets[ObjectId.CompellingOrb] = new Point(1300, 1300);
        bot.Put("Monsters", new List<Monster>
        {
            Unit(MonsterId.CouncilMember, new Point(1310, 1310), MonsterType.SuperUnique, id: 21),
            Unit(MonsterId.CouncilMember2, new Point(1290, 1310), MonsterType.SuperUnique, id: 22),
        });
        bot.OnFight = range =>
        {
            // (The council falls in its own fight, not in the one with what stands before the temple.)
            if (range < 40)
                return;
            bot.Put("Monsters", new List<Monster>());
            bot.DropOnGround(ItemId.KhalimsFlail, bot.Player().Position);
        };
    }

    // An NPC that takes one quest item and gives another.
    private static void Swap(FakeQuestBot bot, ItemId taken, ItemId given)
    {
        if (!bot.HasItem(taken))
            return;
        bot.SetItemsTo(bot.ReadItems().Where(i => i.Class != taken).ToList());
        bot.Carry(given);
    }

    private static Monster Unit(MonsterId kind, Point at, MonsterType type = MonsterType.Unique, uint id = 9) => new()
    {
        Id = new UnitId(id),
        Class = kind,
        Position = at,
        Type = type,
        Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
    };

    // Their moves: kept in the calls, and the character stands there.
    internal sealed class Mover(FakeQuestBot bot) : IMovement
    {
        public IReadOnlyList<SkillId> RequiredSkills => [];

        public bool Can(MobilityKind kind) => true;

        public bool Can(MobilityKind kind, MoveContext context) => true;

        public bool Has(MobilityKind kind) => true;

        public Task<bool> MoveToAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(MoveTo(to));
        public Task<bool> EscapeAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(Escape(to));
        public Task<MobilityKind?> MoveAsync(MoveRequest request, CancellationToken cancellationToken = default) => Task.FromResult(Move(request));

        public bool MoveTo(Point to)
        {
            bot.Calls.Add($"MoveTo ({to.X}, {to.Y})");
            bot.StandAt(to);
            return true;
        }

        public bool Escape(Point to) => MoveTo(to);

        /// <summary>Whether the character teleports to where a move goes.</summary>
        public bool Hops { get; init; }

        public MobilityKind? Move(MoveRequest request)
        {
            if (!Hops)
                return null;
            bot.Calls.Add("Hop");
            bot.StandAt(request.CastTo ?? request.To);
            return MobilityKind.Blink;
        }
    }

    private sealed class Blink(MobilityKind kind, bool walls, bool has) : IMobility
    {
        public MobilityKind Kind => kind;

        public IReadOnlyList<SkillId> RequiredSkills => [];

        public bool CanCrossHiddenWalls => walls;

        public bool CanUse(MoveContext context) => has;

        public bool Has(MainPlayer player) => has;

        public double Score(MoveContext context, Point to) => 1;

        public Task<bool> MoveToAsync(MoveContext context, Point to, CancellationToken cancellationToken = default) => Task.FromResult(MoveTo(context, to));

        public bool MoveTo(MoveContext context, Point to) => true;
    }
}
