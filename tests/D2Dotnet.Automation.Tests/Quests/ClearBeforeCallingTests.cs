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

    // (Thirteen Doom Knights by a seal and the mercenary among them, dead in 8 s: run4042 00:20:49, 25 December 2026.)
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(13, false)]
    public void Only_a_few_that_nothing_of_theirs_hurts_are_left_to_the_mercenary(int left, bool theirs) => Assert.Equal(theirs, QuestServices.ForTheMercenary(left));

    // (Four seals open and two of their bosses dead, and a new game for the monsters of two emptied levels: run4042 00:22:16, 25 December 2026.)
    [Fact]
    public void A_farming_spot_is_full_while_one_of_its_levels_is()
    {
        AreaId[] spot = [AreaId.Mausoleum, AreaId.Crypt];
        Assert.True(D2Dotnet.Automation.Farming.GoldFarmRun.Full(spot, a => a == AreaId.Crypt));
        Assert.False(D2Dotnet.Automation.Farming.GoldFarmRun.Full(spot, _ => true));
    }

    // (A Storm Caster no spot had a shot at, tried three times over at each of two seals: run4143 03:43:46, 26 December 2026.)
    [Theory]
    [InlineData(100, 0, true)]
    [InlineData(100, 5, false)] // walked for it: a shot from there next
    [InlineData(80, 0, false)] // hurt
    [InlineData(0, 0, false)] // killed
    public void A_round_that_hurt_none_of_them_from_the_same_spot_is_not_done_again(int life, double walked, bool nothing) =>
        Assert.Equal(nothing, QuestServices.NothingCameOfIt([At(1, 112, 100)], [At(1, 112, 100, life: life)], walked));

    // ("Led 7 monsters off the a seal", run4046 00:52:04, 25 December 2026.)
    [Theory]
    [InlineData("a seal", "seal")]
    [InlineData("the Compelling Orb", "Compelling Orb")]
    [InlineData("where Lord De Seis was last seen", "spot where Lord De Seis was last seen")]
    [InlineData("on through River of Flame", "way on through River of Flame")]
    [InlineData("Seal", "Seal")]
    public void The_place_monsters_are_led_off_is_named_as_after_the(string what, string said) => Assert.Equal(said, D2Dotnet.Automation.Combat.LeadOff.Place(what));

    // (Only the Mausoleum was easy enough at level 49, and Diablo's seals were shut for it: run4046 01:00:00, 25 December 2026.)
    [Fact]
    public void While_the_game_is_kept_harder_spots_up_to_their_level_are_farmed_the_easiest_first()
    {
        AreaId[] mausoleum = [AreaId.Mausoleum], pit = [AreaId.PitLevel1], jail = [AreaId.JailLevel1], tombs = [AreaId.TalRashasTomb1];
        int Level(AreaId a) => a switch { AreaId.Mausoleum => 37, AreaId.PitLevel1 => 39, AreaId.JailLevel1 => 41, _ => 50 };
        Assert.Equal([pit, jail], D2Dotnet.Automation.Farming.GoldFarmRun.Harder([tombs, jail, mausoleum, pit], [mausoleum], Level, 49));
    }

    [Fact]
    public void WhatTheObjectCallsItselfIsNotCleared()
    {
        var left = QuestServices.LeftAbout([At(1, 105, 100, MonsterId.Diablo), At(2, 106, 100)], [new Point(100, 100)], m => m.Class == MonsterId.Diablo);
        Assert.Equal([2u], left.Select(m => m.Id.Value));
    }
}
