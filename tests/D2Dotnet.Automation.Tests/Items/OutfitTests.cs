using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>The best whole outfit of all there is, for several classes: two hands weighed as a pair, steps, sets, what pieces ask.</summary>
public sealed class OutfitTests
{
    private static GameDatabase Data => GoldenGame.Install!.Data;

    // 2026-12-14, run 2697: Spirit made in a Claymore (+102) though a Broad Sword's leaves a hand for a shield (+298 with theirs).
    [GoldenFact]
    public void A_Spirit_sword_with_a_shield_beats_a_Spirit_Claymore()
    {
        var character = Character(CharacterClass.Sorceress, 65, 85);
        var claymore = Made("Spirit", "clm", 1, 4, GemSlot.Weapon) with { Location = ItemLocation.Equipped };
        var (sword, shield) = (Made("Spirit", "bsd", 2, 4, GemSlot.Weapon), Made("Ancients' Pledge", "lrg", 3, 3, GemSlot.Shield) with { Location = ItemLocation.SharedStash });
        var outfits = Outfits(character);
        Assert.Equal([claymore.Id], outfits.Best(character, [claymore, shield]).Pieces.Select(p => p.Id));
        // (The shield waits in the stash for its sword.)
        Assert.True(outfits.Keeps(shield, character, [claymore, shield]));
        var gain = outfits.Adds([sword], character, [claymore, shield]);
        Assert.Equal([sword.Id, shield.Id], gain.With.Pieces.Select(p => p.Id));
        Assert.True(gain.Gain > 60, $"{gain.Gain}");
        Assert.StartsWith("the Spirit Broad Sword with the Ancients' Pledge Large Shield beats the Spirit Claymore: ", gain.Why, StringComparison.Ordinal);
        Assert.Contains("to all resistances", gain.Why, StringComparison.Ordinal);
        // The same against a two-handed one offered to them who has the pair.
        Assert.Equal(0, outfits.Adds([claymore with { Location = ItemLocation.Ground }], character, [sword with { Location = ItemLocation.Equipped }, shield]).Gain);
    }

    // (Three pieces just taken from the stash were looked for in it again; run4660 09:10:43, 2 January 2027.)
    [GoldenFact]
    public void The_same_outfit_asked_for_again_has_its_pieces_where_they_lie_now()
    {
        var character = Character(CharacterClass.Sorceress, 65, 85);
        var outfits = Outfits(character);
        var sword = Made("Spirit", "bsd", 2, 4, GemSlot.Weapon) with { Location = ItemLocation.Stash };
        Assert.Equal(ItemLocation.Stash, Assert.Single(outfits.Best(character, [sword]).Pieces).Location);
        Assert.Equal(ItemLocation.Inventory, Assert.Single(outfits.Best(character, [sword with { Location = ItemLocation.Inventory }]).Pieces).Location);
    }

    // (A dagger in hand, the Spirit sword on the swap; run4660 09:11:55, 2 January 2027.)
    [GoldenFact]
    public void The_better_weapons_left_on_the_swap_are_told()
    {
        var character = Character(CharacterClass.Sorceress, 65, 85);
        var outfits = Outfits(character);
        Item In(Item item, int hand) => item with { Location = ItemLocation.Equipped, Position = new Point(hand, 0) };
        var (sword, dirk) = (Made("Spirit", "bsd", 2, 4, GemSlot.Weapon), Piece("dir", 3, (StatId.MaxLife, 1)));
        Assert.True(outfits.IsBetterInOtherHands(character, [In(sword, WeaponSkills.SwapWeaponHand), In(dirk, WeaponSkills.WeaponHand)]));
        Assert.False(outfits.IsBetterInOtherHands(character, [In(dirk, WeaponSkills.SwapWeaponHand), In(sword, WeaponSkills.WeaponHand)]));
    }

    [GoldenFact]
    public void The_last_percents_of_a_step_are_worth_all_and_more_are_worth_nothing()
    {
        var character = Character(CharacterClass.Sorceress, 65, 85);
        var outfits = Outfits(character);
        Item Ring(uint id, int cast, int life) => Piece("rin", id, (StatId.FasterCastRate, cast), (StatId.MaxLife, life));
        var gloves = Piece("lgl", 9, (StatId.FasterCastRate, 10));
        // 20% is a step of theirs: the ten of the second ring reach it with the gloves' ten; a third ten is worth nothing to them.
        var (ten, life) = (Ring(1, 10, 0), Ring(2, 0, 12));
        Assert.Contains(outfits.Best(character, [gloves, ten, life, Ring(3, 0, 11)]).Pieces, p => p.Id == ten.Id);
        var amulet = Piece("amu", 10, (StatId.FasterCastRate, 10));
        Assert.DoesNotContain(outfits.Best(character, [gloves, amulet, ten, life, Ring(3, 0, 11)]).Pieces, p => p.Id == ten.Id);
        Assert.Equal((20, 20, 37), (Breakpoints.Reached(RateKind.Cast, character.Class, 20), Breakpoints.Reached(RateKind.Cast, character.Class, 36), Breakpoints.Reached(RateKind.Cast, character.Class, 37)));
    }

    [Fact]
    public void A_cast_step_is_worth_the_casts_it_adds_and_every_percent_never_less_for_every_class()
    {
        foreach (var characterClass in Enum.GetValues<CharacterClass>())
        {
            var needs = new GearNeeds { Class = characterClass, Caster = true };
            for (var percent = 0; percent <= 250; percent++)
            {
                var totals = new GearTotals(0, 0, 0, 0, percent, 0, 0, 0);
                Assert.True(GearValue.Smooth(totals, needs) >= GearValue.Whole(totals, needs) - 1e-9, $"{characterClass} at {percent}%");
            }
        }

        // A Sorceress's 20% takes their cast from 13 frames to 11: 18% more casts, 2.1 a percent.
        var character = new GearNeeds { Class = CharacterClass.Sorceress, Caster = true };
        Assert.Equal(2.1 * 100 * (13.0 / 11 - 1), GearValue.Whole(new GearTotals(0, 0, 0, 0, 25, 0, 0, 0), character), 6);
    }

    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress, "Stealth", true)]
    [InlineData(CharacterClass.Sorceress, "Peace", false)]
    [InlineData(CharacterClass.Amazon, "Stealth", true)]
    [InlineData(CharacterClass.Warlock, "Smoke", false)]
    [InlineData(CharacterClass.Necromancer, "Stealth", true)]
    public void The_guides_picks_for_their_build_are_told_from_the_others(CharacterClass characterClass, string runeword, bool picked)
    {
        var gear = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default);
        var armour = Made(runeword, "brs", 1, Data.Runewords.First(r => r.Name == runeword).Runes.Count, GemSlot.Helm);
        Assert.Equal(picked, gear.IsGuidePick(armour, gear.NeedsOf(characterClass)));
        Assert.False(gear.IsGuidePick(armour, gear.MercenaryNeeds()));
    }

    [GoldenTheory]
    [InlineData(Difficulty.Hell, true)]
    [InlineData(Difficulty.Normal, false)] // (a monster there has less life than the pike's blow takes)
    public void Crushing_Blow_counts_for_a_guard_by_the_life_of_the_monsters_they_meet(Difficulty difficulty, bool strength)
    {
        var gear = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default);
        gear.Difficulty = difficulty;
        double Score(string runeword) => gear.MercenaryScore(Made(runeword, "pik", 1, Data.Runewords.First(r => r.Name == runeword).Runes.Count, GemSlot.Weapon)) ?? 0;
        Assert.True(strength == Score("Strength") > Score("Honor"), $"Strength {Score("Strength"):F0}, Honor {Score("Honor"):F0}, a Crushing Blow {gear.MercenaryNeeds().CrushedLife:F0}");
    }

    // (The guard's Obedience, 40 % Crushing Blow, was to go for an Honor in a War Pike: run4546 21:07:07, 30 December 2026.)
    [GoldenFact]
    public void A_guard_in_Hell_keeps_their_Obedience_before_an_Honor_in_a_better_pike()
    {
        var gear = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default);
        gear.Difficulty = Difficulty.Hell;
        double Score(string runeword, string pike) => gear.MercenaryScore(Made(runeword, pike, 1, Data.Runewords.First(r => r.Name == runeword).Runes.Count, GemSlot.Weapon)) ?? 0;
        Assert.True(Score("Obedience", "pik") > Score("Honor", "7p7"), $"Obedience {Score("Obedience", "pik"):F0}, Honor {Score("Honor", "7p7"):F0}");
    }

    [GoldenFact]
    public void A_Sorceress_wears_the_guides_Stealth_not_Peace()
    {
        var character = Character(CharacterClass.Sorceress, 65, 85);
        var (stealth, peace) = (Made("Stealth", "brs", 1, 2, GemSlot.Helm), Made("Peace", "brs", 2, 3, GemSlot.Helm));
        Assert.Contains(Outfits(character).Best(character, [stealth, peace]).Pieces, p => p.Id == stealth.Id);
    }

    [Theory]
    [InlineData(RateKind.Cast, CharacterClass.Sorceress, new[] { 9, 20, 37, 63, 105, 200 })]
    [InlineData(RateKind.Cast, CharacterClass.Paladin, new[] { 9, 18, 30, 48, 75, 125 })]
    [InlineData(RateKind.HitRecovery, CharacterClass.Amazon, new[] { 6, 13, 20, 32, 52, 86, 174 })]
    [InlineData(RateKind.HitRecovery, CharacterClass.Assassin, new[] { 7, 15, 27, 48, 86, 200 })]
    [InlineData(RateKind.HitRecovery, CharacterClass.Warlock, new[] { 5, 10, 16, 26, 39, 56, 86, 152, 377 })]
    [InlineData(RateKind.Block, CharacterClass.Barbarian, new[] { 9, 20, 42, 86, 280 })]
    [InlineData(RateKind.Block, CharacterClass.Sorceress, new[] { 7, 15, 27, 48, 86, 200 })]
    public void The_steps_are_the_guides(RateKind rate, CharacterClass characterClass, int[] steps) =>
        Assert.Equal(steps, Breakpoints.Steps(rate, characterClass));

    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Paladin)]
    public void A_rings_Strength_lets_their_hold_the_sword_and_goes_on_first(CharacterClass characterClass)
    {
        // A Broad Sword asks 48.
        var character = Character(characterClass, 65, 40);
        var outfits = Outfits(character);
        var (sword, ring) = (Made("Spirit", "bsd", 2, 4, GemSlot.Weapon), Piece("rin", 4, (StatId.Strength, 10)));
        Assert.Empty(outfits.Best(character, [sword]).Pieces);
        Assert.Equal([ring.Id, sword.Id], outfits.Best(character, [sword, ring, Piece("rin", 5, (StatId.MaxLife, 30)), Piece("rin", 6, (StatId.MaxLife, 25))]).Pieces
            .Where(p => p.Id == ring.Id || p.Id == sword.Id).Select(p => p.Id));
        // A charm's counts too: it is always on them.
        Assert.Single(outfits.Best(character, [sword, Piece("cm1", 7, (StatId.Strength, 8))]).Pieces);
    }

    [GoldenFact]
    public void A_Barbarian_takes_a_sword_in_each_hand_two_handed_ones_too_and_a_Paladin_does_not()
    {
        Item Sword(string code, uint id) => Piece(code, id, (StatId.AllSkills, 2), (StatId.MaxLife, 40));
        var barbarian = Character(CharacterClass.Barbarian, 65, 120);
        var swords = new[] { Sword("clm", 1), Sword("bsd", 2) };
        var both = Outfits(barbarian).Best(barbarian, swords);
        Assert.Equal(2, both.Pieces.Count);
        Assert.NotNull(both.OffHandWeapon);
        var paladin = Character(CharacterClass.Paladin, 65, 120);
        Assert.Single(Outfits(paladin).Best(paladin, swords).Pieces);
        // Their own kind of shield, no one else's.
        var targe = Piece("pa1", 3, (StatId.FireResist, 30), (StatId.ColdResist, 30));
        Assert.Contains(Outfits(paladin).Best(paladin, [.. swords, targe]).Pieces, p => p.Id == targe.Id);
        Assert.DoesNotContain(Outfits(barbarian).Best(barbarian, [.. swords, targe]).Pieces, p => p.Id == targe.Id);
        var necromancer = Character(CharacterClass.Necromancer, 65, 120);
        Assert.Single(Outfits(necromancer).Best(necromancer, [Piece("ne1", 6, (StatId.MaxMana, 30)), targe]).Pieces);
        // The Assassin's claws, but not a claw and a sword.
        var assassin = Character(CharacterClass.Assassin, 65, 120);
        Assert.Equal(2, Outfits(assassin).Best(assassin, [Sword("ktr", 4), Sword("wrb", 5)]).Pieces.Count);
        Assert.Single(Outfits(assassin).Best(assassin, [Sword("ktr", 4), Sword("bsd", 2)]).Pieces);
    }

    [GoldenFact]
    public void A_set_is_worn_together_though_no_piece_of_it_is_worth_wearing_alone()
    {
        // (A fighter's set: its attack speed, life stolen and attack rating are little to a caster.)
        var sigon = Data.SetItems.Where(s => s.Set.StartsWith("Sigon", StringComparison.Ordinal)).ToList();
        Item Of(string code, uint id)
        {
            var row = sigon.First(s => Data.FindItem(s.Code)?.Code == Data.FindItem(code)!.Code);
            return Piece(code, id) with { Quality = ItemQuality.Set, FileIndex = row.Index };
        }

        var character = Character(CharacterClass.Barbarian, 65, 120);
        var outfits = Outfits(character);
        Item[] set = [Of("hgl", 1), Of("hbl", 2), Of("ghm", 3), Of("hbt", 4)];
        var rivals = set.Select((s, n) => Piece(s.Info!.Code, 10 + (uint)n, (StatId.MaxLife, 3)) with { Location = ItemLocation.Equipped }).ToList();
        foreach (var alone in set)
            Assert.DoesNotContain(outfits.Best(character, [.. rivals, alone]).Pieces, p => p.Id == alone.Id);
        Assert.Contains(outfits.Best(character, [.. rivals, .. set]).Pieces, p => p.Quality == ItemQuality.Set);
    }

    [GoldenFact]
    public void A_sword_and_a_shield_are_bought_together_when_the_gold_allows_and_neither_alone()
    {
        var character = Character(CharacterClass.Sorceress, 65, 85);
        var outfits = Outfits(character);
        var leaf = Made("Leaf", "cst", 1, 2, GemSlot.Weapon) with { Location = ItemLocation.Equipped };
        OutfitOffer[] offers =
        [
            new(Piece("bsd", 2, (StatId.AllSkills, 1), (StatId.FasterCastRate, 20)) with { Location = ItemLocation.Vendor }, 9_000),
            new(Piece("lrg", 3, (StatId.FireResist, 40), (StatId.ColdResist, 40), (StatId.LightningResist, 40), (StatId.MaxLife, 100)) with { Location = ItemLocation.Vendor }, 6_000),
        ];
        Assert.All(offers, o => Assert.True(outfits.Adds([o.Item], character, [leaf]).Gain < 8));
        var bought = outfits.BestBuy(offers, 20_000, character, [leaf]);
        Assert.Equal((2, 15_000), (bought?.Items.Count, bought?.Price));
        Assert.Null(outfits.BestBuy(offers, 12_000, character, [leaf]));
    }

    [GoldenFact]
    public void The_mercenary_gets_what_the_character_leaves()
    {
        var character = Character(CharacterClass.Sorceress, 65, 85);
        var outfits = Outfits(character);
        var guard = new Monster
        {
            Id = new UnitId(9), Class = MonsterId.Guard,
            Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.Level, 64), new Stat(StatId.Strength, 180), new Stat(StatId.Dexterity, 130)]),
        };
        var helm = Piece("crn", 1, (StatId.MaxLife, 60));
        Assert.Empty(outfits.BestForMercenary(guard, character, [helm]).Pieces);
        Assert.Equal([helm.Id], outfits.BestForMercenary(guard, character, [helm, Piece("crn", 2, (StatId.MaxLife, 90), (StatId.AllSkills, 1))]).Pieces.Select(p => p.Id));
        Assert.True(outfits.AddsForMercenary([Made("Insight", "pax", 5, 4, GemSlot.Weapon)], guard, character, []).Gain > 100);
    }

    // (The mercenary kept an armour the character gave them, once its resistances were wanted again: run4687, 2 January 2027.)
    [GoldenFact]
    public void The_character_has_back_what_they_do_better_with_than_the_mercenary()
    {
        var character = Character(CharacterClass.Sorceress, 65, 85);
        var outfits = Outfits(character);
        Item Helm(uint id, int life, ItemLocation at) => Piece("crn", id, (StatId.MaxLife, life)) with { Location = at };
        var theirs = Helm(1, 90, ItemLocation.Mercenary);
        Assert.Equal([theirs.Id], outfits.WantedOffMercenary(character, [theirs, Helm(2, 30, ItemLocation.Equipped)]).Select(i => i.Id));
        // (For a life or two nothing is changed.)
        Assert.Empty(outfits.WantedOffMercenary(character, [theirs, Helm(2, 88, ItemLocation.Equipped)]));
        Assert.Empty(outfits.WantedOffMercenary(character, [Helm(3, 90, ItemLocation.Stash), Helm(2, 30, ItemLocation.Equipped)]));
    }

    // (Two armours changed back and forth at each visit to town, as two Grand Charms were parked and carried again; run4309 05:01:05 and 05:03:01, 28 December 2026.)
    [GoldenFact]
    public void A_charm_parked_for_a_while_counts_as_carried()
    {
        var character = Character(CharacterClass.Sorceress, 65, 85);
        var helm = Piece("cap", 1, (StatId.MaxLife, 10));
        var charm = Piece("cm3", 2, (StatId.LightningResist, 14));
        var stashed = charm with { Location = ItemLocation.Stash };
        var carried = Outfits(character).Best(character, [helm, charm]).Worth;
        Assert.Equal(carried, Outfits(character, (_, items) => [.. items.Where(i => i.Id == charm.Id)]).Best(character, [helm, stashed]).Worth, 3);
        Assert.NotEqual(carried, Outfits(character).Best(character, [helm, stashed]).Worth, 3);
    }

    // (A Broad Sword asks 48 Strength: the character has 40, and charms of 5, 3 and 6 lie in the stash.)
    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress, 40, 2)] // the 5 and the 3: the 6 is larger, and one of them alone too little
    [InlineData(CharacterClass.Paladin, 40, 2)]
    [InlineData(CharacterClass.Sorceress, 48, 0)] // worn without any
    [InlineData(CharacterClass.Sorceress, 30, 0)] // out of reach with all
    public void Charms_that_let_a_better_sword_be_worn_are_carried_and_no_more_of_them(CharacterClass characterClass, int strength, int carried)
    {
        var character = Character(characterClass, 65, strength);
        var outfits = Outfits(character);
        Item[] items = [Made("Spirit", "bsd", 2, 4, GemSlot.Weapon), .. new[] { Piece("cm1", 7, (StatId.Strength, 5)), Piece("cm1", 8, (StatId.Strength, 3)), Piece("cm3", 9, (StatId.Strength, 6)),
            Piece("cm1", 10, (StatId.MaxLife, 15)) }.Select(c => c with { Location = ItemLocation.Stash })];
        var held = outfits.CharmsHoldingUp(character, items);
        Assert.Equal(carried == 0 ? [] : new uint[] { 7, 8 }, held.Select(c => c.Id.Value).Order());
        // Worn on them, they are still needed, and carried before a better charm.
        var gear = GearEvaluator.FromProfiles(Data, new CharacterProfileProvider([Profiles.FireSorceress]));
        gear.CharmsHoldingUp = outfits.CharmsHoldingUp;
        var best = CharmRules.Best(gear, character, items, [items[^1]]);
        Assert.Equal(carried + 1, best.Count);
        Assert.All(held, c => Assert.True(CharmRules.IsKept(Data, gear, c, items, character)));
    }

    // ---- Fixture ----

    private static OutfitPlanner Outfits(MainPlayer character, Func<MainPlayer, IReadOnlyList<Item>, IReadOnlyList<Item>>? parked = null)
    {
        var gear = GearEvaluator.FromProfiles(Data, new CharacterProfileProvider([Profiles.FireSorceress]));
        gear.Difficulty = Difficulty.Nightmare;
        return new OutfitPlanner(new ItemsGame { Player = character }.Reader, Data, gear, new CharacterProfileProvider([Profiles.FireSorceress]), () => character, TimeProvider.System) { Parked = parked };
    }

    private static MainPlayer Character(CharacterClass characterClass, int level, int strength) => new()
    {
        Class = characterClass, IsMainPlayer = true, Name = "Ayla",
        Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.MaxLife, 100), new Stat(StatId.Level, level)]),
        BaseStats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, strength), new Stat(StatId.Dexterity, 80)]),
    };

    private static Item Piece(string code, uint id, params (StatId Stat, int Value)[] stats)
    {
        var info = Data.FindItem(code)!;
        return new Item
        {
            Id = new UnitId(id), Class = info.Id, Info = info, Quality = ItemQuality.Magic, IsIdentified = true, Location = ItemLocation.Inventory,
            Stats = new StatList([.. stats.Select(s => new Stat(s.Stat, s.Value))]),
        };
    }

    private static Item Made(string runeword, string code, uint id, int sockets, GemSlot slot) => Data.RunewordCatalog.Simulate(
        Data.Runewords.First(r => r.Name == runeword), RunewordPlanner.Planned(Data.FindItem(code)!, sockets), slot) with
    {
        Id = new UnitId(id), Location = ItemLocation.Inventory,
    };
}
