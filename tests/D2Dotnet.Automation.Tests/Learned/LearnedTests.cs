using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Learned;
using D2Dotnet.Automation.Session;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Learned;

/// <summary>What the bot learns while it runs, kept in its own memory for each character and difficulty apart.</summary>
public sealed class LearnedTests
{
    [Fact]
    public void A_place_is_known_after_ten_packs_that_took_no_more_than_said()
    {
        (string, Difficulty)? who = ("Testing", Difficulty.Nightmare);
        var places = new FoughtPlaces(() => who);
        for (var pack = 0; pack < FoughtPlaces.Enough - 1; pack++)
        {
            places.Note(AreaId.RiverOfFlame, 100, 20);
            places.Note(AreaId.CityOfTheDamned, 10, 200);
        }

        Assert.False(places.Known(AreaId.RiverOfFlame));
        places.Note(AreaId.RiverOfFlame, 100, 20);
        places.Note(AreaId.CityOfTheDamned, 10, 200);
        Assert.True(places.Known(AreaId.RiverOfFlame));
        Assert.False(places.Known(AreaId.CityOfTheDamned));
        who = ("Testing", Difficulty.Hell);
        Assert.False(places.Known(AreaId.RiverOfFlame));
        who = null;
        Assert.False(places.Known(AreaId.RiverOfFlame));
    }

    [Fact]
    public void A_kind_is_measured_after_three_packs_with_it_by_what_it_took_whatever_the_others_did()
    {
        (string, Difficulty)? who = ("Testing", Difficulty.Hell);
        var kinds = new FoughtKinds(() => who);
        for (var pack = 0; pack < FoughtPlaces.Tries; pack++)
        {
            Assert.Null(kinds.Measured(MonsterId.BoneMage4));
            kinds.Note(MonsterId.BoneMage4, 200, 220);
            kinds.Note(MonsterId.Zombie, 200, 0);
        }

        Assert.Equal(1.1, kinds.Measured(MonsterId.BoneMage4)!.Value, 3);
        Assert.Equal(FoughtPlaces.LeastMeasured, kinds.Measured(MonsterId.Zombie));
        Assert.Null(kinds.Measured(MonsterId.Fallen));

        // Expected of those standing somewhere: a pack of a kind as much as it took, one of the kind a quarter of it, one not known nothing.
        static IEnumerable<Monster> Of(MonsterId kind, int many) => Enumerable.Range(1, many).Select(i => new Monster { Class = kind, Id = new UnitId((uint)i) });
        Assert.Equal(220, kinds.Expected(Of(MonsterId.BoneMage4, 9)), 3);
        Assert.Equal(55, kinds.Expected([.. Of(MonsterId.BoneMage4, 1), .. Of(MonsterId.Zombie, 9), .. Of(MonsterId.Fallen, 9)]), 3);

        who = ("Testing", Difficulty.Nightmare);
        Assert.Null(kinds.Measured(MonsterId.Zombie));
        who = null;
        Assert.Null(kinds.Measured(MonsterId.Zombie));
    }

    [Fact]
    public void A_kind_strikes_its_high_share_never_under_a_fight_the_character_died_in_and_one_not_met_takes_its_way_of_fighting_s()
    {
        var shares = new StrikeShares(() => ("Testing", Difficulty.Nightmare), kind => kind == MonsterId.FallenShaman);
        Assert.Equal(1, shares.Of(MonsterId.Zombie));
        // Ten fights of 0.0 to 0.9 of the time striking: the 90th percentile.
        for (var fight = 0; fight < 10; fight++)
            shares.Note(MonsterId.Zombie, 10, fight, died: false);
        shares.Note(MonsterId.Zombie, 0.5, 0.5, died: false); // (too short to tell)
        Assert.Equal(0.8, shares.Of(MonsterId.Zombie), 3);
        // A kind not met: that of its way of fighting; one that shoots, with nobody of its way met: all the time.
        Assert.Equal(0.8, shares.Of(MonsterId.Fallen), 3);
        Assert.Equal(1, shares.Of(MonsterId.FallenShaman));
        // The character died where it struck all the time.
        shares.Note(MonsterId.Zombie, 10, 10, died: true);
        Assert.Equal(1, shares.Of(MonsterId.Zombie), 3);
    }

    [Fact]
    public void Click_points_and_trade_heights_are_learned_over_the_heights_measured_before()
    {
        var learned = new LearnedClicks(new Dictionary<MonsterId, int> { [MonsterId.Akara] = 166 });
        Assert.True(learned.TryGetTradeHeight(MonsterId.Akara, out var height));
        Assert.Equal(166, height);
        Assert.False(learned.TryGetTradeHeight(MonsterId.Asheara, out _));
        learned.SetTradeHeight(MonsterId.Akara, 170);
        Assert.True(learned.TryGetTradeHeight(MonsterId.Akara, out height));
        Assert.Equal(170, height);

        Assert.False(learned.TryGetClickPoint("Corpse", out _));
        learned.SetClickPoint("Corpse", (5, -30));
        Assert.True(learned.TryGetClickPoint("Corpse", out var point));
        Assert.Equal((5, -30), point);
    }

    [Fact]
    public void Socket_counts_are_known_by_the_item_s_fingerprint()
    {
        var known = new KnownSockets();
        Assert.False(known.TryGet("Spetum|Normal||21.0=15", out _));
        known.Set("Spetum|Normal||21.0=15", 3);
        Assert.True(known.TryGet("Spetum|Normal||21.0=15", out var sockets));
        Assert.Equal(3, sockets);
    }

    [Fact]
    public void A_character_plays_the_difficulty_chosen_last_with_them_and_one_not_told_that_chosen_last_with_anyone()
    {
        var folder = Directory.CreateTempSubdirectory("no-saves").FullName;
        try
        {
            var chosen = new ChosenDifficulties(folder);
            Assert.Equal(Difficulty.Normal, chosen.Of("Tester"));
            chosen.Chose("Tester", Difficulty.Hell);
            chosen.Chose("Other", Difficulty.Nightmare);
            Assert.Equal(Difficulty.Hell, chosen.Of("Tester"));
            Assert.Equal(Difficulty.Nightmare, chosen.Of(null));
        }
        finally
        {
            Directory.Delete(folder);
        }
    }
}
