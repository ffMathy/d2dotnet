using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Combat;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Survival;

/// <summary>
/// <see cref="DefaultSurvivalPolicy"/>, rule by rule: the potion over time and its strength, the rejuvenation, the ways out (out
/// of the game, to town, their own portal in a boss's level), the poison and cold potions, mana, and gold farming without
/// potions. (What becomes of them over whole fights: <see cref="SurvivalSimulationTests"/>.)
/// </summary>
public sealed class DefaultSurvivalPolicyTests
{
    private static readonly DateTime Now = new(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Point Here = new(5000, 5000);

    private static readonly DefaultSurvivalPolicy Policy = new(new SurvivalOptions(), id => id is MonsterId.Andariel);

    private static Item Potion(PotionType type, int column, int row = 0, ItemId? id = null, ItemLocation location = ItemLocation.Belt)
    {
        var (code, item) = type switch
        {
            PotionType.Healing => (ItemTypeCode.HealingPotion, id ?? ItemId.MinorHealingPotion),
            PotionType.Mana => (ItemTypeCode.ManaPotion, id ?? ItemId.MinorManaPotion),
            PotionType.Rejuvenation => (ItemTypeCode.RejuvPotion, id ?? ItemId.RejuvenationPotion),
            PotionType.Antidote => (ItemTypeCode.AntidotePotion, ItemId.AntidotePotion),
            PotionType.Stamina => (ItemTypeCode.StaminaPotion, ItemId.StaminaPotion),
            _ => (ItemTypeCode.ThawingPotion, ItemId.ThawingPotion),
        };
        return new Item
        {
            Class = item,
            Info = new ItemInfo(item, ItemKind.Misc, type.ToString(), "", "", "", "", "", code, 1, 1, 0, 0),
            Position = new Point(column, row),
            Location = location,
        };
    }

    private static Item CarriedOf(PotionType type) => Potion(type, 0, id: null, location: ItemLocation.Inventory);

    private static Monster Foe(int distance, MonsterType type = MonsterType.Normal, MonsterId id = MonsterId.Zombie) =>
        new() { Class = id, Type = type, Position = new Point(Here.X + distance, Here.Y) };

    private static Monster[] Pack(int count, int distance = 6) => [.. Enumerable.Range(0, count).Select(_ => Foe(distance))];

    private static SurvivalContext Context(int life = 100, int mana = 100, Belt? belt = null, IReadOnlyList<Monster>? enemies = null,
        AreaId area = AreaId.BloodMoor, CharacterClass @class = CharacterClass.Sorceress) => new()
    {
        Now = Now,
        Life = life,
        Mana = mana,
        LifeSeen = [new LifeReading(Now, life)],
        Area = area,
        Position = Here,
        Class = @class,
        Belt = belt ?? new Belt(),
        Enemies = enemies ?? [],
    };

    private static Belt BeltOf(params Item[] items) => new() { Items = items, Equipped = ItemId.Sash };

    // Their life (percent) falling that much a second till now, read ten times a second for 3 s.
    private static SurvivalContext Falling(SurvivalContext context, double perSecond) => context with
    {
        LifeSeen = [.. Enumerable.Range(0, 31).Select(i => new LifeReading(Now.AddSeconds(-3 + i / 10.0), (int)Math.Min(100, context.Life + perSecond * (3 - i / 10.0))))],
    };

    private static SurvivalContext InNightmare(SurvivalContext context) => context with { Difficulty = Difficulty.Nightmare };

    private static readonly Item Minor = Potion(PotionType.Healing, 0, id: ItemId.MinorHealingPotion), Greater = Potion(PotionType.Healing, 1, id: ItemId.GreaterHealingPotion),
        Super = Potion(PotionType.Healing, 2, id: ItemId.SuperHealingPotion), Rejuvenation = Potion(PotionType.Rejuvenation, 3);

    private static Belt Strengths => BeltOf(Minor, Greater, Super);

    /// <summary>76% life among fourteen Apparitions, waits of 50 ms taking up to 516: dead three seconds later, nothing pressed (14 December 2026, 13:36:02).</summary>
    [Theory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Barbarian)]
    public void Held_up_the_character_leaves_a_fight_whatever_their_life(CharacterClass @class)
    {
        var fight = InNightmare(Context(life: 76, belt: Strengths, enemies: Pack(14), @class: @class)) with { TownPortals = 5 };
        Assert.False(Policy.Evaluate(fight).Action is SurvivalAction.Retreat or SurvivalAction.LeaveGame);
        var heldUp = Policy.Evaluate(fight with { HeldUp = TimeSpan.FromSeconds(1.5) });
        Assert.True(heldUp.Action is SurvivalAction.Retreat or SurvivalAction.LeaveGame);
        Assert.Contains("the computer is too busy", heldUp.Reason, StringComparison.Ordinal);
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(fight with { Life = 100, LifeSeen = [new LifeReading(Now, 100)], HeldUp = TimeSpan.FromSeconds(1) }).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(fight with { TownPortals = 0, HeldUp = TimeSpan.FromSeconds(1) }).Action);
        // With nothing about, or on their way to town already, it is nothing to leave for.
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(Context() with { HeldUp = TimeSpan.FromSeconds(2) }).Action);
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(Context(enemies: Pack(3)) with { Retreating = true, HeldUp = TimeSpan.FromSeconds(1) }).Action);
    }

    [Fact]
    public void Full_life_with_nothing_about_goes_on()
    {
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(Context()));
    }

    [Fact]
    public void The_weakest_potion_that_gives_what_is_needed_else_the_strongest()
    {
        // (Of 700 life: 3.9, 23.4 and 31.3 a second.)
        Assert.Same(Greater, Policy.Evaluate(Context(life: 69, belt: Strengths)).BeltPotion); // needs 8 a second
        Assert.Same(Super, Policy.Evaluate(Context(life: 56, belt: Strengths)).BeltPotion); // needs 27
        var most = Policy.Evaluate(Context(life: 40, belt: Strengths)); // needs 49: none gives it
        Assert.Same(Super, most.BeltPotion);
        Assert.Equal((SurvivalAction.DrinkHealing, PotionType.Healing), (most.Action, most.Need));
        Assert.Equal("Healing, losing 0 life a second, needs 49: the strongest in the belt, gives 31", most.Reason);
        // Losing 6% a second at 69%: more is needed than at rest there.
        Assert.Same(Super, Policy.Evaluate(Falling(Context(life: 69, belt: Strengths), 6)).BeltPotion);
        // At the level wanted, none; nor one a second after the last, nor in town.
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(Context(life: 80, belt: Strengths)));
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(Context(life: 60, belt: Strengths) with { Timers = new() { LastPotion = Now.AddMilliseconds(-500) } }));
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(Context(life: 10, belt: Strengths, area: AreaId.RogueEncampment)));
    }

    [Fact]
    public void Another_potion_only_when_it_heals_faster_than_the_one_at_work()
    {
        // A greater one at work: another heals longer, not faster; a super one faster.
        var working = Context(life: 50, belt: BeltOf(Greater)) with { Drunk = [new PotionDrunk(ItemId.GreaterHealingPotion, Now.AddSeconds(-1.2))] };
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(working));
        var weak = working with { Drunk = [new PotionDrunk(ItemId.MinorHealingPotion, Now.AddSeconds(-1.2))] };
        Assert.Same(Greater, Policy.Evaluate(weak).BeltPotion);
        Assert.Same(Super, Policy.Evaluate(weak with { Belt = Strengths }).BeltPotion);
    }

    [Fact]
    public void None_that_would_run_over_until_the_character_is_low()
    {
        // 72% of 700: 196 missing; a greater one (180) fits, a super one (320) does not.
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(Context(life: 72, belt: BeltOf(Super))));
        Assert.Same(Greater, Policy.Evaluate(Context(life: 72, belt: BeltOf(Greater, Super))).BeltPotion);
        Assert.Same(Super, Policy.Evaluate(Context(life: 69, belt: BeltOf(Super))).BeltPotion);
    }

    // (The belt is all the character has: the inventory's panel holds them still under their blows.)
    [Fact]
    public void Healing_mana_and_rejuvenation_potions_are_never_drunk_from_the_inventory()
    {
        var carried = Context(life: 60, mana: 10) with { Carried = [CarriedOf(PotionType.Healing), CarriedOf(PotionType.Rejuvenation), CarriedOf(PotionType.Mana)] };
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(carried));
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(carried with { Enemies = [Foe(10)] }));
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(carried with { Life = 10, LifeSeen = [], Enemies = [Foe(10)] }).Action);
        // A row above the bottom one has no key.
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(Context(life: 60, belt: BeltOf(Potion(PotionType.Healing, 0, row: 1)))));
    }

    [Fact]
    public void A_surplus_from_another_kind_s_column_first_when_it_heals_as_fast()
    {
        var planned = Potion(PotionType.Healing, 0, id: ItemId.GreaterHealingPotion);
        var surplus = Potion(PotionType.Healing, 3, id: ItemId.GreaterHealingPotion);
        var context = Context(life: 60, belt: BeltOf(planned, surplus));
        Assert.Same(surplus, Policy.Evaluate(context with { HealingSurplus = () => surplus }).BeltPotion);
        var weak = Potion(PotionType.Healing, 3, id: ItemId.MinorHealingPotion);
        Assert.Same(planned, Policy.Evaluate(context with { Belt = BeltOf(planned, weak), HealingSurplus = () => weak }).BeltPotion);
    }

    /// <summary>Two undead Stygian Dolls beside a Druid at 59% life: dead a second later with rejuvenation potions in the belt (25 December 2026, 10:48:36).</summary>
    [Fact]
    public void A_rejuvenation_before_those_beside_the_character_blow_up_when_together_they_would_kill()
    {
        var beside = Context(life: 59, belt: BeltOf(Super, Rejuvenation), enemies: Pack(2, 3), @class: CharacterClass.Druid);
        Assert.NotEqual(SurvivalAction.DrinkRejuvenation, Policy.Evaluate(beside).Action);
        Assert.Same(Rejuvenation, Policy.Evaluate(beside with { BurstKills = true }).BeltPotion);
        // Nearly all their life: it would be wasted. None in the belt: no reason to leave the game either.
        Assert.NotEqual(SurvivalAction.DrinkRejuvenation, Policy.Evaluate(beside with { BurstKills = true, Life = 95, LifeSeen = [new LifeReading(Now, 95)] }).Action);
        Assert.NotEqual(SurvivalAction.LeaveGame, Policy.Evaluate(beside with { BurstKills = true, Belt = BeltOf(Super) }).Action);
    }

    [Fact]
    public void Low_with_nothing_about_a_rejuvenation_only_when_there_is_no_healing_potion()
    {
        Assert.Equal(new SurvivalDecision(SurvivalAction.DrinkRejuvenation, "no healing potion left") { BeltPotion = Rejuvenation, Emergency = true, Need = PotionType.Healing },
            Policy.Evaluate(Context(life: 20, belt: BeltOf(Rejuvenation))));
        Assert.Same(Greater, Policy.Evaluate(Context(life: 20, belt: BeltOf(Greater, Rejuvenation))).BeltPotion);
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(Context(life: 30, belt: BeltOf(Rejuvenation))));
        // With nothing at all and nothing that hurts them, no reason to go either.
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(Context(life: 20)));
    }

    [Fact]
    public void When_the_next_blow_may_be_the_last_a_rejuvenation_else_out_of_the_game()
    {
        var context = InNightmare(Context(life: 20, belt: BeltOf(Greater, Rejuvenation), enemies: Pack(3)));
        var drink = Policy.Evaluate(context);
        Assert.Equal(SurvivalAction.DrinkRejuvenation, drink.Action);
        Assert.Same(Rejuvenation, drink.BeltPotion);
        Assert.True(drink.Emergency);
        Assert.Equal("20% life, losing 0 a second with 3 monsters about", drink.Reason);

        // While it does not show yet, nothing more; then, as low as before, another or out.
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(context with { Timers = new() { LastRejuvenation = Now.AddSeconds(-0.5), LastPotion = Now.AddSeconds(-0.5) } }).Action);
        Assert.Equal(SurvivalAction.DrinkRejuvenation, Policy.Evaluate(context with { Timers = new() { LastRejuvenation = Now.AddSeconds(-1) } }).Action);
        var leave = Policy.Evaluate(context with { Belt = new Belt() });
        Assert.Equal(new SurvivalDecision(SurvivalAction.LeaveGame, "20% life, losing 0 a second with 3 monsters about, no healing potion left."), leave);
        // Nothing within reach of them: healed, not fled with.
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(context with { Enemies = Pack(3, 30) }).Action);
    }

    [Fact]
    public void The_weakest_rejuvenation_that_brings_them_out_of_danger()
    {
        var full = Potion(PotionType.Rejuvenation, 2, id: ItemId.FullRejuvenationPotion);
        var context = InNightmare(Context(life: 18, belt: BeltOf(Rejuvenation, full), enemies: Pack(3)));
        Assert.Same(Rejuvenation, Policy.Evaluate(context).BeltPotion); // 53% after it
        Assert.Same(full, Policy.Evaluate(Falling(context, 20)).BeltPotion);
    }

    [Fact]
    public void How_low_the_character_may_get_follows_the_difficulty_and_how_fast_the_character_falls()
    {
        var context = Context(life: 30, belt: BeltOf(Greater), enemies: Pack(3));
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(context).Action);
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(InNightmare(context)).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(context with { Difficulty = Difficulty.Hell }).Action);
        // Losing 25% a second there is no time left, at twice that life neither.
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(Falling(context, 25)).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(Falling(InNightmare(context with { Life = 45 }), 35)).Action);

        var careful = new DefaultSurvivalPolicy(new SurvivalOptions { HardestBlow = new(30, 40, 50) }, _ => false);
        Assert.Equal(SurvivalAction.LeaveGame, careful.Evaluate(context).Action);
        Assert.Equal(30, careful.Options.HardestBlow.For(null));
    }

    [Fact]
    public void When_the_potions_do_not_keep_up_to_town_while_there_is_time_for_the_portal()
    {
        // 12% a second lost (84 points) against the 23 a greater one gives: at 43% the portal is in time, half a second later not.
        var losing = Falling(InNightmare(Context(life: 43, belt: BeltOf(Greater), enemies: Pack(5))) with { TownPortals = 3 }, 12);
        var flee = Policy.Evaluate(losing);
        Assert.Equal(SurvivalAction.Retreat, flee.Action);
        Assert.True(flee.FleeToTown);
        Assert.Matches("^43% life, losing 8. a second with 5 monsters about, needs 1.. a second, the best the character can drink heals 23 a second: to town to heal\\.$", flee.Reason);
        // Fled within the minute, or no scroll: on, till the game has to be left.
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(losing with { Timers = new() { LastFleeToTown = Now.AddSeconds(-30) } }).Action);
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(losing with { TownPortals = 0 }).Action);
        // Higher up, there is time yet; a loss the potion makes good is none to leave for.
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(Falling(losing with { Life = 80 }, 8)).Action);
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(Falling(losing with { Life = 60 }, 2)).Action);
        // A rejuvenation heals at once: with one the character stays, and drinks it when the next second may be their last.
        var ready = losing with { Belt = BeltOf(Greater, Rejuvenation) };
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(ready).Action);
        Assert.Equal(SurvivalAction.DrinkRejuvenation, Policy.Evaluate(Falling(ready with { Life = 35 }, 12)).Action);
    }

    // (87 % after two rejuvenations, stood on among champion Maulers till the third was gone and the game left; run4365 17:57:05-17:57:09, 28 December 2026.)
    [Theory]
    [InlineData(1, 25, 3, true)]
    [InlineData(1, 25, 0, false)] // no scroll
    [InlineData(1, 1, 3, false)] // the potion over time makes the loss good
    [InlineData(1, 12, 3, false)] // it lasts long enough to win with
    [InlineData(20, 25, 3, false)] // drunk long ago
    public void The_life_a_rejuvenation_gave_is_for_the_way_home_when_the_loss_goes_on(int secondsAgo, int losing, int scrolls, bool home)
    {
        var context = Falling(InNightmare(Context(life: 65, belt: BeltOf(Greater, Rejuvenation), enemies: Pack(5))) with { TownPortals = scrolls }, losing);
        context = context with { Timers = new() { LastRejuvenation = Now.AddSeconds(-secondsAgo) } };
        Assert.Equal(home, Policy.Evaluate(context).FleeToTown);
    }

    // (Three drunk in four seconds and out of the game at 33 %, 3 scrolls carried; run4575 07:43:51-07:43:56, 31 December 2026.)
    [Theory]
    [InlineData(3, 12, 3, true)]
    [InlineData(20, 12, 3, false)] // the one before long ago: the fight goes on with it
    [InlineData(3, 12, 0, false)] // no scroll
    [InlineData(3, 0, 3, false)] // nothing lost any more
    public void After_the_second_rejuvenation_within_seconds_the_life_it_gave_is_for_the_way_home(int apart, int losing, int scrolls, bool home)
    {
        var context = Falling(InNightmare(Context(life: 65, belt: BeltOf(Greater, Rejuvenation), enemies: Pack(5))) with { TownPortals = scrolls }, losing);
        context = context with { Timers = new() { LastRejuvenation = Now.AddSeconds(-1), RejuvenationBefore = Now.AddSeconds(-1 - apart) } };
        Assert.Equal(home, Policy.Evaluate(context).FleeToTown);
    }

    // (100 % by a rejuvenation, stood on in the curse's crowd to 19 % three seconds later; run4384 22:12:20-22:12:24, 28 December 2026.)
    [Theory]
    [InlineData(CharacterClass.Druid)]
    [InlineData(CharacterClass.Necromancer)]
    public void Cursed_among_many_the_life_a_rejuvenation_gave_is_for_the_way_home_too(CharacterClass who)
    {
        var context = Falling(Context(life: 65, belt: BeltOf(Greater), enemies: Pack(6, 8), @class: who), 20) with
        {
            Difficulty = Difficulty.Hell, States = [StateId.AmplifyDamage], TownPortals = 14, Timers = new() { LastRejuvenation = Now.AddSeconds(-1) },
        };
        var home = Policy.Evaluate(context);
        Assert.True(home.FleeToTown);
        Assert.Contains("a rejuvenation just drunk", home.Reason, StringComparison.Ordinal);
        Assert.False(Policy.Evaluate(context with { TownPortals = 0 }).FleeToTown);
    }

    // (Home from the Ancients at 78 %, one at 47 % of its life and one at 78 %, all three whole again; run4411 07:59:10, 29 December 2026.)
    [Theory]
    [InlineData(65, false)]
    [InlineData(24, true)] // so low they are gone from there too
    public void A_fight_that_leaving_undoes_is_not_left_for_town_while_their_life_lasts(int life, bool leaves)
    {
        var context = Falling(InNightmare(Context(life: life, belt: BeltOf(Greater), enemies: Pack(5))) with { TownPortals = 3, FightLostByLeaving = () => true }, 25);
        context = context with { Timers = new() { LastRejuvenation = Now.AddSeconds(-1) } };
        Assert.Equal(leaves, Policy.Evaluate(context).Action is SurvivalAction.Retreat or SurvivalAction.LeaveGame);
    }

    // (Out of the game at 31 % losing 22 a second, with a landing clear of them; run4304 03:47:08, 28 December 2026.)
    [Theory]
    [InlineData(true, 2, true)]
    [InlineData(false, 2, false)] // no landing clear of them
    [InlineData(true, 25, false)] // losing too much for the way
    public void On_the_way_to_town_at_a_low_life_that_falls_slowly_the_portal_is_opened_from_a_clear_landing(bool landing, int losing, bool on)
    {
        var context = Falling(Context(life: 31, belt: BeltOf(Greater), enemies: Pack(2)) with
        {
            Difficulty = Difficulty.Hell, TownPortals = 3, InHitAndRunLevel = true, Retreating = true, SafeLanding = () => landing ? new Point(130, 130) : null,
            Timers = new() { LastHopAway = Now.AddSeconds(-0.5) },
        }, losing);
        Assert.Equal(on, Policy.Evaluate(context).Action is not (SurvivalAction.LeaveGame or SurvivalAction.HopAway));
        Assert.Equal(on, Policy.Evaluate(context with { Retreating = false }).FleeToTown);
    }

    // (At 41 % by the way to the portal standing, seven cold mages round it, and 20 % as another opened; run4303 03:29:55, 28 December 2026.)
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void With_monsters_round_their_portal_the_way_home_is_a_new_portals(bool beset)
    {
        var losing = Falling(InNightmare(Context(life: 43, belt: BeltOf(Greater), enemies: Pack(5))) with
        {
            TownPortals = 3, InHitAndRunLevel = true, OwnPortalDistance = 5, OwnPortalBeset = () => beset, Timers = new() { LastFleeToTown = Now.AddSeconds(-30) },
        }, 12);
        Assert.Equal(beset, Policy.Evaluate(losing).FleeToTown);
    }

    [Fact]
    public void One_low_read_makes_their_neither_leave_nor_flee()
    {
        var context = InNightmare(Context(life: 78, belt: BeltOf(Greater), enemies: Pack(5))) with { TownPortals = 3 };
        List<LifeReading> seen = [.. Enumerable.Range(0, 31).Select(i => new LifeReading(Now.AddSeconds(-3 + i / 10.0), 78))];
        seen[^3] = seen[^3] with { Life = 70 };
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(context with { LifeSeen = seen }).Action);
    }

    [Fact]
    public void Shot_at_from_off_the_screen_the_character_leaves_as_with_monsters_beside_them()
    {
        // The Burning Souls of the Plains of Despair: life falling, none within 15.
        var hit = Falling(Context(life: 12, enemies: [Foe(30)], belt: BeltOf(Greater)), 20);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(hit).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(hit with { Enemies = [Foe(40)] }).Action);
        // Not falling, or nothing in reach of a shot: the potions' turn.
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(Context(life: 12, enemies: [Foe(30)], belt: BeltOf(Greater))).Action);
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(hit with { Enemies = [Foe(60)] }).Action);
    }

    [Theory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Assassin)]
    public void With_potions_and_a_clear_spot_a_hop_or_two_off_the_character_teleports_there_rather_than_leave_or_go_to_town(CharacterClass who)
    {
        // (Runs 2777 and 2778: out of the game at 30-50 %, cursed among six Oblivion Knights, their belt full of potions.)
        var safe = new Point(Here.X - 30, Here.Y);
        var cursed = InNightmare(Context(life: 33, belt: BeltOf(Greater), enemies: Pack(6, 8), @class: who)) with { States = [StateId.AmplifyDamage], TownPortals = 5 };
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(cursed).Action);
        var hop = Policy.Evaluate(cursed with { SafeLanding = () => safe });
        Assert.Equal(SurvivalAction.HopAway, hop.Action);
        Assert.Equal(safe, hop.Landing);
        // No potion left to drink there: the hop all the same, as leaving brings the level back (run3534 12:37:23); none
        // landing clear: home by portal, as nothing is really being lost; with no scroll, out.
        Assert.Equal(SurvivalAction.HopAway, Policy.Evaluate(cursed with { SafeLanding = () => safe, Belt = new Belt() }).Action);
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(cursed with { Belt = new Belt() }).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(cursed with { Belt = new Belt(), TownPortals = 0 }).Action);
        // On the way to town too when the portal would be too late, once: a second hop would take them from the portal that opens (run4228 06:30:13, 27 December 2026).
        var leaving = Falling(cursed, 15) with { SafeLanding = () => safe, Retreating = true };
        Assert.Equal(SurvivalAction.HopAway, Policy.Evaluate(leaving).Action);
        Assert.NotEqual(SurvivalAction.HopAway, Policy.Evaluate(leaving with { Timers = new SurvivalTimers { LastLandedClear = Now.AddSeconds(-1) } }).Action);
    }

    [Theory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Paladin)]
    public void Beside_a_boss_with_nothing_to_drink_one_hop_is_enough_and_then_the_portal(CharacterClass who)
    {
        // (Forty hops in 50 s from Diablo at 48 %, no attack between, until the portal was too late: run4052 02:35:07-56, 25 December 2026.)
        var low = InNightmare(Context(life: 40, enemies: [Foe(12, MonsterType.Unique, MonsterId.Diablo)], area: AreaId.ChaosSanctuary, @class: who)) with
            { InHitAndRunLevel = true, OwnPortalDistance = 40, TownPortals = 5, SafeLanding = () => new Point(Here.X - 30, Here.Y) };
        Assert.Equal(SurvivalAction.HopAway, Policy.Evaluate(low).Action);
        var hopped = low with { Timers = new SurvivalTimers { LastHopAway = Now.AddSeconds(-1.2) } };
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(hopped).Action);
        // Something to drink there: the hop, as ever.
        Assert.Equal(SurvivalAction.HopAway, Policy.Evaluate(hopped with { Belt = BeltOf(Minor) }).Action);
    }

    [Theory]
    [InlineData(CharacterClass.Sorceress, 54, 44, SurvivalAction.HopAway)] // among Doom Knights: run4036 22:57:24, 24 December 2026
    [InlineData(CharacterClass.Assassin, 54, 44, SurvivalAction.HopAway)]
    [InlineData(CharacterClass.Sorceress, 41, 39, SurvivalAction.LeaveGame)] // just alive at the landing, and dead there: run2946 00:42:54
    public void A_hop_away_is_taken_while_it_leaves_them_more_than_just_alive(CharacterClass who, int life, int losing, SurvivalAction taken)
    {
        var struck = Falling(InNightmare(Context(life: life, belt: BeltOf(Greater), enemies: Pack(4, 3), @class: who)), losing);
        Assert.Equal(taken, Policy.Evaluate(struck with { SafeLanding = () => new Point(Here.X - 30, Here.Y) }).Action);
    }

    // (Two dolls dead at once, 100 % to 42 %, one more monster 7 off: the game left; run4082 11:13:33, 25 December 2026.)
    [Theory]
    [InlineData(CharacterClass.Druid)]
    [InlineData(CharacterClass.Barbarian)]
    public void What_a_blast_took_is_over_with_it_and_no_reason_to_leave_the_game(CharacterClass who)
    {
        var falling = Falling(InNightmare(Context(life: 43, belt: BeltOf(Greater), enemies: Pack(1, 7), @class: who)), 57);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(falling).Action);
        var blast = falling with { LastBlast = Now.AddMilliseconds(-50) };
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(blast).Action);
        // Another beside them that would take what is left: as before.
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(blast with { BurstKills = true }).Action);
    }

    // What is really lost decides, not the blow a curse or a crowd is taken to bring.
    // (At 45 % losing 197 of 1560 a second, cursed among six, 16 scrolls carried, the game left and what was killed on the way to the Hellforge with it: run4382 21:41:23;
    // at 70 % losing 306 among eleven, run4360 16:46:57; 28 December 2026.)
    [Theory]
    [InlineData(CharacterClass.Druid, 45, 12, true)]
    [InlineData(CharacterClass.Sorceress, 70, 20, true)]
    [InlineData(CharacterClass.Paladin, 45, 25, false)] // not alive long enough for a portal to open
    public void Cursed_among_many_the_character_goes_home_by_portal_while_what_is_really_lost_leaves_the_time(CharacterClass who, int life, int losing, bool home)
    {
        var cursed = Falling(Context(life: life, belt: BeltOf(Greater), enemies: Pack(6, 6), @class: who), losing) with
        {
            Difficulty = Difficulty.Hell, States = [StateId.AmplifyDamage], TownPortals = 16,
        };
        Assert.Equal(home ? SurvivalAction.Retreat : SurvivalAction.LeaveGame, Policy.Evaluate(cursed).Action);
        Assert.Equal(home, Policy.Evaluate(cursed with { Retreating = true }).Action is not SurvivalAction.LeaveGame);
        Assert.NotEqual(SurvivalAction.Retreat, Policy.Evaluate(cursed with { TownPortals = 0 }).Action);
    }

    // (The game left at 23 %, losing 45 of 971 a second among three Cadavers, 14 undead Stygian Dolls killed on the way back with it:
    // run4136 02:17:29, 26 December 2026.)
    [Theory]
    [InlineData(CharacterClass.Paladin)]
    [InlineData(CharacterClass.Sorceress)]
    public void Low_but_losing_little_the_character_goes_home_by_portal_and_not_out_of_the_game(CharacterClass who)
    {
        SurvivalContext At(int life, int losing) =>
            Falling(InNightmare(Context(life: life, belt: BeltOf(Greater), enemies: Pack(3, 4), @class: who)), losing) with { TownPortals = 5 };
        var low = Policy.Evaluate(At(23, 4));
        Assert.Equal((SurvivalAction.Retreat, true), (low.Action, low.FleeToTown));
        // On the way there it is not given up for the game's menu either.
        Assert.NotEqual(SurvivalAction.LeaveGame, Policy.Evaluate(At(20, 4) with { Retreating = true }).Action);
        // More than a few about, one beside them that blows up, a loss that would not leave the time, or no scroll: out of the game, as ever.
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(At(19, 4) with { Enemies = Pack(4, 4) }).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(At(23, 4) with { BurstersAbout = true }).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(At(23, 14)).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(At(23, 4) with { TownPortals = 0 }).Action);
    }

    // (Twenty Doom Knights at the Chaos Sanctuary's entrance, the portal beside the character: run4139 03:09:22-25, 26 December 2026.)
    [Theory]
    [InlineData(CharacterClass.Paladin)]
    [InlineData(CharacterClass.Druid)]
    public void A_rejuvenation_is_not_waited_for_with_the_characters_own_portal_a_few_steps_off(CharacterClass who)
    {
        var struck = Falling(InNightmare(Context(life: 62, belt: BeltOf(Rejuvenation), enemies: Pack(12, 6), area: AreaId.ChaosSanctuary, @class: who)), 28) with { TownPortals = 5 };
        Assert.NotEqual(SurvivalAction.Retreat, Policy.Evaluate(struck).Action);
        var beside = Policy.Evaluate(struck with { InHitAndRunLevel = true, OwnPortalDistance = 5 });
        Assert.Equal((SurvivalAction.Retreat, true), (beside.Action, beside.FleeToTown));
    }

    // (Ismail Vilehand dead beside the character, 99 % to 45 %: run4083 11:18:55, 25 December 2026.)
    [Theory]
    [InlineData(MonsterType.SuperUnique, MonsterMod.FireEnchanted, true)]
    [InlineData(MonsterType.Unique, MonsterMod.FireEnchanted, true)]
    [InlineData(MonsterType.Minion, MonsterMod.FireEnchanted, false)] // (it carries the modifier, and does not blow up)
    [InlineData(MonsterType.SuperUnique, MonsterMod.ColdEnchanted, false)]
    public void The_corpse_of_a_fire_enchanted_unique_blows_up(MonsterType type, MonsterMod mod, bool blast) =>
        Assert.Equal(blast, D2Dotnet.Automation.World.MonsterQueries.FireEnchantedUnique(new Monster { Id = new UnitId(1), Class = MonsterId.CouncilMember, Type = type, Mods = [(int)mod] }));

    [Fact]
    public void A_blast_is_told_from_a_blow_by_the_one_beside_the_character_that_is_gone()
    {
        var watch = new BlastWatch();
        var doll = new Monster { Id = new UnitId(1), Class = MonsterId.UndeadStygianDoll, Position = new Point(Here.X + 3, Here.Y) };
        DateTime Look(int ms, double life, params Monster[] about) => watch.Look(Now.AddMilliseconds(ms), life, Here, about, m => m.Class == MonsterId.UndeadStygianDoll ? 8 : 0);
        Look(0, 1, doll);
        Assert.Equal(DateTime.MinValue, Look(50, 0.7, doll)); // (its blow)
        Assert.Equal(DateTime.MinValue, Look(100, 0.7)); // (dead, its blast not here yet)
        Assert.Equal(Now.AddMilliseconds(150), Look(150, 0.4));
        Assert.Equal(Now.AddMilliseconds(150), Look(900, 0.2)); // (struck by something else)
        Assert.Equal(DateTime.MinValue, Look(5000, 0.1)); // (a new game)
    }

    // (The ring of a cold enchanted Imp, 76 % to 30 %, and the game left; run4183 17:54:52, 26 December 2026.)
    [GoldenTheory]
    [InlineData((int)MonsterMod.ColdEnchanted, 12, true)]
    [InlineData((int)MonsterMod.FireEnchanted, 12, false)]
    [InlineData((int)MonsterMod.FireEnchanted, 4, true)]
    [InlineData((int)MonsterMod.ExtraFast, 4, false)]
    public void The_frost_nova_of_one_that_died_further_off_is_a_blast_too(int mod, int off, bool blast)
    {
        var queries = new MonsterQueries(new Navigation.NavWorld(() => null).Reader, GoldenGame.Install!.Data, new ThreatAssessmentTests.Acts(Difficulty.Nightmare),
            new Lazy<IHurtCheck>(() => throw new NotSupportedException()));
        var imp = new Monster { Id = new UnitId(1), Class = MonsterId.Imp3, Type = MonsterType.Unique, Mods = [mod], Position = new Point(Here.X + off, Here.Y) };
        var watch = new BlastWatch();
        watch.Look(Now, 0.76, Here, [imp], queries.DeathReaches);
        watch.Look(Now.AddMilliseconds(50), 0.76, Here, [], queries.DeathReaches);
        Assert.Equal(blast, watch.Look(Now.AddMilliseconds(500), 0.3, Here, [], queries.DeathReaches) > DateTime.MinValue);
    }

    [Theory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Assassin)]
    public void Landed_clear_only_what_is_lost_from_there_on_sends_the_character_out_of_the_game(CharacterClass who)
    {
        // (run4028 21:44:30: 55 % losing 236 of 607 a second, hopped clear, and the game left in the same second.)
        var falling = Falling(InNightmare(Context(life: 55, belt: BeltOf(Greater), enemies: Pack(6, 13), @class: who)), 39);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(falling).Action);
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(falling with { Timers = new SurvivalTimers { LastHopAway = Now.AddMilliseconds(-50) } }).Action);
        // Struck there as well: out, as anywhere.
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(falling with { Timers = new SurvivalTimers { LastHopAway = Now.AddSeconds(-2) } }).Action);
        // By any other hop clear of them too, and on the way to town (run4193 23:16:18: Andariel's lost half of their life given back).
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(falling with { Retreating = true }).Action);
        var landed = falling with { Retreating = true, Timers = new SurvivalTimers { LastLandedClear = Now.AddMilliseconds(-50) } };
        Assert.NotEqual(SurvivalAction.LeaveGame, Policy.Evaluate(landed).Action);
        Assert.NotEqual(SurvivalAction.LeaveGame, Policy.Evaluate(landed with { Retreating = false }).Action);
    }

    [Theory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Necromancer)]
    public void A_hop_the_character_could_not_leave_the_game_after_is_not_taken(CharacterClass who)
    {
        // (run2946 00:42:54: hopped at 41 % losing 327 a second and died at the landing; leaving at 32 % came through.)
        var safe = new Point(Here.X - 30, Here.Y);
        var low = InNightmare(Context(life: 41, belt: BeltOf(Greater), enemies: [Foe(8, MonsterType.Unique)], @class: who)) with { SafeLanding = () => safe, TownPortals = 5 };
        var falling = Policy.Evaluate(Falling(low, 36));
        Assert.Equal(SurvivalAction.LeaveGame, falling.Action);
    }

    [Fact]
    public void A_dangerous_curse_in_a_crowd_or_by_a_champion_keeps_more_life_back()
    {
        var context = InNightmare(Context(life: 33, belt: BeltOf(Greater), enemies: Pack(6, 8))) with { States = [StateId.AmplifyDamage] };
        var leave = Policy.Evaluate(context);
        Assert.Equal(SurvivalAction.LeaveGame, leave.Action);
        Assert.Contains("with 6 monsters about, cursed", leave.Reason, StringComparison.Ordinal);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(context with { Enemies = [Foe(8, MonsterType.Champion)] }).Action);
        // Three ordinary ones: half of it; one: a fight like any other (at 59% the character left the game for it, 2026-12-14).
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(context with { Enemies = Pack(3, 8) }).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(context with { Enemies = Pack(3, 8), Life = 29 }).Action);
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(context with { Enemies = [Foe(8)], Life = 29 }).Action);
        // Weaken does not count; nor a curse with the monster 12 away.
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(context with { States = [StateId.Weaken] }).Action);
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(context with { Enemies = [Foe(12, MonsterType.Champion)] }).Action);
        // A crowd far off does not make one ordinary monster near a reason to leave: only those within reach of their count.
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(context with { Enemies = [Foe(8), .. Pack(6, 20)], Life = 29 }).Action);
    }

    [Fact]
    public void A_caster_hemmed_in_past_Normal_keeps_more_life_back()
    {
        var hemmed = InNightmare(Context(life: 35, belt: BeltOf(Greater), enemies: Pack(6, 3)));
        var leave = Policy.Evaluate(hemmed);
        Assert.Equal(SurvivalAction.LeaveGame, leave.Action);
        Assert.Contains("hemmed in", leave.Reason, StringComparison.Ordinal);
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(hemmed with { Enemies = Pack(5, 3) }).Action);
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(hemmed with { Difficulty = Difficulty.Normal }).Action);
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(hemmed with { Fights = CombatKind.Melee }).Action);
        // (60% with six on them and nothing lost yet was enough to leave the game, 2026-12-14: now it is not.)
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(hemmed with { Life = 60 }).Action);
    }

    [Fact]
    public void Low_in_a_boss_s_level_the_character_takes_their_own_portal_when_the_character_lives_till_the_character_is_through_it()
    {
        var low = InNightmare(Context(life: 20, enemies: Pack(3), area: AreaId.ChaosSanctuary)) with { InHitAndRunLevel = true, OwnPortalDistance = 10, TownPortals = 3 };
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(low).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(low with { OwnPortalDistance = null }).Action); // (a new one takes too long)
        // One teleport off: as good as beside them. Falling, there is no time for it.
        var hop = low with { OwnPortalDistance = 60, OwnPortalOneHopOff = true };
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(hop).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(hop with { OwnPortalOneHopOff = false }).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(Falling(hop, 20)).Action);
    }

    // (Home with four full ones in the belt, and two levels walked anew; run4713 20:23:29, 2 January 2027.)
    [Theory]
    [InlineData(3, 8, 60, true)]
    [InlineData(2, 8, 60, false)] // the last two are kept to get out alive
    [InlineData(3, 12, 60, false)] // a horde takes what it gives as fast
    [InlineData(3, 8, 3, false)] // the last one did not last
    public void With_rejuvenations_to_spare_one_is_drunk_before_the_portal_beside_them_is_taken(int held, int about, int secondsAgo, bool drinks)
    {
        var context = Falling(InNightmare(Context(life: 50, belt: BeltOf([.. Enumerable.Repeat(Rejuvenation, held)]), enemies: Pack(about))) with
            { InHitAndRunLevel = true, OwnPortalDistance = 5, TownPortals = 5 }, 35);
        context = context with { Timers = context.Timers with { LastRejuvenation = Now.AddSeconds(-secondsAgo) } };
        Assert.Equal(drinks ? SurvivalAction.DrinkRejuvenation : SurvivalAction.Retreat, Policy.Evaluate(context).Action);
    }

    // (Three rejuvenations in the belt, and the first drunk at 12 %: run4578 08:39:36, 31 December 2026.)
    [Theory]
    [InlineData(26, 35, true)]
    [InlineData(26, 5, false)] // hardly anything lost any more: kept
    [InlineData(70, 35, false)] // life enough for the way
    public void On_the_way_to_town_a_rejuvenation_is_drunk_before_one_more_second_like_the_worst_would_kill(int life, int losing, bool drinks)
    {
        var context = Falling(InNightmare(Context(life: life, belt: BeltOf(Rejuvenation), enemies: Pack(2))) with { InHitAndRunLevel = true, OwnPortalDistance = 9, Retreating = true }, losing);
        Assert.Equal(drinks, Policy.Evaluate(context).Action == SurvivalAction.DrinkRejuvenation);
    }

    [Fact]
    public void On_the_way_to_town_out_of_the_game_only_when_the_portal_would_be_too_late()
    {
        var context = InNightmare(Context(life: 20, enemies: [Foe(10)])) with { Retreating = true };
        var leave = Policy.Evaluate(context);
        Assert.Equal(new SurvivalDecision(SurvivalAction.LeaveGame, "On the way to town with 20% life, losing 0 a second with 1 monsters about: the portal would be too late."), leave);
        Assert.Equal(SurvivalAction.DrinkRejuvenation, Policy.Evaluate(context with { Belt = BeltOf(Rejuvenation) }).Action);
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(context with { Life = 40 }).Action);

        var lair = context with { Area = AreaId.DuranceOfHateLevel3, InHitAndRunLevel = true, OwnPortalDistance = 30 };
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(lair).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(lair with { Life = 7 }).Action);
    }

    // (To town at 56 % from Duriel at 0 %: 80 s more for two casts, run3862 17:52:21, 22 December 2026.)
    [Fact]
    public void A_boss_all_but_dead_is_finished_while_they_live_through_the_last_casts()
    {
        Monster Boss(int left) => Foe(20, MonsterType.Unique, MonsterId.Duriel) with { Stats = new StatList([new Stat(StatId.Life, Monster.FullLife * left / 100)]) };
        var lair = InNightmare(Context(life: 55, enemies: [Boss(1)], area: AreaId.DurielsLair)) with { InHitAndRunLevel = true, OwnPortalDistance = 20 };
        Assert.NotEqual(SurvivalAction.Retreat, Policy.Evaluate(lair).Action);
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(lair with { Enemies = [Boss(10)] }).Action);
        // Not with too little life for the second they take.
        Assert.NotEqual(SurvivalAction.Continue, Policy.Evaluate(lair with { Life = 15 }).Action);
        // Nor is the game left before it, much as they lose, with the portal too far.
        // (Diablo at 1 %, the character at 55 % losing 413 a second: run4395 02:13:52, 29 December 2026.)
        var struck = Falling(lair with { OwnPortalDistance = null }, 35);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(struck with { Enemies = [Boss(10)] }).Action);
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(struck).Action);
    }

    // (Hephasto at 7 %, dying at 6 % a second, and the game left at 47 % life after one double blow: run4389 23:11:57, 28 December 2026.)
    [Fact]
    public void A_boss_that_dies_about_as_soon_as_the_game_is_left_is_finished_while_they_live_through_it()
    {
        Monster Boss(int left) => Foe(3, MonsterType.SuperUnique, MonsterId.Hephasto) with { Stats = new StatList([new Stat(StatId.Life, Monster.FullLife * left / 100)]) };
        var struck = Falling(InNightmare(Context(life: 47, enemies: [Boss(7)])), 35);
        Assert.NotEqual(SurvivalAction.Continue, Policy.Evaluate(struck).Action);
        Assert.NotEqual(SurvivalAction.Continue, Policy.Evaluate(struck with { BossDiesIn = TimeSpan.FromSeconds(4) }).Action);
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(struck with { BossDiesIn = TimeSpan.FromSeconds(1.2) }).Action);
        Assert.NotEqual(SurvivalAction.Continue, Policy.Evaluate(struck with { Life = 25, BossDiesIn = TimeSpan.FromSeconds(1.2) }).Action);
    }

    [Fact]
    public void How_soon_a_boss_dies_is_told_by_how_its_life_fell_of_late()
    {
        Monster Boss(uint id, double left) => Foe(3, MonsterType.SuperUnique, MonsterId.Hephasto) with { Id = new UnitId(id), Stats = new StatList([new Stat(StatId.Life, (int)(Monster.FullLife * left / 100))]) };
        var (watch, began) = (new BossFallWatch(), new DateTime(2026, 12, 28, 23, 11, 40, DateTimeKind.Utc));
        Assert.Null(watch.Look(began, [Boss(1, 40)]));
        Assert.Null(watch.Look(began.AddSeconds(1), [Boss(1, 34)])); // (too short a while to judge by)
        Assert.Equal(1.0, watch.Look(began.AddSeconds(5), [Boss(1, 6.667)])!.Value.TotalSeconds, 1);
        // Nothing of the last fight's, none for one whose life stays, nor for two of which one stays.
        Assert.Null(watch.Look(began.AddSeconds(6), [Boss(2, 50)]));
        Assert.Null(watch.Look(began.AddSeconds(10), [Boss(2, 50)]));
        Assert.Null(watch.Look(began.AddSeconds(11), []));
    }

    // (Left for potions with Fangskin at 1 %, the whole temple to be done again: run4330 09:31:56, 28 December 2026.)
    [Fact]
    public void A_named_boss_all_but_dead_is_finished_in_any_level_before_the_trip_for_potions()
    {
        Monster Boss(int left) => Foe(3, MonsterType.SuperUnique, MonsterId.Zombie) with { Stats = new StatList([new Stat(StatId.Life, Monster.FullLife * left / 100)]) };
        var losing = Falling(InNightmare(Context(life: 43, belt: BeltOf(Greater), enemies: [.. Pack(4), Boss(1)])) with { TownPortals = 3 }, 12);
        Assert.NotEqual(SurvivalAction.Retreat, Policy.Evaluate(losing).Action);
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(losing with { Enemies = [.. Pack(4), Boss(10)] }).Action);
        // One nearly dead that is no named boss keeps nobody there.
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(losing with { Enemies = [.. Pack(4), Boss(1) with { Type = MonsterType.Normal }] }).Action);
        // Nor any at all with the next second their last.
        Assert.NotEqual(SurvivalAction.Continue, Policy.Evaluate(losing with { Life = 15 }).Action);
    }

    [Fact]
    public void In_a_boss_s_level_a_boss_near_sends_them_through_their_portal_by_how_far_it_is()
    {
        var lair = InNightmare(Context(life: 55, enemies: [Foe(20, MonsterType.Unique, MonsterId.Mephisto)], area: AreaId.DuranceOfHateLevel3)) with
        {
            InHitAndRunLevel = true,
            OwnPortalDistance = 20,
        };
        // 20 steps: 2.9 s of 14% a second, and one blow of 30: from 70% on.
        var decided = Policy.Evaluate(lair);
        Assert.Equal(SurvivalAction.Retreat, decided.Action);
        Assert.StartsWith("A boss near, 55% life, losing 0 a second with 1 monsters about (weighed: the way to town ", decided.Reason, StringComparison.Ordinal);
        Assert.EndsWith(" kept): to town through their portal (the boss stays hurt).", decided.Reason, StringComparison.Ordinal);
        Assert.NotEqual(SurvivalAction.Retreat, Policy.Evaluate(lair with { Life = 80 }).Action);
        // With a rejuvenation in the belt the character drinks it and fights on: the way to town lets the boss heal.
        Assert.Equal(SurvivalAction.DrinkRejuvenation, Policy.Evaluate(lair with { Belt = BeltOf(Rejuvenation) }).Action);
        // One teleport from it, or beside it, the character stays longer.
        Assert.NotEqual(SurvivalAction.Retreat, Policy.Evaluate(lair with { OwnPortalOneHopOff = true }).Action);
        Assert.NotEqual(SurvivalAction.Retreat, Policy.Evaluate(lair with { OwnPortalDistance = 3 }).Action);
        // No portal standing and no scroll: no hit and run.
        Assert.NotEqual(SurvivalAction.Retreat, Policy.Evaluate(lair with { OwnPortalDistance = null }).Action);
        // A super unique strikes less hard; below half their life, a rejuvenation first.
        Assert.NotEqual(SurvivalAction.Retreat, Policy.Evaluate(lair with { Life = 65, Enemies = [Foe(20, MonsterType.SuperUnique)] }).Action);
        Assert.Equal(SurvivalAction.DrinkRejuvenation, Policy.Evaluate(lair with { Life = 45, Belt = BeltOf(Rejuvenation) }).Action);
    }

    // (The Ancients in Hell: two potions drunk in 24 s, the first at 68 %, twelve left in the bag as the game was left; run4677 13:15:10-13:15:34, 2 January 2027.)
    [Fact]
    public void Struck_by_a_boss_a_healing_potion_is_at_work_all_along()
    {
        Item[] bag = [.. Enumerable.Range(0, 4).Select(_ => CarriedOf(PotionType.Healing))];
        var struck = Context(life: 84, belt: BeltOf(Super), enemies: [Foe(3, MonsterType.SuperUnique, MonsterId.Hephasto)], @class: CharacterClass.Paladin) with
        {
            Carried = bag,
            LifeSeen = [new LifeReading(Now.AddSeconds(-2.1), 100), new LifeReading(Now.AddSeconds(-2), 84), new LifeReading(Now.AddSeconds(-1), 84), new LifeReading(Now, 84)],
        };
        Assert.Equal((SurvivalAction.DrinkHealing, Super), (Policy.Evaluate(struck).Action, Policy.Evaluate(struck).BeltPotion));
        // Not with one at work, nobody striking, no boss about, or the last few.
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(struck with { Drunk = [new PotionDrunk(ItemId.SuperHealingPotion, Now.AddSeconds(-1))] }).Action);
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(struck with { LifeSeen = [new LifeReading(Now.AddSeconds(-2), 84), new LifeReading(Now, 84)] }).Action);
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(struck with { Enemies = [Foe(3)] }).Action);
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(struck with { Carried = [] }).Action);
    }

    // (Infector of Souls: nothing left to drink, their portal beside them, and 75 % to nothing within a second; run4390 00:11:10, 29 December 2026.)
    [Fact]
    public void Near_a_boss_the_last_rejuvenation_is_for_the_way_to_potions()
    {
        var struck = Falling(InNightmare(Context(life: 90, enemies: [.. Pack(4), Foe(5, MonsterType.SuperUnique, MonsterId.VenomLord)], area: AreaId.ChaosSanctuary)), 10) with
        {
            InHitAndRunLevel = true,
            OwnPortalDistance = 5,
            TownPortals = 5,
        };
        var drunk = struck with { Timers = struck.Timers with { LastRejuvenation = Now.AddSeconds(-1) } };
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(drunk).Action);
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(drunk with { Belt = BeltOf(Rejuvenation) }).Action);
        // With more to drink the character fights on, and so with none drunk of late.
        Assert.NotEqual(SurvivalAction.Retreat, Policy.Evaluate(drunk with { Belt = BeltOf(Rejuvenation, Rejuvenation) }).Action);
        Assert.NotEqual(SurvivalAction.Retreat, Policy.Evaluate(drunk with { Belt = BeltOf(Greater) }).Action);
        Assert.NotEqual(SurvivalAction.Retreat, Policy.Evaluate(struck).Action);
    }

    // (Mephisto of Hell, run4242 09:52:55, 27 December 2026: a hop to 36 off the portal, and two seconds later it was too far.)
    [Theory]
    [InlineData(3, 32, SurvivalAction.Retreat)]
    [InlineData(20, 40, SurvivalAction.HopAway)]
    public void Beside_their_own_portal_the_character_goes_through_it_and_does_not_hop_away_from_it(int off, int life, SurvivalAction expected)
    {
        var lair = InNightmare(Context(life: life, belt: BeltOf(Greater), enemies: [Foe(20, MonsterType.Unique, MonsterId.Mephisto)], area: AreaId.DuranceOfHateLevel3)) with
        {
            InHitAndRunLevel = true,
            OwnPortalDistance = off,
            TownPortals = 5,
            SafeLanding = () => new Point(Here.X - 30, Here.Y),
        };
        Assert.Equal(expected, Policy.Evaluate(lair).Action);
    }

    // (The High Council's courtyard in Hell, run4360 16:40:12, 28 December 2026: 97 % to 62 % at one blow, the portal 21 steps off, and the game left.)
    [Theory]
    [InlineData(1, 62, 21, SurvivalAction.Retreat)]
    [InlineData(5, 62, 21, SurvivalAction.LeaveGame)] // the same in five blows: more of them come on the way
    [InlineData(1, 38, 21, SurvivalAction.LeaveGame)] // one more of it kills
    [InlineData(1, 62, 45, SurvivalAction.LeaveGame)] // the portal too far
    public void One_blow_is_not_what_every_second_of_the_way_to_the_portal_takes(int blows, int life, int off, SurvivalAction expected)
    {
        var context = Context(life: life, enemies: [Foe(31)], area: AreaId.Travincal) with { Difficulty = Difficulty.Hell, InHitAndRunLevel = true, OwnPortalDistance = off };
        var struck = context with
        {
            LifeSeen = [.. Enumerable.Range(0, 31).Select(i => new LifeReading(Now.AddSeconds((i - 30) / 10.0), life + (35 * Math.Min(blows, (30 - i + 1) / 2) / blows)))],
        };
        Assert.Equal(expected, Policy.Evaluate(struck).Action);
    }

    // (Cursed among 13, 90 % to 46 % at one blow, their portal 2 off, and the game left with 25 dead in it: run4499 07:27:43, 30 December 2026.)
    [Theory]
    [InlineData(2, false, false, SurvivalAction.Retreat)]
    [InlineData(5, false, false, SurvivalAction.Retreat)]
    [InlineData(7, false, false, SurvivalAction.Retreat)]
    [InlineData(2, true, false, SurvivalAction.LeaveGame)] // still rising: the menu is quicker
    [InlineData(12, false, false, SurvivalAction.LeaveGame)] // a way to run first
    [InlineData(2, false, true, SurvivalAction.Continue)] // on the way through it already
    public void Beside_their_open_portal_the_game_is_never_left(int off, bool rises, bool retreating, SurvivalAction expected)
    {
        var struck = Context(life: 30, enemies: Pack(5, 4), area: AreaId.ChaosSanctuary, @class: CharacterClass.Assassin) with
        {
            Difficulty = Difficulty.Hell, InHitAndRunLevel = true, OwnPortalDistance = off, OwnPortalRises = rises, TownPortals = 5, Retreating = retreating, States = [StateId.AmplifyDamage],
            LifeSeen = [.. Enumerable.Range(0, 31).Select(i => new LifeReading(Now.AddSeconds((i - 30) / 10.0), i < 29 ? 74 : 30))],
        };
        var decided = Policy.Evaluate(struck);
        Assert.True(expected == decided.Action, $"{decided.Action}: {decided.Reason}");
    }

    // (The Chaos Sanctuary in Hell, run4495 05:38:11, 30 December 2026: 77 % to 54 % at one blow, and some fifty dead given back with the game.)
    [Theory]
    [InlineData(CharacterClass.Assassin, 1, 54, true, 11, SurvivalAction.Retreat)]
    [InlineData(CharacterClass.Paladin, 1, 54, true, 11, SurvivalAction.Retreat)]
    [InlineData(CharacterClass.Paladin, 1, 54, false, 11, SurvivalAction.Continue)] // not cursed: fought on
    [InlineData(CharacterClass.Assassin, 5, 40, true, 11, SurvivalAction.LeaveGame)] // the same in five blows: more of them come meanwhile
    [InlineData(CharacterClass.Assassin, 1, 40, true, 11, SurvivalAction.LeaveGame)] // one more of it leaves too little
    [InlineData(CharacterClass.Assassin, 1, 54, true, 0, SurvivalAction.LeaveGame)] // no scroll
    public void After_one_hard_blow_away_from_a_boss_a_portal_is_opened_and_the_game_kept(CharacterClass who, int blows, int life, bool cursed, int scrolls, SurvivalAction expected)
    {
        var context = Context(life: life, enemies: Pack(4, 6), area: AreaId.ChaosSanctuary, @class: who) with
        {
            Difficulty = Difficulty.Hell, InHitAndRunLevel = true, OwnPortalDistance = 23, TownPortals = scrolls, States = cursed ? [StateId.AmplifyDamage] : [],
        };
        var struck = context with
        {
            LifeSeen = [.. Enumerable.Range(0, 31).Select(i => new LifeReading(Now.AddSeconds((i - 30) / 10.0), life + (23 * Math.Min(blows, (30 - i + 1) / 2) / blows)))],
        };
        var decided = Policy.Evaluate(struck);
        Assert.True(expected == decided.Action, $"{decided.Action}: {decided.Reason}");
        // (On the way it is judged the same: 80 % to 55 % at one blow, sent home, and the game left at the next look; run4515 13:15:34, 30 December 2026.)
        if (expected is SurvivalAction.Retreat)
            Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(struck with { Retreating = true }).Action);
    }

    [Fact]
    public void A_hop_for_their_life_lands_at_their_standing_portal_when_it_is_clear_of_them()
    {
        var portal = new Point(Here.X - 20, Here.Y);
        Assert.Equal(portal, OutOfThePack.BesidePortal(portal, Here, [Foe(10, MonsterType.Unique)]));
        Assert.Null(OutOfThePack.BesidePortal(null, Here, [Foe(10)]));
        Assert.Null(OutOfThePack.BesidePortal(new Point(Here.X - 3, Here.Y), Here, [Foe(20)]));
        Assert.Null(OutOfThePack.BesidePortal(new Point(Here.X + 15, Here.Y), Here, [Foe(10)]));
    }

    // (Run3876, 22 December 2026: the game left at 52 % life, Diablo at 55 % and the seals open.)
    [Fact]
    public void Beside_a_boss_the_way_home_is_taken_while_the_game_can_still_be_left_on_it()
    {
        SurvivalContext Lair(int life) => Falling(Context(life: life, enemies: [Foe(8, MonsterType.Unique, MonsterId.Diablo)], area: AreaId.ChaosSanctuary) with
        {
            Difficulty = Difficulty.Normal, InHitAndRunLevel = true, OwnPortalDistance = 20, TownPortals = 5,
        }, 28);
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(Lair(52)).Action);
        // No time left to leave it later: at once; and on the way too.
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(Lair(24)).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(Lair(24) with { Retreating = true }).Action);
    }

    // (Run3955 21:48:49, 23 December 2026: the game left at 41 % life with Duriel at 8 %, their portal standing 1.3 s away.)
    [Fact]
    public void Beside_a_boss_their_portal_standing_close_is_set_out_for_while_leaving_the_game_would_still_save_them()
    {
        var lair = Falling(Context(life: 41, enemies: [Foe(3, MonsterType.Unique, MonsterId.Duriel)], area: AreaId.DurielsLair) with
        {
            Difficulty = Difficulty.Normal, InHitAndRunLevel = true, OwnPortalDistance = 5, TownPortals = 5,
        }, 35);
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(lair).Action);
        // On the way they go on, until it gets that close.
        Assert.NotEqual(SurvivalAction.LeaveGame, Policy.Evaluate(lair with { Retreating = true }).Action);
        // None standing: a new one takes too long.
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(lair with { OwnPortalDistance = null }).Action);
    }

    // (Run3970 01:04:25, 24 December 2026: at 48 %, losing 254 a second, the game left 3 steps from the portal, which was nearer than the menu.)
    [Fact]
    public void On_the_way_to_a_portal_nearer_than_the_menu_the_game_is_not_left_while_they_live_to_it()
    {
        var home = Falling(Context(life: 31, enemies: [Foe(3, MonsterType.Unique, MonsterId.Diablo)], area: AreaId.ChaosSanctuary) with
        {
            Difficulty = Difficulty.Normal, InHitAndRunLevel = true, OwnPortalDistance = 3, TownPortals = 5, Retreating = true,
        }, 35);
        Assert.NotEqual(SurvivalAction.LeaveGame, Policy.Evaluate(home).Action);
        // Farther off than the menu, the menu.
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(home with { OwnPortalDistance = 12 }).Action);
    }

    // (Run3955 21:53:32, 23 December 2026: home from Duriel at 63 % after two attacks, one burst counted as the way's rate and as the blow kept.)
    [Fact]
    public void Beside_a_boss_one_heavy_blow_is_counted_once_not_for_all_the_way_home_too()
    {
        // 34 % in one blow 0.4 s ago, nothing before it.
        SurvivalContext Lair(int life) => Context(life: life, enemies: [Foe(3, MonsterType.Unique, MonsterId.Duriel)], area: AreaId.DurielsLair) with
        {
            Difficulty = Difficulty.Normal, InHitAndRunLevel = true, OwnPortalDistance = 2, TownPortals = 5,
            LifeSeen = [.. Enumerable.Range(0, 31).Select(i => new LifeReading(Now.AddSeconds(-3 + i / 10.0), i < 26 ? life + 34 : life))],
        };
        Assert.NotEqual(SurvivalAction.Retreat, Policy.Evaluate(Lair(60)).Action);
        // With no life left for the next one, home.
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(Lair(42)).Action);
    }

    // (Run3986 09:43:47, 24 December 2026: 53 % life beside Duriel, whose blow of 40 % had landed over a second before; dead a second later.)
    [Theory]
    [InlineData(48, SurvivalAction.Retreat)]
    [InlineData(80, null)]
    public void Beside_a_boss_its_hardest_blow_of_late_is_kept_for_also_seconds_after_it(int life, SurvivalAction? expected)
    {
        // 40 % in one blow 2.5 s ago, nothing since.
        var lair = Context(life: life, enemies: [Foe(3, MonsterType.Unique, MonsterId.Duriel)], area: AreaId.DurielsLair) with
        {
            Difficulty = Difficulty.Normal, InHitAndRunLevel = true, OwnPortalDistance = 2, TownPortals = 5,
            LifeSeen = [.. Enumerable.Range(0, 31).Select(i => new LifeReading(Now.AddSeconds(-3 + i / 10.0), i < 5 ? Math.Min(100, life + 40) : life))],
        };
        Assert.Equal(expected == SurvivalAction.Retreat, Policy.Evaluate(lair).Action == SurvivalAction.Retreat);
    }

    // (Run3927 15:46:31, 23 December 2026: Diablo's lightning in the Bone Prison, from 90 % to 44 % in two seconds.)
    [Fact]
    public void Shut_in_by_a_bone_prison_and_struck_there_they_go_home_through_the_portal_between_its_bars()
    {
        var caged = Context(life: 88, enemies: [Foe(18, MonsterType.Unique, MonsterId.Diablo)], area: AreaId.ChaosSanctuary) with
        {
            Difficulty = Difficulty.Normal, InHitAndRunLevel = true, OwnPortalDistance = 1, TownPortals = 5, ShutIn = true,
        };
        // Not for the prison alone: the character shoots on over its bars.
        Assert.NotEqual(SurvivalAction.Retreat, Policy.Evaluate(caged).Action);
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(Falling(caged, 20)).Action);
        // With room to step aside, that comes first.
        Assert.NotEqual(SurvivalAction.Retreat, Policy.Evaluate(Falling(caged with { ShutIn = false }, 20)).Action);
    }

    [Fact]
    public void Poisoned_again_for_long_another_antidote_is_drunk_from_the_belt_and_no_way_home_taken()
    {
        // (run4193 23:17:53: 73 %, "poisoned for up to 64 s more at 37 a second", home through the portal, with Andariel hurt.)
        var policy = new DefaultSurvivalPolicy(new SurvivalOptions(), _ => true) { PoisonPerSecond = (_, _, _) => 37, PoisonFrames = (_, _) => 25 * 64 };
        var antidote = Potion(PotionType.Antidote, 2);
        var poisoned = InNightmare(Context(life: 73, belt: BeltOf(antidote), enemies: [Foe(10, MonsterType.Unique, MonsterId.Andariel)]))
            with { States = [StateId.Poison], Timers = new() { LastAntidote = Now.AddSeconds(-10) } };
        Assert.Equal(SurvivalAction.DrinkAntidote, policy.Evaluate(poisoned).Action);
        // Not before the last one can show, and none for a poison that takes little.
        Assert.NotEqual(SurvivalAction.DrinkAntidote, policy.Evaluate(poisoned with { Timers = new() { LastAntidote = Now.AddSeconds(-1) } }).Action);
        Assert.NotEqual(SurvivalAction.DrinkAntidote,
            new DefaultSurvivalPolicy(new SurvivalOptions(), _ => true) { PoisonPerSecond = (_, _, _) => 1, PoisonFrames = (_, _) => 25 * 4 }.Evaluate(poisoned).Action);
    }

    [Theory]
    [InlineData(4, 0, 3, 3)] // Andariel ahead: as many as there are cells
    [InlineData(4, 1, 20, 3)]
    [InlineData(2, 0, 5, 0)] // a trip's two leave loot its room
    [InlineData(2, 0, 6, 2)]
    [InlineData(4, 5, 9, 0)]
    public void Antidotes_for_a_boss_ahead_take_the_bags_last_cells(int planned, int had, int cells, int bought) =>
        Assert.Equal(bought, D2Dotnet.Automation.Town.RestockService.SpecialPotionsFitting(planned, had, cells));

    // (Kessra across the Spider Forest: run4440 15:46:17, 29 December 2026.)
    [Theory]
    [InlineData(20, true, 0, false, true)]
    [InlineData(20, true, 8, false, false)] // the bag is not opened among monsters
    [InlineData(20, true, 8, true, true)] // but among blinded ones
    [InlineData(20, true, 3, true, false)] // with none of them beside the character
    [InlineData(20, false, 0, false, false)]
    [InlineData(60, true, 0, false, false)]
    public void Nearly_out_of_stamina_with_nothing_near_a_potion_of_it_is_drunk(int stamina, bool carried, int foeAt, bool blinded, bool drinks)
    {
        var context = Context(life: 100) with
        {
            Stamina = stamina, Carried = carried ? [CarriedOf(PotionType.Stamina)] : [], Enemies = foeAt > 0 ? [Foe(foeAt)] : [], States = blinded ? [StateId.CloakOfShadows] : [],
        };
        Assert.Equal(drinks, Policy.Evaluate(context).Action == SurvivalAction.DrinkStamina);
    }

    [Fact]
    public void An_antidote_when_poisoned_or_beside_a_boss_that_poisons_and_a_thawing_potion_beside_Duriel()
    {
        var antidote = Potion(PotionType.Antidote, 2);
        var poisoned = Context(life: 80, belt: BeltOf(antidote)) with { States = [StateId.Poison] };
        Assert.Equal(new SurvivalDecision(SurvivalAction.DrinkAntidote, "poisoned") { BeltPotion = antidote }, Policy.Evaluate(poisoned));
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(poisoned with { Timers = new() { LastAntidote = Now.AddSeconds(-20) } }).Action);

        // Among monsters: from the belt, a key; not from the inventory, whose panel holds them still under their blows.
        Assert.Equal(SurvivalAction.DrinkAntidote, Policy.Evaluate(poisoned with { Enemies = [Foe(8)] }).Action);
        var carried = Context(life: 80) with { States = [StateId.Poison], Carried = [CarriedOf(PotionType.Antidote)] };
        Assert.Equal(SurvivalAction.DrinkAntidote, Policy.Evaluate(carried).Action);
        Assert.NotEqual(SurvivalAction.DrinkAntidote, Policy.Evaluate(carried with { Enemies = [Foe(8)] }).Action);

        var andariel = Context(life: 89, enemies: [Foe(10, MonsterType.Unique, MonsterId.Andariel)]) with { Carried = [CarriedOf(PotionType.Antidote)] };
        var decision = Policy.Evaluate(andariel);
        Assert.Equal(new SurvivalDecision(SurvivalAction.DrinkAntidote, "a poisoning boss near"), decision);

        var duriel = Context(life: 95, enemies: [Foe(15, MonsterType.Unique, MonsterId.Duriel)]) with { Carried = [CarriedOf(PotionType.Thawing)] };
        Assert.Equal(new SurvivalDecision(SurvivalAction.DrinkThawing, "Duriel near"), Policy.Evaluate(duriel));
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(duriel with { States = [StateId.Thawing] }).Action);
        Assert.Equal(new SurvivalDecision(SurvivalAction.DrinkThawing, "Mephisto near"),
            Policy.Evaluate(duriel with { Enemies = [Foe(15, MonsterType.Unique, MonsterId.Mephisto)] }));
    }

    // (-37 % at Travincal in Hell, two Blizzards for all their life: run4218 04:36:56-04:37:01, 27 December 2026.)
    [Theory]
    [InlineData(63, true, true)]
    [InlineData(130, true, false)]
    [InlineData(63, false, false)]
    public void A_thawing_potion_before_the_first_of_one_that_casts_cold_where_that_resistance_is_below_nothing(int coldStat, bool casts, bool drinks)
    {
        var policy = new DefaultSurvivalPolicy(new SurvivalOptions(), _ => false) { CastsCold = _ => casts };
        var context = Context(life: 100, belt: BeltOf(Potion(PotionType.Thawing, 3)), enemies: [Foe(25)]) with { ColdResist = coldStat, Difficulty = Difficulty.Hell };
        Assert.Equal(drinks, policy.Evaluate(context).Action == SurvivalAction.DrinkThawing);
        // (With the potion at work its resistance counts among theirs: +50. The next as it is about to end, not before.)
        var warm = context with { States = [StateId.Thawing], ColdResist = coldStat + 50 };
        Assert.NotEqual(SurvivalAction.DrinkThawing, policy.Evaluate(warm with { Timers = new() { LastThawing = Now.AddSeconds(-20) } }).Action);
        Assert.Equal(drinks, policy.Evaluate(warm with { Timers = new() { LastThawing = Now.AddSeconds(-28.5) } }).Action == SurvivalAction.DrinkThawing);
        Assert.NotEqual(SurvivalAction.DrinkThawing, policy.Evaluate(context with { States = [StateId.Thawing] }).Action);
    }

    // (Bone Mages at 17 % cold resistance: run4102 16:56:36, 25 December 2026.)
    [Theory]
    [InlineData(StateId.Cold, 95, true)]
    [InlineData(StateId.Cold, 82, false)]
    [InlineData(StateId.Poison, 95, false)]
    public void A_thawing_potion_from_the_belt_when_chilled_and_losing_life(StateId state, int before, bool drinks)
    {
        var context = Context(life: 80, belt: BeltOf(Potion(PotionType.Thawing, 3)), enemies: [Foe(9)]) with
        {
            States = [state],
            LifeSeen = [new LifeReading(Now.AddSeconds(-2), before)],
        };
        Assert.Equal(drinks, Policy.Evaluate(context).Action == SurvivalAction.DrinkThawing);
        Assert.NotEqual(SurvivalAction.DrinkThawing, Policy.Evaluate(context with { States = [state, StateId.Thawing] }).Action);
    }

    [Fact]
    public void Mana_while_fighting_a_caster_s_first_when_the_character_is_nearly_out_of_it()
    {
        var mana = Potion(PotionType.Mana, 1);
        var fight = Context(life: 60, mana: 10, belt: BeltOf(Greater, mana), enemies: [Foe(20)]);
        // A caster at 10% with life holding: mana before healing.
        Assert.Equal(SurvivalAction.DrinkMana, Policy.Evaluate(fight).Action);
        // A build that uses no mana: healing first. (Not the War Cry Barbarian, who lives on mana after their respec, as the
        // Hammerdin after theirs.)
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(fight with { UsesMana = false }).Action);
        // Not fighting: none (mana comes back on its own).
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(Context(mana: 10, belt: BeltOf(mana))).Action);
        // One at work already: not another of the same.
        Assert.NotEqual(SurvivalAction.DrinkMana, Policy.Evaluate(fight with { Drunk = [new PotionDrunk(ItemId.MinorManaPotion, Now.AddSeconds(-1.1))] }).Action);
    }

    // (Seventeen ghosts of three unique packs, 34 % mana and no potion: ten seconds on, dead; run4573 06:53:44-06:53:54, 31 December 2026.)
    [Fact]
    public void Among_several_that_drain_mana_a_caster_goes_for_more_once_the_last_potion_is_drunk()
    {
        var drained = Context(life: 100, mana: 34, enemies: [Foe(9), Foe(10), Foe(11)]) with { Class = CharacterClass.Necromancer, UsesMana = true, ManaDrainers = 3, TownPortals = 5 };
        var home = Policy.Evaluate(drained);
        Assert.Equal((SurvivalAction.Retreat, true, true), (home.Action, home.FleeToTown, home.ForMana));
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(drained with { ManaDrainers = 2 }));
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(drained with { Mana = 60 }));
        Assert.NotEqual(SurvivalAction.Retreat, Policy.Evaluate(drained with { Belt = BeltOf(Potion(PotionType.Mana, 1)) }).Action);
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(drained with { UsesMana = false }));
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(drained with { Area = AreaId.ArreatSummit }));
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(drained with { TownPortals = 0 }));
    }

    [Fact]
    public void Out_of_mana_with_none_to_drink_a_caster_waits_or_goes_to_town_for_it_by_portal()
    {
        var wait = new SurvivalDecision(SurvivalAction.WaitForMana, "Mana is at 3% and no mana potion is left: waiting for it to come back.") { Need = PotionType.Mana };
        var dry = Context(life: 80, mana: 3, enemies: [Foe(22)]);
        Assert.Equal(wait, Policy.Evaluate(dry));
        Assert.Equal(wait, Policy.Evaluate(dry with { Class = CharacterClass.Necromancer, UsesMana = true }));
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(dry with { Class = CharacterClass.Paladin, UsesMana = false }));
        // Monsters within 20: no standing there; to town by portal for mana, never out of the game for it, and not twice
        // within a minute.
        Assert.Equal(new SurvivalDecision(SurvivalAction.Retreat, "Mana is at 3%, no mana potion left and 1 monsters about: to town for mana, by portal (what was killed stays dead).") { FleeToTown = true, ForMana = true },
            Policy.Evaluate(dry with { Enemies = [Foe(15)], TownPortals = 2 }));
        // Some in the bag, a belt column free for them: the belt is filled there and then (run3901 08:27:50).
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(dry with { Enemies = [Foe(15)], TownPortals = 2, Carried = [CarriedOf(PotionType.Mana)] }));
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(dry with { Enemies = [Foe(15)], TownPortals = 2, Timers = dry.Timers with { LastFleeToTown = Now.AddSeconds(-30) } }));
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(dry with { Enemies = [Foe(15)] }));
        // On Arreat Summit: on, as the Ancients stand whole again after a trip (run4151 08:08:54), and one from afar too (Korlic alone at 23 %, run4279 21:22:17).
        var ancients = dry with { Area = AreaId.ArreatSummit, Fights = CombatKind.Melee, Enemies = [Foe(3), Foe(4)], TownPortals = 2 };
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(ancients));
        Assert.Equal((SurvivalAction.Retreat, true), (Policy.Evaluate(ancients with { Area = AreaId.Travincal }).Action, Policy.Evaluate(ancients with { Area = AreaId.Travincal }).ForMana));
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(ancients with { Fights = CombatKind.Ranged }));
        // A caster whose weapon fights on in Normal: on against one, to town among a pack (the character does not walk into one to swing).
        var swings = dry with { SwingsWithoutMana = true, Fights = CombatKind.Trapper, TownPortals = 2 };
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(swings with { Enemies = [Foe(15)] }));
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(swings with { Enemies = [Foe(15), Foe(16), Foe(17)] }).Action);
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(swings with { Fights = CombatKind.Melee, Enemies = [Foe(15), Foe(16), Foe(17)] }));
        // A rejuvenation fills mana too: one beyond the two kept for their life.
        Assert.Equal(new SurvivalDecision(SurvivalAction.DrinkRejuvenation, "no mana potion left") { BeltPotion = Rejuvenation, Emergency = true, Need = PotionType.Mana },
            Policy.Evaluate(dry with { Mana = 10, Belt = BeltOf(Rejuvenation, Rejuvenation, Rejuvenation) }));
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(dry with { Mana = 10, Belt = BeltOf(Rejuvenation, Rejuvenation) }));
    }

    // (Apparitions burning a Paladin's mana as fast as the potion gave it: run4128 00:53:43, 26 December 2026.)
    [Theory]
    [InlineData(CharacterClass.Paladin)]
    [InlineData(CharacterClass.Sorceress)]
    public void Mana_burned_as_fast_as_a_potion_gives_it_is_worth_a_rejuvenation(CharacterClass @class)
    {
        var burned = Context(life: 70, mana: 1, @class: @class, belt: BeltOf(Rejuvenation, Rejuvenation, Rejuvenation), enemies: [Foe(3)]) with
        {
            Drunk = [new PotionDrunk(ItemId.GreaterManaPotion, Now.AddSeconds(-1.5))],
            LifeSeen = [.. Enumerable.Range(0, 21).Select(i => new LifeReading(Now.AddSeconds(-2 + i / 10.0), 70) { ManaPoints = new VitalReading(Now.AddSeconds(-2 + i / 10.0), 1, 105, null) })],
        };
        var decision = Policy.Evaluate(burned);
        Assert.Equal((SurvivalAction.DrinkRejuvenation, (PotionType?)PotionType.Mana), (decision.Action, decision.Need));
        // Not at full life, nor of the two kept for it, nor while the potion has had no second yet.
        foreach (var not in new[] { burned with { Life = 95 }, burned with { Belt = BeltOf(Rejuvenation, Rejuvenation) }, burned with { LifeSeen = [.. burned.LifeSeen.Skip(15)] } })
            Assert.NotEqual(SurvivalAction.DrinkRejuvenation, Policy.Evaluate(not).Action);
    }

    // (Ismail Vilehand burning a Necromancer's: run4582 09:47:29-09:47:53, 31 December 2026.)
    [Theory]
    [InlineData(CharacterClass.Necromancer)]
    [InlineData(CharacterClass.Sorceress)]
    public void Mana_burned_as_fast_as_it_comes_with_the_portal_near_is_fetched_in_town(CharacterClass @class)
    {
        var burned = Context(life: 90, mana: 1, @class: @class, belt: BeltOf(Potion(PotionType.Mana, 1)), enemies: [Foe(3)]) with
        {
            UsesMana = true, ManaDrainers = 1, InHitAndRunLevel = true, OwnPortalDistance = 4,
            Drunk = [new PotionDrunk(ItemId.GreaterManaPotion, Now.AddSeconds(-1.5))],
            LifeSeen = [.. Enumerable.Range(0, 21).Select(i => new LifeReading(Now.AddSeconds(-2 + i / 10.0), 90) { ManaPoints = new VitalReading(Now.AddSeconds(-2 + i / 10.0), 1, 347, null) })],
        };
        var decision = Policy.Evaluate(burned);
        Assert.Equal((SurvivalAction.Retreat, true, true), (decision.Action, decision.FleeToTown, decision.ForMana));
        // Not with nobody about that drains it, nor the portal far off, nor before the potion has had its second.
        foreach (var not in new[] { burned with { ManaDrainers = 0 }, burned with { OwnPortalDistance = 60 }, burned with { LifeSeen = [.. burned.LifeSeen.Skip(15)] } })
            Assert.NotEqual(SurvivalAction.Retreat, Policy.Evaluate(not).Action);
    }

    [Theory]
    [InlineData(CharacterClass.Necromancer)]
    [InlineData(CharacterClass.Sorceress)]
    public void Rejuvenations_in_one_belt_column_and_in_the_bag_count_for_mana_too(CharacterClass characterClass)
    {
        // Osmund at 9 % mana among eight, four in one column and three in the bag (run4110 19:06:36): to town with none drunk.
        var dry = Context(life: 80, mana: 9, enemies: [Foe(8), Foe(9)]) with { Class = characterClass, UsesMana = true, TownPortals = 2 };
        Item Row(int row) => Rejuvenation with { Position = new Point(Rejuvenation.Position.X, row) };
        Assert.Equal(SurvivalAction.DrinkRejuvenation, Policy.Evaluate(dry with { Belt = BeltOf(Row(0), Row(1), Row(2), Row(3)) }).Action);
        Assert.Equal(SurvivalAction.DrinkRejuvenation, Policy.Evaluate(dry with { Belt = BeltOf(Row(0), Row(1)), Carried = [CarriedOf(PotionType.Rejuvenation)] }).Action);
        // The two kept for their life stay.
        Assert.NotEqual(SurvivalAction.DrinkRejuvenation, Policy.Evaluate(dry with { Belt = BeltOf(Row(0), Row(1)) }).Action);
        // One just drunk: not to town in the moment before the next (run4114 20:58:22); dry again after it, the next.
        var four = dry with { Belt = BeltOf(Row(0), Row(1), Row(2), Row(3)) };
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(four with { Timers = four.Timers with { LastRejuvenation = Now.AddSeconds(-0.5) } }));
        Assert.Equal(SurvivalAction.DrinkRejuvenation, Policy.Evaluate(four with { Timers = four.Timers with { LastRejuvenation = Now.AddSeconds(-2) } }).Action);
    }

    [Fact]
    public void One_cast_left_is_out_of_mana_whatever_the_share_of_a_small_pool()
    {
        // Thornwyn, a Druid of level 6 with 30 mana, at 4 (13%, one Firestorm) among 7 in the Dark Wood (run3847 08:45).
        var oneCast = Context(life: 90, mana: 13, enemies: [Foe(12), Foe(14), Foe(16)]) with
        {
            Class = CharacterClass.Druid, UsesMana = true, Fights = CombatKind.Ranged, SwingsWithoutMana = true, TownPortals = 2, CastsLeft = 1,
        };
        Assert.True(oneCast.OutOfMana);
        Assert.Equal(new SurvivalDecision(SurvivalAction.Retreat, "Mana is at 13%, no mana potion left and 3 monsters about: to town for mana, by portal (what was killed stays dead).") { FleeToTown = true, ForMana = true },
            Policy.Evaluate(oneCast));
        // Two casts or more, or an attack that costs nothing: the share decides, as before.
        Assert.False((oneCast with { CastsLeft = 2 }).OutOfMana);
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(oneCast with { CastsLeft = 2 }));
        Assert.False((oneCast with { CastsLeft = null }).OutOfMana);
        // One alone is swung at, but no boss (run3874, the Grand Vizier of Chaos).
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(oneCast with { Enemies = [Foe(12)] }));
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(oneCast with { Enemies = [Foe(12) with { Type = MonsterType.SuperUnique }] }).Action);
        // None near: waiting for it to come back (out of a pool of 30, not only under 5%).
        Assert.Equal(SurvivalAction.WaitForMana, Policy.Evaluate(oneCast with { SwingsWithoutMana = false, Enemies = [Foe(22)] }).Action);
    }

    [Fact]
    public void Mana_is_drunk_for_a_boss_shot_at_from_afar_but_not_for_a_monster_there()
    {
        // Mephisto across the moat, 28 away, at 2% mana with a potion in the belt (run3994 11:01:42-11:04:13).
        var moat = Context(life: 90, mana: 2, enemies: [Foe(28, MonsterType.Unique, MonsterId.Mephisto)], area: AreaId.DuranceOfHateLevel3) with
        {
            Class = CharacterClass.Sorceress, UsesMana = true, Fights = CombatKind.Ranged, Belt = BeltOf(Potion(PotionType.Mana, 0)),
        };
        Assert.Equal(SurvivalAction.DrinkMana, Policy.Evaluate(moat).Action);
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(moat with { Enemies = [Foe(28)] }));
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(moat with { Enemies = [Foe(40, MonsterType.Unique, MonsterId.Mephisto)] }));
        // None left: shot at with what comes back, not waited for.
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(moat with { Belt = BeltOf() }));
    }

    [Fact]
    public void Gold_farming_without_potions_goes_to_town_to_heal()
    {
        var farming = Context(life: 45) with { NoPotions = true, TownPortals = 1 };
        Assert.Equal(new SurvivalDecision(SurvivalAction.Retreat, "Life 45%, mana 100%: no potions while gold farming, to town to heal."), Policy.Evaluate(farming));
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(farming with { TownPortals = 0 }).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(farming with { Life = 10, Enemies = [Foe(10)] }).Action);
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(farming with { Life = 80 }));
        // Between two fights in Hell sooner than in Normal, by a portal only, and not from the middle of one (run4228 06:58:54).
        var between = farming with { Life = 65, Difficulty = Difficulty.Hell };
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(between).Action);
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(between with { Difficulty = Difficulty.Normal }));
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(between with { TownPortals = 0 }));
        Assert.NotEqual(SurvivalAction.Retreat, Policy.Evaluate(between with { Enemies = [Foe(12)] }).Action);
        // A healing potion bought for it in the belt: the usual rules.
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(farming with { Belt = BeltOf(Greater) }).Action);
    }

    [Fact]
    public void Out_of_mana_the_character_fights_on_with_their_weapon_where_it_fights()
    {
        // A Warlock of level 3 stood 25 s in the Den of Evil for mana, whose dagger killed a Fallen a round (run3608).
        var dry = Context(life: 87, mana: 0) with { NoPotions = true, TownPortals = 0 };
        Assert.Equal(SurvivalAction.WaitForMana, Policy.Evaluate(dry).Action);
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(dry with { SwingsWithoutMana = true }));
        var style = new D2Dotnet.Automation.Characters.CombatStyle(D2Dotnet.Automation.Characters.CombatKind.Ranged, 20, 0.75, MeleeIsFallback: true);
        Assert.True(style.SwingsWithoutSkills(Difficulty.Normal));
        Assert.False(style.SwingsWithoutSkills(Difficulty.Nightmare));
        Assert.False(style.SwingsWithoutSkills(null));
        Assert.True((style with { Kind = D2Dotnet.Automation.Characters.CombatKind.Melee, MeleeIsFallback = false }).SwingsWithoutSkills(Difficulty.Hell));
    }

    // (Brakka among the Ghoul Lords of Tal Rasha's Tomb, two and a half minutes of Bash; run4148 05:47:17-05:50:18, 26 December 2026.)
    [Fact]
    public void Out_of_mana_a_War_Cry_Barbarian_goes_for_mana_past_Normal_and_a_Barbarian_who_bashes_fights_on()
    {
        static bool Swings(SkillId skill, Difficulty difficulty) => Profiles.WarCryBarb.AsPlayed(new MainPlayer
        {
            Class = CharacterClass.Barbarian, Skills = new Dictionary<SkillId, SkillPoints> { [skill] = new(12, 0, 0) },
        }).Style.SwingsWithoutSkills(difficulty);
        Assert.False(Swings(SkillId.WarCry, Difficulty.Nightmare));
        Assert.True(Swings(SkillId.WarCry, Difficulty.Normal));
        Assert.True(Swings(SkillId.Bash, Difficulty.Nightmare));

        var among = Context(life: 80, mana: 6) with { CastsLeft = 0, Fights = D2Dotnet.Automation.Characters.CombatKind.Melee, TownPortals = 5, UsesMana = true, Class = CharacterClass.Barbarian, Enemies = [Foe(4)] };
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(among with { SwingsWithoutMana = false }).Action);
        Assert.NotEqual(SurvivalAction.Retreat, Policy.Evaluate(among with { SwingsWithoutMana = true }).Action);
    }

    [Fact]
    public void Gold_farming_out_of_mana_waits_for_it_or_drinks()
    {
        // 87% life, no mana, nothing near: 600 games were left for this in two days.
        var dry = Context(life: 87, mana: 0) with { NoPotions = true, TownPortals = 0 };
        Assert.Equal(SurvivalAction.WaitForMana, Policy.Evaluate(dry).Action);
        // Monsters near: on, whatever the mana.
        var beset = dry with { Enemies = [Foe(10)] };
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(beset));
        Assert.Equal(SurvivalAction.DrinkMana, Policy.Evaluate(beset with { Belt = BeltOf(Potion(PotionType.Mana, 0)) }).Action);
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(dry with { UsesMana = false }));
    }

    /// <summary>
    /// Poisoned: the poison's own drain from the tables counts over all its length, beside a pack too; the monsters' blows only
    /// over the way out. The leaves of run2730 to run2732 (an Oblivion Knight's poison, 7 a second in Nightmare's Sanctuary by the
    /// tables) do not happen again; a strong poison against a low life still gets them out.
    /// </summary>
    [Theory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Paladin)]
    public void Poisoned_the_poisons_own_drain_counts_over_its_length(CharacterClass @class)
    {
        DefaultSurvivalPolicy Poisoning(double perSecond) =>
            new(new SurvivalOptions(), _ => true) { PoisonFrames = (_, _) => 250, PoisonPerSecond = (_, _, _) => perSecond };
        bool Out(SurvivalDecision d) => d.Action is SurvivalAction.LeaveGame or SurvivalAction.Retreat or SurvivalAction.DrinkRejuvenation;
        SurvivalContext Fight(int life, double losing, int pack, int distance) =>
            InNightmare(Falling(Context(life: life, @class: @class, enemies: Pack(pack, distance: distance)), losing)) with { States = [StateId.Poison] };
        var knight = Poisoning(6.8 * 100 / 814); // (their 814 life as 100)
        // (run2731 04:11:40 at 90 %, run2732 04:42:44 at 91 % and 04:46:25 at 72 %, beside packs in melee and further off.)
        foreach (var (life, losing, pack, distance) in new[] { (90, 59.0, 6, 3), (91, 70, 6, 3), (72, 36, 6, 12), (86, 89, 11, 3), (100, 0, 4, 3) })
            Assert.False(Out(knight.Evaluate(Fight(life, losing * 100 / 814, pack, distance))));
        // (A poison that takes more than any potion gives, at 45 %, far from the pack: out, and only for the poison.)
        var strong = Fight(45, 3, 4, 12);
        Assert.True(Out(Poisoning(40).Evaluate(strong)));
        Assert.False(Out(Poisoning(40).Evaluate(strong with { States = [] })));
        // (Andariel's poison, 15.8 a second in Nightmare by the tables, at 28 % with no healing left, as run274 died: out, beside them too.)
        var andariel = Poisoning(15.8 * 100 / 814);
        Assert.True(Out(andariel.Evaluate(Fight(28, 1, 1, 3))));
        Assert.True(Out(andariel.Evaluate(Fight(28, 1, 1, 12))));
        Assert.Equal(14, knight.PoisonLeft(strong)); // (Nightmare's -40 % lengthens it)
        Assert.Equal(7, knight.PoisonLeft(strong with { PoisonLengthReduced = 70 }));
        Assert.Equal(2.5, knight.PoisonLeft(strong with { Difficulty = Difficulty.Normal, PoisonLengthReduced = 90 }));
        Assert.Equal(40 * 1.4, Poisoning(40).PoisonDrain(strong), 3); // (no resistance, less Nightmare's 40)
        Assert.Equal(40 * 0.25, Poisoning(40).PoisonDrain(strong with { PoisonResist = 200 }), 3); // (75 % at most)
    }

    /// <summary>
    /// Only the poison's seconds still to come would put them under, the blows about them the character outlives: to town by portal to be
    /// cured, so what was killed stays dead; out of the game only with no way to town. (At the Hellforge, run3557 16:27:04: 67 %
    /// life, one monster about, no healing potion left, poisoned for 28 s: the character left the game, and met Hephasto's pack again.)
    /// </summary>
    [Theory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Paladin)]
    public void Under_only_by_the_poison_the_character_goes_to_town_by_portal_not_out_of_the_game(CharacterClass @class)
    {
        var policy = new DefaultSurvivalPolicy(new SurvivalOptions(), _ => true) { PoisonFrames = (_, _) => 250, PoisonPerSecond = (_, _, _) => 12 };
        var poisoned = InNightmare(Falling(Context(life: 45, @class: @class, enemies: Pack(1, distance: 3)), 3))
            with { States = [StateId.Poison], TownPortals = 5 };
        var decision = policy.Evaluate(poisoned);
        Assert.Equal(SurvivalAction.Retreat, decision.Action);
        Assert.True(decision.FleeToTown);
        Assert.Contains("to be cured", decision.Reason, StringComparison.Ordinal);
        Assert.Equal(SurvivalAction.LeaveGame, policy.Evaluate(poisoned with { TownPortals = 0 }).Action);
    }
}
