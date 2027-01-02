using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Town;

/// <summary>A dead mercenary brought back in Act 4's town by Tyrael, paid as the shops are, with no trip to Lut Gholein.</summary>
public sealed class ResurrectionTests
{
    [Theory]
    [InlineData(AreaId.PandemoniumFortress, MonsterId.Tyrael2)]
    [InlineData(AreaId.KurastDocks, MonsterId.Asheara)]
    public async Task They_are_brought_back_where_the_character_is_with_the_stash_s_gold_left_where_it_is(AreaId town, MonsterId reviver)
    {
        var f = new Fortress(town, reviver, resurrectRow: 1) { Dead = true };
        await f.HireAsync();
        Assert.Equal([reviver], f.Talks.Distinct());
        Assert.Empty(f.Travels);
        Assert.Equal(0, f.StashUses);
        Assert.False(f.Service.State.MercenaryDead);
    }

    [Fact]
    public async Task Tyrael_s_menu_without_a_Talk_row_is_tried_too()
    {
        var f = new Fortress(AreaId.PandemoniumFortress, MonsterId.Tyrael2, resurrectRow: 0) { Dead = true };
        await f.HireAsync();
        Assert.False(f.Service.State.MercenaryDead);
        Assert.Empty(f.Travels);
    }

    [Fact]
    public async Task When_Tyrael_does_not_the_character_goes_to_Lut_Gholein_and_asks_them_again_at_the_next_visit()
    {
        var f = new Fortress(AreaId.PandemoniumFortress, MonsterId.Tyrael2, resurrectRow: 9) { Dead = true };
        await f.HireAsync();
        Assert.Contains(AreaId.LutGholein, f.Travels);
        f.Talks.Clear();
        f.Service.NoHireUntil = DateTime.MinValue;
        await f.HireAsync();
        Assert.Contains(MonsterId.Tyrael2, f.Talks);
    }

    [Fact]
    public async Task A_bot_started_anew_knows_they_are_dead_and_looks_for_them_no_5_s()
    {
        var again = new Fortress(AreaId.KurastDocks, MonsterId.Asheara, resurrectRow: 1) { SavedDead = true };
        var began = again.Clock.Time.GetUtcNow();
        await again.HireAsync();
        Assert.False(again.Service.State.MercenaryDead);
        Assert.True(again.Clock.Time.GetUtcNow() - began < TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task One_whose_gear_is_theirs_and_who_does_not_follow_is_dead()
    {
        var again = new Fortress(AreaId.PandemoniumFortress, MonsterId.Tyrael2, resurrectRow: 1) { TheirGear = true };
        await again.HireAsync();
        Assert.Equal([MonsterId.Tyrael2], again.Talks.Distinct());
        Assert.Empty(again.Travels);
    }

    /// <summary>30,720 gold for the two minutes from 12:22:57 to 12:24:46, with 57,817 to their name: not again at once.</summary>
    [Theory]
    [InlineData(2, 60_000, true)]
    [InlineData(50, 30_000, false)]
    public async Task After_a_life_of_a_few_minutes_they_are_brought_back_only_with_as_much_gold_again(int minutes, int stash, bool waits)
    {
        var f = new Fortress(AreaId.PandemoniumFortress, MonsterId.Tyrael2, resurrectRow: 1) { Dead = true, Stash = 60_000 };
        await f.HireAsync();
        f.Clock.Fake.Advance(TimeSpan.FromMinutes(minutes));
        f.Dies();
        f.Stash = waits ? 40_000 : stash;
        f.Talks.Clear();
        await f.HireAsync();
        Assert.Equal(waits, f.Talks.Count == 0);
        Assert.Equal(waits, f.Service.State.MercenaryDead);
        if (!waits)
            return;
        Assert.False(f.Service.WaitsForGold());
        f.Stash = stash;
        await f.HireAsync();
        Assert.False(f.Service.State.MercenaryDead);
    }

    // (Thornwyn's Act 1 Rogue was dead at every visit, brought back each time and never swapped: run3853-3857, 22 December 2026.)
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(null, false)]
    public async Task One_of_the_wrong_kind_brought_back_is_swapped_in_the_same_visit(bool? rightKind, bool swapTried)
    {
        var f = new Fortress(AreaId.LutGholein, MonsterId.Greiz, resurrectRow: 1) { Dead = true };
        f.Service.State.RightMercenaryKind = rightKind;
        await f.HireAsync();
        Assert.False(f.Service.State.MercenaryDead);
        // (This hirer's list never opens and no gold is paid: the swap was tried, and the one of before is not taken for a new one.)
        Assert.Equal(swapTried, f.Service.NoHireUntil > DateTime.MinValue);
        Assert.Equal(swapTried ? false : null, f.Service.State.RightMercenaryKind); // (else judged anew in the field)
        Assert.Equal(0, f.Service.State.NextHireEntry);
    }

    // (Aldren's Rogue was level 2 beside a character of level 10: run3948 20:05:52, 23 December 2026.)
    [Theory]
    [InlineData(20, true)]
    [InlineData(40, false)]
    public async Task One_far_below_the_character_is_swapped_once_whatever_their_kind(int level, bool swapTried)
    {
        var f = new Fortress(AreaId.LutGholein, MonsterId.Greiz, resurrectRow: 9) { MercenaryLevel = level };
        f.Service.State.RightMercenaryKind = true;
        await f.HireAsync();
        Assert.Equal(swapTried, f.Service.NoHireUntil > DateTime.MinValue);
        f.Service.NoHireUntil = DateTime.MinValue;
        await f.HireAsync();
        Assert.Equal(DateTime.MinValue, f.Service.NoHireUntil); // (not again at the same level of the character)
    }

    [Theory]
    [InlineData(2, 3, false)]
    [InlineData(2, 4, true)]
    [InlineData(2, 10, true)]
    [InlineData(33, 40, false)]
    [InlineData(0, 40, false)]
    public void Outgrown_is_under_two_thirds_of_the_character_s_level(int mercenary, int character, bool outgrown) =>
        Assert.Equal(outgrown, MercenaryService.IsOutgrown(mercenary, character));

    [GoldenFact]
    public async Task A_bot_started_anew_knows_they_are_of_the_wrong_kind()
    {
        var again = new Fortress(AreaId.LutGholein, MonsterId.Greiz, resurrectRow: 1, GoldenGame.Install!.Data) { Dead = true, SavedDead = true };
        await again.HireAsync();
        Assert.True(again.Service.NoHireUntil > DateTime.MinValue); // (a Rogue of Act 1: the swap tried, as in the test above)
    }

    [Theory]
    [InlineData(ActId.Act2, false)]
    [InlineData(ActId.Act1, true)]
    [InlineData(null, false)] // not seen to die: as before
    public async Task Who_fell_at_once_is_brought_back_in_the_next_act(ActId? diedIn, bool back)
    {
        var town = new Fortress(AreaId.LutGholein, MonsterId.Greiz, resurrectRow: 1) { TheirGear = true };
        var record = town.Service.Deaths!;
        var now = town.Clock.Time.GetUtcNow().UtcDateTime;
        record.BroughtBack("Ayla", Difficulty.Normal, now.AddSeconds(-40));
        record.Died("Ayla", Difficulty.Normal, now.AddSeconds(-20));
        (town.Service.State.MercenaryDead, town.Service.State.DiedIn, town.Service.State.RightMercenaryKind) = (true, diedIn, true);
        Assert.Equal(back, town.Service.WorthBringingBack(60_000));
        await town.HireAsync();
        Assert.Equal(back, town.Talks.Contains(MonsterId.Greiz));
    }

    // (Alive as the bot started, dead 2 minutes later, and 35,475 gold for 33 seconds more: run4450 18:20:30-18:22:15, 29 December 2026.)
    [Theory]
    [InlineData(2, false)]
    [InlineData(15, true)] // a life that paid for itself
    [InlineData(null, false)] // never seen alive: a dear one is not bought blind
    public void Who_was_alive_as_the_bot_started_has_lived_since_then(int? minutes, bool back)
    {
        var town = new Fortress(AreaId.LutGholein, MonsterId.Greiz, resurrectRow: 1) { TheirGear = true };
        var now = town.Clock.Time.GetUtcNow().UtcDateTime;
        (town.Service.State.MercenaryDead, town.Service.State.DiedIn, town.Service.State.RightMercenaryKind) = (true, ActId.Act2, true);
        (town.Service.State.AliveSince, town.Service.State.MercenaryDiedAt) = (minutes is { } m ? now.AddMinutes(-m) : null, now);
        Assert.Equal(back, town.Service.WorthBringingBack(town.Service.ResurrectionCostAtMost()));
    }

    // (42,180 of some 50,000 gold twice in a quarter of an hour, for lives of 98 and 146 seconds: run4475 00:43:36 and run4477 00:59:51, 30 December 2026.)
    [Theory]
    [InlineData(55, 30_000, false)]
    [InlineData(55, 200_000, true)] // the gold for another there too
    [InlineData(12, 2_000, true)] // cheap
    public void A_dear_one_whose_last_life_was_not_seen_is_brought_back_only_with_gold_to_spare(int level, int gold, bool back)
    {
        var town = new Fortress(AreaId.LutGholein, MonsterId.Greiz, resurrectRow: 1) { TheirGear = true };
        (town.Service.State.MercenaryDead, town.Service.State.RightMercenaryKind, town.Service.State.LastLevel) = (true, true, level);
        Assert.Equal(back, town.Service.WorthBringingBack(gold));
    }

    // (Ysmira's Guard, 103 seconds in the Sewers with nothing in their hands: left dead at two visits, so never armed; run3983 08:34:31, 24 December 2026.)
    [Fact]
    public void Who_fell_at_once_without_a_weapon_is_brought_back_to_be_given_one()
    {
        var town = new Fortress(AreaId.LutGholein, MonsterId.Greiz, resurrectRow: 1) { TheirGear = true };
        var record = town.Service.Deaths!;
        var now = town.Clock.Time.GetUtcNow().UtcDateTime;
        record.BroughtBack("Ayla", Difficulty.Normal, now.AddSeconds(-123));
        record.Died("Ayla", Difficulty.Normal, now.AddSeconds(-20));
        (town.Service.State.MercenaryDead, town.Service.State.DiedIn, town.Service.State.RightMercenaryKind) = (true, ActId.Act2, true);
        Assert.False(town.Service.WorthBringingBack(60_000));
        town.Disarm();
        Assert.True(town.Service.WorthBringingBack(60_000));
        Assert.False(town.Service.WorthBringingBack(100));
    }

    // (Their Smoke made while they were dead, and they stayed dead for their last short life without it; run4345 12:51:50, 28 December 2026.)
    [Theory]
    [InlineData(60_000, true, true)]
    [InlineData(60_000, false, false)]
    [InlineData(100, true, false)] // their price is not there
    public void Who_lived_briefly_is_brought_back_for_the_runeword_made_since(int gold, bool waits, bool back)
    {
        var town = new Fortress(AreaId.LutGholein, MonsterId.Greiz, resurrectRow: 1) { TheirGear = true };
        var record = town.Service.Deaths!;
        var now = town.Clock.Time.GetUtcNow().UtcDateTime;
        record.BroughtBack("Ayla", Difficulty.Normal, now.AddSeconds(-100));
        record.Died("Ayla", Difficulty.Normal, now.AddSeconds(-20));
        (town.Service.State.MercenaryDead, town.Service.State.DiedIn, town.Service.State.RightMercenaryKind) = (true, ActId.Act2, true);
        town.Service.RunewordWaits = () => waits;
        Assert.Equal(back, town.Service.WorthBringingBack(gold));
    }

    // (Left dead in town with 57,026 gold, and fetched from the Countess's door 85 s later: run4191 22:47:22, 26 December 2026.)
    [Theory]
    [InlineData(60_000, true, true)]
    [InlineData(60_000, true, false)] // a run that has not looked yet, their death in the save: run4230 07:24:36, 27 December 2026
    [InlineData(100, false, true)] // not paid for: no gold is farmed for them either
    public async Task Who_fell_soon_is_brought_back_in_the_town_visit_before_a_boss_when_paid_for(int stash, bool back, bool seen)
    {
        var town = new Fortress(AreaId.LutGholein, MonsterId.Greiz, resurrectRow: 1) { TheirGear = true, Stash = stash, SavedDead = true };
        var record = town.Service.Deaths!;
        var now = town.Clock.Time.GetUtcNow().UtcDateTime;
        record.BroughtBack("Ayla", Difficulty.Normal, now.AddMinutes(-9));
        record.Died("Ayla", Difficulty.Normal, now.AddMinutes(-2));
        (town.Service.State.MercenaryDead, town.Service.State.RightMercenaryKind) = (seen ? true : null, true);
        town.Service.BossNext();
        Assert.Equal(back, town.Service.State.NeededForBoss);
        await town.HireAsync();
        Assert.Equal(back, town.Talks.Contains(MonsterId.Greiz));
        // (Dead again within ten minutes of it: the boss without them.)
        (town.Service.State.MercenaryDead, town.Service.State.NeededForBoss) = (true, false);
        town.Service.BossNext();
        Assert.False(town.Service.State.NeededForBoss);
    }

    // (41,070 gold a time for a boss three levels off, dead within two and a half minutes on the way each time: run4468 22:52:52-22:57:54, run4469 23:07:08-23:08:37, 29 December 2026;
    // and 16 s into the boss's own level, run4480 01:55:08, the day after.)
    [Theory]
    [InlineData(75, 35_000, 1, false)]
    [InlineData(75, 60_000, 1, false)] // twice their price: run4471 23:26:01
    [InlineData(75, 60_000, 3, true)] // and a way not won alone: run4624 20:32:03, 1 January 2027
    [InlineData(75, 45_000, 3, false)] // none left for the boss (22,690 for one of the character's level, 55)
    [InlineData(75, 1_000_000, 1, true)] // gold to spare
    [InlineData(12, 35_000, 1, true)] // cheap
    public void Who_dies_on_the_way_is_not_brought_back_in_town_for_the_boss_at_its_end(int level, int stash, int missed, bool back)
    {
        var town = new Fortress(AreaId.PandemoniumFortress, MonsterId.Tyrael2, resurrectRow: 1) { TheirGear = true, Stash = stash };
        var record = town.Service.Deaths!;
        var now = town.Clock.Time.GetUtcNow().UtcDateTime;
        record.BroughtBack("Ayla", Difficulty.Normal, now.AddMinutes(-9));
        record.Died("Ayla", Difficulty.Normal, now.AddMinutes(-6));
        (town.Service.State.MercenaryDead, town.Service.State.RightMercenaryKind, town.Service.State.LastLevel, town.Service.State.TriesMissed) = (true, true, level, missed);
        town.Service.BossNext(AreaId.RiverOfFlame);
        Assert.Equal(back, town.Service.State.NeededForBoss || town.Service.WorthBringingBack(stash));
        // At its door they are, with the gold there.
        town.Service.State.NeededForBoss = true;
        Assert.True(town.Service.WorthBringingBack(stash));
    }

    // (Osmund at Baal's throne, the potions taking the gold below their price twice: 18:14:55 and 19:54:52, 1 January 2027.)
    [GoldenTheory]
    [InlineData(AreaId.RiverOfFlame, 10, true)]
    [InlineData(AreaId.RiverOfFlame, 30_000, true)] // the gold for two, one of them for the guards
    [InlineData(AreaId.OuterSteppes, 10, false)] // the boss a walk off still
    [InlineData(AreaId.RiverOfFlame, -10, false)] // not paid for
    public async Task With_a_portal_by_the_boss_the_last_of_the_gold_goes_to_the_mercenary(AreaId portal, int over, bool back)
    {
        var town = new Fortress(AreaId.PandemoniumFortress, MonsterId.Tyrael2, resurrectRow: 1, GoldenGame.Install!.Data) { TheirGear = true };
        var record = town.Service.Deaths!;
        var now = town.Clock.Time.GetUtcNow().UtcDateTime;
        record.BroughtBack("Ayla", Difficulty.Normal, now.AddMinutes(-29));
        record.Died("Ayla", Difficulty.Normal, now.AddMinutes(-26));
        (town.Service.State.MercenaryDead, town.Service.State.RightMercenaryKind, town.Service.State.LastLevel) = (true, true, 55);
        town.Portal.Remember(portal);
        town.Stash = town.Service.ResurrectionCostAtMost() + over - 2_000;
        town.Service.BossNext(AreaId.RiverOfFlame);
        Assert.Equal(back, town.Service.State.NeededForBoss);
        // (And paid in the same visit, not kept back for the potions then: run4683 14:21:02, 2 January 2027.)
        await town.HireAsync();
        Assert.Equal(back, town.Talks.Contains(MonsterId.Tyrael2));
    }

    // (A level 76 priced as the character's 79 by a bot started since: 46,800 for 43,320 gold, run4621 19:54:52, 1 January 2027.)
    [GoldenFact]
    public void The_dead_cost_by_the_level_the_save_tells()
    {
        var save = new SavedMercenary(0, 1_000_000, true);
        var data = GoldenGame.Install!.Data;
        var level = new D2Dotnet.Data.Hirelings(data).Of(save)!.Level;
        var town = new Fortress(AreaId.LutGholein, MonsterId.Greiz, resurrectRow: 1, data) { SavedDead = true };
        Assert.InRange(level, 2, 54);
        Assert.Equal(MercenaryService.ResurrectionCostAtMost(level), town.Service.ResurrectionCostAtMost());
    }

    // (29,983 gold before the sale, 43,002 more from it, and to Mephisto alone: run4353 14:20:25-14:20:36, 28 December 2026.)
    [Theory]
    [InlineData(true)]
    [InlineData(false)] // no boss ahead: a short life is paid for no sooner for a sale
    public async Task What_the_visit_s_sale_brings_pays_for_the_mercenary_before_a_boss(bool boss)
    {
        var town = new Fortress(AreaId.LutGholein, MonsterId.Greiz, resurrectRow: 1) { TheirGear = true, Stash = 100 };
        var record = town.Service.Deaths!;
        var now = town.Clock.Time.GetUtcNow().UtcDateTime;
        record.BroughtBack("Ayla", Difficulty.Normal, now.AddMinutes(-9));
        record.Died("Ayla", Difficulty.Normal, now.AddMinutes(-2));
        (town.Service.State.MercenaryDead, town.Service.State.RightMercenaryKind) = (true, true);
        if (boss)
            town.Service.BossNext();
        Assert.Equal(boss, await town.Service.HireMercenaryAsync(null!));
        Assert.DoesNotContain(MonsterId.Greiz, town.Talks);
        // (A first sale that brings too little: asked again after the next; run4457 20:25:55, 29 December 2026.)
        town.Stash = 200;
        if (boss)
            Assert.True(await town.Service.HireWithSaleGoldAsync(null!));
        town.Stash = town.Service.ResurrectionCostAtMost();
        await town.Service.HireWithSaleGoldAsync(null!);
        Assert.Equal(boss, town.Talks.Contains(MonsterId.Greiz));
    }

    // (The Durance of Hate walked into alone with 49,819 gold: run4082 11:10:22, 25 December 2026.)
    [Fact]
    public async Task Who_was_missed_on_a_try_that_drove_the_character_out_is_brought_back_for_the_next()
    {
        var town = new Fortress(AreaId.LutGholein, MonsterId.Greiz, resurrectRow: 1) { TheirGear = true };
        var record = town.Service.Deaths!;
        var now = town.Clock.Time.GetUtcNow().UtcDateTime;
        record.BroughtBack("Ayla", Difficulty.Normal, now.AddSeconds(-90));
        record.Died("Ayla", Difficulty.Normal, now.AddSeconds(-20));
        (town.Service.State.MercenaryDead, town.Service.State.DiedIn, town.Service.State.RightMercenaryKind) = (true, ActId.Act2, true);
        await town.Service.AfterEnteringAsync(null!);
        var price = town.Service.ResurrectionCostAtMost();
        Assert.False(town.Service.WorthBringingBack(2 * price - 1));
        town.Service.State.TriesMissed = 1;
        Assert.True(town.Service.WorthBringingBack(2 * price - 1));
        Assert.False(town.Service.WorthBringingBack(price - 1));
    }

    // (41,070 gold paid with some 52,000 there, the belt filled from the rest, and off to the Jail for gold nine seconds later: run4613 16:39:41-16:39:48, 1 January 2027.)
    [Theory]
    [InlineData(42_180, 9_000, 60_180)]
    [InlineData(2_430, 9_000, 11_430)] // cheap
    public void A_dear_one_is_brought_back_with_this_visit_s_potions_and_the_next_s_paid_for(int price, int visit, int gold) =>
        Assert.Equal(gold, MercenaryService.WithPotionsPaid(price, visit));

    // (Paid for before Lord De Seis, dead 6 s into that fight, the Grand Vizier still to come: run4053 02:38:44, 25 December 2026.)
    [Fact]
    public void Their_price_is_kept_for_a_boss_ahead_that_only_they_can_hurt()
    {
        var town = new Fortress(AreaId.LutGholein, MonsterId.Greiz, resurrectRow: 1) { TheirGear = true };
        (town.Service.State.MercenaryDead, town.Service.State.RightMercenaryKind, town.Service.State.LastLevel) = (true, true, 12);
        var price = town.Service.ResurrectionCostAtMost();
        Assert.True(town.Service.WorthBringingBack(2 * price - 1));
        town.Service.State.KeptForImmune = true;
        Assert.False(town.Service.WorthBringingBack(2 * price - 1));
        Assert.True(town.Service.WorthBringingBack(2 * price));
        // That boss is next.
        town.Service.State.NeededAgainstImmunes = true;
        Assert.True(town.Service.WorthBringingBack(price));
    }

    // (One ordinary Horadrim Ancient left behind on the way through a level, and nearly all the gold paid: run4615 17:20:23, 1 January 2027.)
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public async Task A_dear_one_is_brought_back_at_any_price_for_a_boss_or_what_holds_the_way_and_not_for_one_met_in_passing(bool boss, bool holdsTheWay, bool worth)
    {
        var town = new Fortress(AreaId.Harrogath, MonsterId.QualKehk, resurrectRow: 1) { TheirGear = true };
        var state = town.Service.State;
        (state.MercenaryDead, state.RightMercenaryKind, state.LastLevel) = (true, true, 78);
        (state.NeededAgainstImmunes, state.BossNeedsThem, state.HoldsTheWay) = (true, boss, holdsTheWay);
        var price = town.Service.ResurrectionCostAtMost();
        Assert.True(town.Service.WorthBringingBack(MercenaryService.WithPotionsPaid(price, 0)));
        Assert.Equal(worth, town.Service.WorthBringingBack(price - 1));
        await town.Service.AfterEnteringAsync(null!); // a new game
        Assert.False(state.HoldsTheWay);
    }

    // (Bought with the last of the gold, dead half a minute into the fight, and the boss's life back when the next was paid for: run4060 04:53-05:02, 25 December 2026.)
    [Theory]
    [InlineData(true, 3_000, true)]
    [InlineData(true, 200_000, false)] // the next is paid for
    [InlineData(false, 3_000, false)]
    public async Task Before_a_boss_only_they_can_hurt_the_next_resurrection_is_gold_to_farm_too(bool boss, int left, bool asked)
    {
        var f = new Fortress(AreaId.PandemoniumFortress, MonsterId.Tyrael2, resurrectRow: 1) { Dead = true, Stash = 250_000, LeftOnceBought = left };
        (f.Service.State.NeededAgainstImmunes, f.Service.State.NextPricedToo) = (boss, boss);
        await f.HireAsync();
        Assert.False(f.Service.State.MercenaryDead);
        Assert.Equal(asked ? "the mercenary's next resurrection" : null, f.Funds.Open?.ForWhat);
        Assert.False(f.Service.State.NextPricedToo);
    }

    // (Diablo's first round alone, with 38,844 gold: run3969 00:47:00, 24 December 2026.)
    [Fact]
    public async Task Who_fell_at_once_is_brought_back_in_a_new_game()
    {
        var town = new Fortress(AreaId.LutGholein, MonsterId.Greiz, resurrectRow: 1) { TheirGear = true };
        var record = town.Service.Deaths!;
        var now = town.Clock.Time.GetUtcNow().UtcDateTime;
        record.BroughtBack("Ayla", Difficulty.Normal, now.AddSeconds(-40));
        record.Died("Ayla", Difficulty.Normal, now.AddSeconds(-20));
        (town.Service.State.MercenaryDead, town.Service.State.DiedIn, town.Service.State.RightMercenaryKind) = (true, ActId.Act2, true);
        Assert.False(town.Service.WorthBringingBack(60_000));
        await town.Service.AfterEnteringAsync(null!);
        Assert.True(town.Service.WorthBringingBack(60_000));
    }

    // (An hour of farming for each 20 to 90 seconds of them among the High Council of Hell: run4233 08:06:55, 27 December 2026.)
    [Theory]
    [InlineData(false, 20, false)]
    [InlineData(true, 20, true)] // nothing but them hurts what is left
    [InlineData(false, 7_200, true)] // hours ago
    public async Task No_gold_is_farmed_for_one_who_fell_at_once_here(bool onlyThey, int ago, bool asked)
    {
        var town = new Fortress(AreaId.LutGholein, MonsterId.Greiz, resurrectRow: 1) { TheirGear = true, Stash = 100 };
        var record = town.Service.Deaths!;
        var now = town.Clock.Time.GetUtcNow().UtcDateTime;
        record.BroughtBack("Ayla", Difficulty.Normal, now.AddSeconds(-20 - ago));
        record.Died("Ayla", Difficulty.Normal, now.AddSeconds(-ago));
        // (Level 35: a price that ten minutes earn, more than the gold there. A dear one is not farmed for however long ago: No_dear_price_is_farmed_for_one_who_lived_a_few_minutes_here.)
        (town.Service.State.MercenaryDead, town.Service.State.DiedIn, town.Service.State.RightMercenaryKind, town.Service.State.LastLevel) = (true, ActId.Act2, true, 35);
        // (A monster in the field that the character cannot hurt is no reason, a boss is.)
        (town.Service.State.NeededForBoss, town.Service.State.NeededAgainstImmunes, town.Service.State.BossNeedsThem) = (true, true, onlyThey);
        await town.Service.AfterEnteringAsync(null!); // a new game
        await town.HireAsync();
        Assert.Equal(asked, town.Funds.Open is not null);
    }

    // (85 minutes of farming for some minutes among the Ancients of Hell: run4261 14:56:42, 27 December 2026.)
    [Theory]
    [InlineData(5, false, false)]
    [InlineData(5, true, true)] // nothing but them hurts what is left
    [InlineData(20, false, true)] // a life that paid
    [InlineData(0, false, false)] // none seen since the bot started
    [InlineData(0, true, true)]
    public async Task No_dear_price_is_farmed_for_one_who_lived_a_few_minutes_here(int minutes, bool onlyThey, bool asked)
    {
        var town = new Fortress(AreaId.LutGholein, MonsterId.Greiz, resurrectRow: 1) { TheirGear = true, Stash = 100 };
        var record = town.Service.Deaths!;
        var now = town.Clock.Time.GetUtcNow().UtcDateTime;
        if (minutes > 0)
        {
            record.BroughtBack("Ayla", Difficulty.Normal, now.AddMinutes(-70 - minutes));
            record.Died("Ayla", Difficulty.Normal, now.AddMinutes(-70));
        }

        (town.Service.State.MercenaryDead, town.Service.State.DiedIn, town.Service.State.RightMercenaryKind) = (true, ActId.Act2, true);
        (town.Service.State.BossNeedsThem, town.Service.State.LastLevel) = (onlyThey, 55);
        // (A monster in the field that the character cannot hurt is no reason to farm, and is gone with its game.)
        town.Service.State.NeededAgainstImmunes = true;
        await town.Service.AfterEnteringAsync(null!); // a new game
        Assert.Equal(onlyThey, town.Service.State.NeededAgainstImmunes);
        town.Service.State.NeededAgainstImmunes = true; // (another met in this one)
        await town.HireAsync();
        Assert.Equal(asked, town.Funds.Open is not null);
    }

    // (Seven tries at the Worldstone Keep alone, the gold going down all the while: run4625 20:47:01-20:54:02, 1 January 2027.)
    [Theory]
    [InlineData(2, AreaId.RiverOfFlame, 30_000, false, false)]
    [InlineData(3, AreaId.RiverOfFlame, 30_000, false, true)]
    [InlineData(3, AreaId.RiverOfFlame, 15_000, true, true)] // wanted for the boss already, and their price not there: run4683 14:27:15, 2 January 2027
    [InlineData(3, null, 30_000, false, false)] // no boss ahead
    public async Task Gold_is_farmed_for_who_was_missed_on_three_ways_to_a_boss(int missed, AreaId? boss, int stash, bool wanted, bool asked)
    {
        var town = new Fortress(AreaId.LutGholein, MonsterId.Greiz, resurrectRow: 1) { TheirGear = true, Stash = stash };
        (town.Service.State.MercenaryDead, town.Service.State.RightMercenaryKind, town.Service.State.LastLevel, town.Service.State.TriesMissed) = (true, true, 55, missed);
        town.Service.State.NeededForBoss = wanted;
        town.Service.BossNext(boss);
        await town.HireAsync();
        // (And before the quest broken off on that way is gone back to.)
        Assert.Equal((asked, asked), (town.Funds.Open is not null, town.Service.ComesBeforeTheQuest));
    }

    // (Out of the portal among ten in the Halls of Pain, dead 1.2 s later: run4672 12:10:52, 2 January 2027.)
    [Theory]
    [InlineData(AreaId.HallsOfPain, 10, true)]
    [InlineData(AreaId.HallsOfPain, 1, false)]
    [InlineData(null, 10, false)] // by the waypoint
    public async Task None_is_brought_back_for_the_way_while_it_leads_back_out_among_a_pack(AreaId? portal, int round, bool dead)
    {
        var town = new Fortress(AreaId.LutGholein, MonsterId.Greiz, resurrectRow: 1) { TheirGear = true, Stash = 90_000 };
        if (portal is { } there)
            town.Portal.Remember(there);
        town.Portal.StoodRound = round;
        (town.Service.State.MercenaryDead, town.Service.State.RightMercenaryKind, town.Service.State.LastLevel, town.Service.State.TriesMissed) = (true, true, 55, 3);
        town.Service.BossNext(AreaId.RiverOfFlame);
        await town.HireAsync();
        Assert.Equal(dead, town.Service.State.MercenaryDead == true);
    }

    // (Osmund's trip from Kurast to Greiz for the same list, a restart after the one before: run4112 19:16:41, 25 December 2026.)
    [Fact]
    public async Task A_hire_list_without_the_kind_wanted_is_kept_in_mind_for_hours()
    {
        Fortress Started()
        {
            var town = new Fortress(AreaId.KurastDocks, MonsterId.Asheara, resurrectRow: 1) { MercenaryLevel = 55 };
            town.Service.State.RightMercenaryKind = false;
            return town;
        }

        var first = Started();
        await first.HireAsync();
        Assert.Contains(AreaId.LutGholein, first.Travels);
        var again = Started();
        again.Service.NoneOfTheKindUntil = again.Clock.Time.GetUtcNow().UtcDateTime.AddHours(3);
        await again.HireAsync();
        Assert.Empty(again.Travels);
        again.Clock.Fake.Advance(TimeSpan.FromHours(4));
        await again.HireAsync();
        Assert.Contains(AreaId.LutGholein, again.Travels);
    }

    /// <summary>A town whose reviver's menu has its Resurrect row at a given place, worked by the keys.</summary>
    private sealed class Fortress : IGameInput, INpcDialogOpener, IObjectUse, ITraveler, IActMap
    {
        private readonly MonsterId _reviver;
        private readonly int _resurrectRow;
        private readonly FakeGame _game = new();
        private MonsterId _talking;
        private int _row;

        public Fortress(AreaId town, MonsterId reviver, int resurrectRow, GameDatabase? data = null)
        {
            (Town, _reviver, _resurrectRow) = (town, reviver, resurrectRow);
            _game.Player = new MainPlayer
            {
                Class = CharacterClass.Sorceress, Area = town, IsMainPlayer = true, Name = "Ayla", Position = new Point(100, 100),
                BaseStats = new StatList([new Stat(StatId.Level, 55)]),
            };
            _game.Inventory = new Inventory { Gold = 2_000, StashGold = [60_000] };
            var host = TestHost.Over(_game, services => (data is null ? services : services.AddSingleton(data).AddSingleton(_game.ReaderOver(data))).AddSingleton<IGameClock>(Clock).AddSingleton<IGameInput>(this).AddSingleton<INpcDialogOpener>(this)
                .AddSingleton<IObjectUse>(this).AddSingleton<ITraveler>(this).AddSingleton<IActMap>(this)
                .AddSingleton<IWaypointRegistry>(new Everywhere()));
            (Portal, Service, Funds) = (host.GetRequiredService<PortalTracker>(), host.GetRequiredService<MercenaryService>(), host.GetRequiredService<D2Dotnet.Automation.Farming.FundsRequests>());
            Clock.Fake.Advance(TimeSpan.FromMinutes(5)); // (the game that long under way: a death before it was in another)
        }

        public FakeClock Clock { get; } = new();

        public PortalTracker Portal { get; }

        public MercenaryService Service { get; }

        public D2Dotnet.Automation.Farming.FundsRequests Funds { get; }

        /// <summary>What the stash holds once they are paid for (null: as before).</summary>
        public int? LeftOnceBought { get; init; }

        public bool? Dead { init => Service.State.MercenaryDead = value; }

        /// <summary>The save says that they, a Rogue of Act 1, are dead.</summary>
        public bool SavedDead { init => _game.Save = Saves.Of("Ayla", new SavedMercenary(0, 1_000_000, value)); }

        public bool Poor { init => _game.Inventory = new Inventory { Gold = 100 }; }

        public int Stash { set => _game.Inventory = _game.Inventory with { StashGold = [value] }; }

        public int MercenaryLevel
        {
            init => _game.Monsters.Add(new Monster { Id = new UnitId(9), Class = MonsterId.Guard, Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.Level, value)]) });
        }

        public void Dies()
        {
            _game.Monsters.Clear();
            (Service.State.MercenaryDead, Service.State.MercenaryDiedAt) = (true, Clock.Time.GetUtcNow().UtcDateTime);
        }

        public bool TheirGear
        {
            init => _game.Inventory = _game.Inventory with { Items = [new Item { Id = new UnitId(50), Class = ItemId.Cap, Location = ItemLocation.Mercenary },
                new Item { Id = new UnitId(51), Class = ItemId.Spear, Info = new ItemInfo(ItemId.Spear, ItemKind.Weapon, "Spear", "", "", "", "", "", "weap", 1, 1, 0, 0), Location = ItemLocation.Mercenary }] };
        }

        /// <summary>Their gear without a weapon in it.</summary>
        public void Disarm() => _game.Inventory = _game.Inventory with { Items = [.. _game.Inventory.Items.Where(i => i.Class != ItemId.Spear)] };

        public List<MonsterId> Talks { get; } = [];

        public List<AreaId> Travels { get; } = [];

        public int StashUses { get; private set; }

        public AreaId Town { get; private set; }

        public GeneratedAct Act => new() { Levels = [new MapLevel { Id = Town }] };

        public GeneratedAct? KnownAct => Act;

        public Task HireAsync() => Service.HireMercenaryAsync(null!);

        public Task<bool> OpenDialogAsync(MonsterId npc, CancellationToken cancellationToken = default)
        {
            Talks.Add(npc);
            (_talking, _row) = (npc, 0);
            _game.Menus = new OpenMenus { NpcInteract = true };
            return Task.FromResult(true);
        }

        public Task CloseDialogAsync(CancellationToken cancellationToken = default)
        {
            _game.Menus = default;
            return Task.CompletedTask;
        }

        public void PressKey(int virtualKey)
        {
            if (virtualKey == VirtualKeys.Home)
                _row = 0;
            else if (virtualKey == VirtualKeys.Down)
                _row++;
            else if (virtualKey == VirtualKeys.Return && _talking == _reviver && _row == _resurrectRow)
            {
                if (LeftOnceBought is { } left)
                    Stash = left;
                _game.Monsters.Add(new Monster { Id = new UnitId(9), Class = MonsterId.Rogue2, Stats = new StatList([new Stat(StatId.Life, 100)]) });
            }
        }

        public Task<bool> UseObjectAsync(ObjectId objectClass, Func<bool>? until = null, UnitId? only = null, CancellationToken cancellationToken = default)
        {
            StashUses++;
            return Task.FromResult(false);
        }

        public bool HasRouteToTown(AreaId from) => true;

        public Task TravelToAsync(AreaId area, bool fight = true, CancellationToken cancellationToken = default)
        {
            Travels.Add(Town = area);
            return Task.CompletedTask;
        }

        public Task GoToAsync(Point target, int arriveWithin, Func<bool>? until = null, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void AimAt((int X, int Y) screen)
        {
        }

        public void LeftClick()
        {
        }

        public void RightClick()
        {
        }

        public void ShiftLeftClick()
        {
        }

        public void RightClickStandingStill()
        {
        }

        public void ShiftPressKey(int virtualKey)
        {
        }

        public void TypeText(string text)
        {
        }

        public T Peek<T>((int X, int Y) screen, Func<T> read) => read();
    }

    private sealed class Everywhere : IWaypointRegistry
    {
        public IReadOnlySet<AreaId> Known(MainPlayer player) => new HashSet<AreaId>();

        public bool Has(MainPlayer player, AreaId area) => true;

        public bool HasBeenInAct(ActId act, ActId current) => true;

        public IReadOnlyList<AreaId> WaypointsOf(ActId act) => [];

        public void Remember(AreaId area)
        {
        }

        public bool Forget(AreaId area) => false;
    }
}
