using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Quests.Act4;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Quests;

/// <summary>A quest boss's drop: picked up where they fell before the character goes anywhere, and gone back for when the character had to leave (<see cref="BossLoot"/>).</summary>
public sealed class BossLootTests
{
    private static readonly UnitId Boss = new(77);

    // They fall 40 from them: out of the pick-up's reach from where the character shot them.
    private static readonly Point Fell = new(FakeQuestBot.Start.X + 40, FakeQuestBot.Start.Y);

    private static (FakeQuestBot Bot, QuestServices Services, ListLogger Log) World()
    {
        var bot = new FakeQuestBot(AreaId.PlainsOfDespair);
        var log = new ListLogger();
        bot.Put("Monsters", new List<Monster> { Izual(0x32, 100) });
        return (bot, bot.Services(log), log);
    }

    private static Monster Izual(uint mode, int life) => new()
    {
        Id = Boss, Class = MonsterId.Izual, Position = Fell, Mode = mode, Stats = new StatList([new Stat(StatId.Life, life), new Stat(StatId.MaxLife, 100)]),
    };

    private static bool IsIzual(Monster m) => m.IsEnemy && m.Class == MonsterId.Izual;

    [Fact]
    public async Task The_drop_is_picked_up_where_they_fell_before_the_character_goes_to_tell_of_it()
    {
        var (bot, services, log) = World();
        bot.MonsterPresets[MonsterId.Izual] = FakeQuestBot.Start;
        bot.DropOnGround(ItemId.Gold, new Point(Fell.X + 20, Fell.Y));

        await new TheFallenAngel(services).RunAsync(new ActivityContext(new ActivityReporter()));

        Assert.Contains(services.ReadItems(), i => i.Class == ItemId.Gold && i.Location == ItemLocation.Inventory);
        Assert.True(bot.Calls.IndexOf("PickUpNearby 30") < bot.Calls.IndexOf("TravelTo PandemoniumFortress"), string.Join(", ", bot.Calls));
        Assert.Contains("Looted Izual: 1 thing taken (Gold), 0 left.", log.Lines);
        Assert.Null(services.Acts.Owed.Drop);
    }

    [Fact]
    public async Task Nothing_is_picked_up_until_their_body_is_down()
    {
        var (bot, services, _) = World();
        bot.Clock.OnWait = () =>
        {
            // (Their drop lies there with the body down, 1 s after they fell.)
            if (bot.Clock.Waits.Count != 20)
                return;
            bot.Put("Corpses", new List<Monster> { Izual(12, 0) });
            bot.DropOnGround(ItemId.Gold, Fell);
        };

        Assert.True(await services.BossLoot.KillAsync(IsIzual, "Izual", alive =>
        {
            Assert.Contains(services.ReadMonsters(), m => alive(m));
            bot.Put("Monsters", new List<Monster>());
            bot.Put("Corpses", new List<Monster> { Izual(0, 0) });
            return Task.FromResult(true);
        }));

        Assert.Equal(20, bot.Clock.Waits.Count);
        Assert.Contains(services.ReadItems(), i => i.Class == ItemId.Gold && i.Location == ItemLocation.Inventory);
    }

    [Fact]
    public async Task A_boss_killed_for_its_drop_is_fought_and_then_looted_with_the_monsters_about_it_fought_first()
    {
        var (bot, services, _) = World();
        Assert.True(await KillBossHandler.Handle(new KillBoss(IsIzual, "Izual"), services, default));
        Assert.Equal(["FightBoss Izual", "Proof Izual killed", $"WalkTo ({Fell.X}, {Fell.Y}) within 6", "FightNearby 20", "PickUpNearby 30"], bot.Calls);
    }

    // (Mephisto at 71 %, not read yet as the character came back through the portal, was "killed": run4240 09:31:41, 27 December 2026.)
    [Fact]
    public async Task A_boss_out_of_sight_with_no_body_is_looked_for_and_fought_on()
    {
        var (bot, services, log) = World();
        var fights = 0;
        bot.OnWalk = () => bot.Put("Monsters", new List<Monster> { Izual(0x32, 71) });
        Assert.True(await services.BossLoot.KillAsync(IsIzual, "Izual", alive =>
        {
            Assert.Contains(services.ReadMonsters(), m => alive(m));
            bot.Put("Monsters", new List<Monster>());
            if (++fights == 2)
                bot.Put("Corpses", new List<Monster> { Izual(12, 0) });
            return Task.FromResult(true);
        }));

        Assert.Equal(2, fights);
        Assert.Contains("Izual still stands: the fight goes on.", log.Lines);
        Assert.Single(log.Lines, l => l == "Izual killed.");
        Assert.Contains(bot.Calls, c => c.StartsWith($"WalkTo ({Fell.X}, {Fell.Y}) within 25", StringComparison.Ordinal));
    }

    // (The Countess, with a minion of theirs 5 off, and a new game in the second they fell; run4179 15:50:20, 26 December 2026.)
    [Fact]
    public async Task Without_life_and_not_yet_among_the_bodies_they_are_still_waited_for()
    {
        var (bot, services, _) = World();
        bot.Clock.OnWait = () =>
        {
            if (bot.Clock.Waits.Count != 10)
                return;
            bot.Put("Monsters", new List<Monster>());
            bot.Put("Corpses", new List<Monster> { Izual(12, 0) });
            bot.DropOnGround(ItemId.Gold, Fell);
        };

        Assert.True(await services.BossLoot.KillAsync(IsIzual, "Izual", alive =>
        {
            Assert.Contains(services.ReadMonsters(), m => alive(m));
            bot.Put("Monsters", new List<Monster> { Izual(0x32, 0) });
            return Task.FromResult(true);
        }));

        Assert.Contains(services.ReadItems(), i => i.Class == ItemId.Gold && i.Location == ItemLocation.Inventory);
    }

    // (To town to sell on the way to Diablo's drop, and "nothing worth taking" said of a Unique Cudgel, a jewel and a knife taken; run4183 17:52:23,
    // 26 December 2026.)
    [Fact]
    public async Task What_was_taken_on_a_trip_that_gave_the_drop_other_ids_is_told_as_taken_and_what_was_left_once()
    {
        var (bot, services, log) = World();
        bot.DropOnGround(ItemId.Cudgel, Fell);
        bot.DropOnGround(ItemId.BattleSword, new Point(Fell.X + 1, Fell.Y));
        bot.DropOnGround(ItemId.Gold, new Point(Fell.X + 2, Fell.Y)); // (into the purse: gone from the ground and nowhere among what is carried)
        bot.OnWalk = () => bot.SetItemsTo(
        [
            new() { Id = new UnitId(901), Class = ItemId.Cudgel, Location = ItemLocation.Inventory },
            new() { Id = new UnitId(902), Class = ItemId.BattleSword, Location = ItemLocation.Ground, Position = new Point(Fell.X + 1, Fell.Y) },
        ]);
        bot.OnFight = _ => bot.StandAt(FakeQuestBot.Start);

        await services.BossLoot.TakeAsync(new OwedDrop("Diablo", AreaId.PlainsOfDespair, Fell));

        Assert.Contains("Looted Diablo: 2 things taken (Cudgel, Gold), 1 left (BattleSword).", log.Lines);
    }

    [Fact]
    public async Task Off_to_town_before_the_pick_up_the_character_goes_back_for_the_drop_through_their_portal()
    {
        var (bot, services, log) = World();
        bot.DropOnGround(ItemId.Gold, Fell);
        bot.OnFight = _ => throw new NeedTownException("no potions left");

        await Assert.ThrowsAsync<NeedTownException>(() => services.KillBossAsync(IsIzual, "Izual"));
        Assert.Equal(new OwedDrop("Izual", AreaId.PlainsOfDespair, Fell), services.Acts.Owed.Drop);

        (bot.OnFight, bot.PortalBackTo) = (null, AreaId.PlainsOfDespair);
        bot.MoveTo(AreaId.PandemoniumFortress);
        bot.StandAt(FakeQuestBot.Start);
        bot.Calls.Clear();
        await services.BossLoot.GoBackAsync();

        Assert.Equal("ReturnThroughPortal PlainsOfDespair", bot.Calls[0]);
        Assert.Contains(services.ReadItems(), i => i.Class == ItemId.Gold && i.Location == ItemLocation.Inventory);
        Assert.Contains("Back for what Izual dropped.", log.Lines);

        // Once: nothing is owed any more.
        bot.Calls.Clear();
        await services.BossLoot.GoBackAsync();
        Assert.Empty(bot.Calls);
    }

    [Fact]
    public async Task Off_at_the_moment_they_fall_the_drop_is_owed_while_they_live_it_is_not()
    {
        var (bot, services, _) = World();

        Task Interrupted(Monster then) => Assert.ThrowsAsync<LowLifeException>(() => services.BossLoot.KillAsync(IsIzual, "Izual", _ =>
        {
            // (As the game's reads part them: the living among the monsters, a body among the corpses.)
            var living = then.Mode is not (BossLoot.Dying or BossLoot.Dead);
            bot.Put("Monsters", living ? new List<Monster> { then } : []);
            bot.Put("Corpses", living ? [] : new List<Monster> { then });
            throw new LowLifeException("Life is at 20%.");
        }));

        await Interrupted(Izual(1, 40));
        Assert.Null(services.Acts.Owed.Drop);

        await Interrupted(Izual(0, 0));
        Assert.Equal("Izual", services.Acts.Owed.Drop?.From);
    }

    // (Radament, in a Meteor's fire; run4195 23:52:36, 26 December 2026.)
    [Fact]
    public async Task One_that_died_after_the_character_had_left_is_gone_back_for_once_the_quest_log_tells()
    {
        var (bot, services, log) = World();
        bot.DropOnGround(ItemId.Gold, Fell);
        await Assert.ThrowsAsync<LowLifeException>(() => services.BossLoot.KillAsync(IsIzual, "Izual", _ => throw new LowLifeException("Life is at 20%.")));
        bot.Calls.Clear();
        await services.BossLoot.GoBackAsync();
        Assert.Empty(bot.Calls); // (alive, as far as anything tells)

        bot.Put("Monsters", new List<Monster>());
        bot.SetQuest(QuestId.Act4TheFallenAngel, QuestStatus.RewardPending);
        await services.BossLoot.GoBackAsync();

        Assert.Contains("Izual died after the character had left.", log.Lines);
        Assert.Contains(services.ReadItems(), i => i.Class == ItemId.Gold && i.Location == ItemLocation.Inventory);
    }

    // (Radament at 25 %, and off to the Jail for gold and a new game; run4199 00:31:37, 27 December 2026.)
    [Theory]
    [InlineData(25, true)]
    [InlineData(80, false)]
    public async Task The_game_is_kept_for_a_boss_left_with_little_life_until_it_has_it_back(int life, bool waits)
    {
        var (bot, services, _) = World();
        bot.Put("Monsters", new List<Monster> { Izual(1, life * 32768 / 100) }); // (of the 32768 the game tells every monster's full life as)
        var worth = new D2Dotnet.Automation.Goals.GameWorthKeeping(new D2Dotnet.Automation.Town.PortalTracker(), new D2Dotnet.Automation.Survival.RetreatOptions(),
            new Automation.Quests.Act4.ChaosSanctuaryProgress()) { HurtBossLeft = () => services.Acts.Owed.HurtBossWaits(services.Clock.Time.GetUtcNow().UtcDateTime) };
        await Assert.ThrowsAsync<LowLifeException>(() => services.BossLoot.KillAsync(IsIzual, "Izual", _ => throw new LowLifeException("Life is at 20%.")));
        Assert.Equal((waits, waits), (worth.BossWaits, worth.Now));
        Assert.Equal((waits, waits), (worth.BossBeforeGold(false), worth.BossBeforeGold(true))); // (whatever else was left for the mercenary)
        Assert.False(services.Acts.Owed.HurtBossWaits(services.Clock.Time.GetUtcNow().UtcDateTime + TimeSpan.FromMinutes(5)));
        services.BossLoot.ForgetGame();
        Assert.False(worth.Now);
    }

    // (Korlic left at 37 %, whole again a moment later, and no gold hunt with nothing to buy potions with; run4266 16:31:58, 27 December 2026.)
    [Theory]
    [InlineData(AreaId.ArreatSummit, false, false)]
    [InlineData(AreaId.CatacombsLevel4, false, true)]
    [InlineData(AreaId.CatacombsLevel4, true, true)] // (the portal given up for the way over the ground: run4395 01:22:50, 29 December 2026)
    public void An_Ancient_left_hurt_is_whole_again_and_nothing_is_kept_for_it(AreaId area, bool overTheGround, bool waits)
    {
        var at = new DateTime(2026, 12, 27, 16, 32, 0, DateTimeKind.Utc);
        var owed = new OwedLoot { LeftAlive = (new OwedDrop("a boss", area, new Point(100, 100)), new HashSet<QuestId>(), 37, at) };
        var portal = new D2Dotnet.Automation.Town.PortalTracker();
        portal.Remember(area);
        if (overTheGround)
            portal.ByTheGround(area);
        portal.BrokenOff();

        Assert.Equal((waits, waits), (owed.HurtBossWaits(at.AddSeconds(20)), portal.QuestWaits));
    }

    // (The Grand Vizier of Chaos, immune to the character: the gold for the mercenary first; run4004, 24 December 2026.)
    [Fact]
    public void A_boss_only_the_mercenary_hurts_waits_for_their_gold()
    {
        var portal = new D2Dotnet.Automation.Town.PortalTracker();
        portal.Remember(AreaId.ChaosSanctuary);
        var worth = new D2Dotnet.Automation.Goals.GameWorthKeeping(portal, new D2Dotnet.Automation.Survival.RetreatOptions(), new Automation.Quests.Act4.ChaosSanctuaryProgress());
        Assert.Equal((true, false), (worth.BossBeforeGold(false), worth.BossBeforeGold(true)));
    }

    [Fact]
    public void A_quest_broken_off_for_town_is_gone_back_to_before_gold_is_farmed()
    {
        var portal = new D2Dotnet.Automation.Town.PortalTracker();
        portal.Remember(AreaId.FlayerJungle);
        var worth = new D2Dotnet.Automation.Goals.GameWorthKeeping(portal, new D2Dotnet.Automation.Survival.RetreatOptions(), new Automation.Quests.Act4.ChaosSanctuaryProgress());
        Assert.False(worth.BossBeforeGold(false));
        portal.BrokenOff();
        Assert.Equal((true, false), (worth.BossBeforeGold(false), worth.BossBeforeGold(true)));
        portal.Forget(); // (the portal taken, or the game left)
        Assert.False(worth.BossBeforeGold(false));
    }

    // (Half of the Chaos Sanctuary cleared, gold from the Jail, home by its portal, and off to the Countess, a new game after it: run4494 05:12:09, 30 December 2026.)
    [Fact]
    public void A_quest_broken_off_keeps_the_game_through_a_hunt_for_gold_until_the_character_is_back_at_it()
    {
        var portal = new D2Dotnet.Automation.Town.PortalTracker();
        var worth = new D2Dotnet.Automation.Goals.GameWorthKeeping(portal, new D2Dotnet.Automation.Survival.RetreatOptions(), new Automation.Quests.Act4.ChaosSanctuaryProgress());
        portal.Remember(AreaId.FlayerJungle);
        portal.BrokenOff();
        portal.Forget();
        portal.Open(AreaId.JailLevel1, new Point(1, 1));
        portal.Remember(AreaId.JailLevel1);
        Assert.Equal((false, true, true), (worth.QuestWaits, worth.QuestLeft, worth.Now));
        portal.Open(AreaId.FlayerJungle, new Point(1, 1));
        Assert.False(worth.QuestLeft);
    }

    [Fact]
    public async Task The_character_goes_back_twice_at_most()
    {
        var (bot, services, log) = World();
        services.Acts.Owed.Owe(new OwedDrop("Izual", AreaId.PlainsOfDespair, Fell));
        bot.OnFight = _ => throw new NeedTownException("no potions left");

        await Assert.ThrowsAsync<NeedTownException>(() => services.BossLoot.GoBackAsync());
        await Assert.ThrowsAsync<NeedTownException>(() => services.BossLoot.GoBackAsync());
        await services.BossLoot.GoBackAsync();

        Assert.Null(services.Acts.Owed.Drop);
        Assert.Equal("What Izual dropped is left lying: the character went back for it 2 times.", log.Lines[^1]);
    }

    [Fact]
    public void A_new_game_forgets_the_drop_and_says_it_is_lost()
    {
        var (_, services, log) = World();
        services.BossLoot.ForgetGame();
        Assert.Empty(log.Lines);

        services.Acts.Owed.Owe(new OwedDrop("Izual", AreaId.PlainsOfDespair, Fell));
        services.BossLoot.ForgetGame();

        Assert.Null(services.Acts.Owed.Drop);
        Assert.Equal(["What Izual dropped is lost with the old game."], log.Lines);
    }
}
