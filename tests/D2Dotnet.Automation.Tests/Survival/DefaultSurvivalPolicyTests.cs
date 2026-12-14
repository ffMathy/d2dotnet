using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Survival;

/// <summary>
/// Stage 24 of docs/architecture.md: <see cref="DefaultSurvivalPolicy"/>, the SampleBot's DrinkIfNeeded tree moved
/// verbatim, branch by branch: each way out (a rejuvenation, a retreat, leaving), the poison and cold potions, the
/// healing and mana needs, the inventory and the belt, the gold farming without potions, and the options.
/// (<c>SurvivalShadowGoldenTests</c> checks it against the old tree itself over the recorded moments.)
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

    private static Item Carried(PotionType type) => Potion(type, 0, id: null, location: ItemLocation.Inventory);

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

    [Fact]
    public void Full_life_with_nothing_about_goes_on()
    {
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(Context()));
    }

    [Fact]
    public void A_healing_potion_below_70_the_smallest_unless_urgent()
    {
        var minor = Potion(PotionType.Healing, 0, id: ItemId.MinorHealingPotion);
        var greater = Potion(PotionType.Healing, 1, id: ItemId.GreaterHealingPotion);
        var belt = BeltOf(minor, greater);

        var at60 = Policy.Evaluate(Context(life: 60, belt: belt));
        Assert.Equal(SurvivalAction.DrinkHealing, at60.Action);
        Assert.Equal(PotionType.Healing, at60.Need);
        Assert.Same(minor, at60.BeltPotion);

        // Below 45 it is urgent: the largest.
        Assert.Same(greater, Policy.Evaluate(Context(life: 40, belt: belt)).BeltPotion);

        // One works already (its rate in the base stats, or asked for within 1.5 s): none.
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(Context(life: 60, belt: belt) with { LifeReplenishing = true }));
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(Context(life: 60, belt: belt) with { Timers = new() { LastHealing = Now.AddSeconds(-1) } }));

        // One potion a second at most, and none in town.
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(Context(life: 60, belt: belt) with { Timers = new() { LastPotion = Now.AddMilliseconds(-500) } }));
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(Context(life: 10, belt: belt, area: AreaId.RogueEncampment)));
    }

    [Fact]
    public void Shot_at_from_off_the_screen_she_leaves_as_with_monsters_beside_her()
    {
        // The Burning Souls of the Plains of Despair: life falling, none within 15.
        var hit = Context(life: 12, enemies: [Foe(30)]) with { LifeSeen = [new LifeReading(Now.AddSeconds(-1), 40), new LifeReading(Now, 12)] };
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(hit).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(hit with { Enemies = [Foe(40)] }).Action);
        // Not falling, or nothing in reach of a shot: the potions' turn.
        Assert.NotEqual(SurvivalAction.LeaveGame, Policy.Evaluate(Context(life: 12, enemies: [Foe(30)], belt: BeltOf(Potion(PotionType.Healing, 0)))).Action);
        Assert.NotEqual(SurvivalAction.LeaveGame, Policy.Evaluate(hit with { Enemies = [Foe(60)], Belt = BeltOf(Potion(PotionType.Healing, 0)) }).Action);
    }

    // (Its panel holds her still: in 2665 runs she was dead or out within 8 s after 39% of the rejuvenations taken from it.)
    [Fact]
    public void Nothing_is_drunk_from_the_inventory_while_she_is_beset()
    {
        var hurt = Context(life: 60) with { Carried = [Carried(PotionType.Healing), Carried(PotionType.Rejuvenation), Carried(PotionType.Mana)] };
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(hurt with { Enemies = [Foe(8), Foe(9)] }).Action); // (two plain ones leave the time)
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(hurt with { Enemies = Pack(3, 10) }).Action);
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(hurt with { Enemies = [Foe(10, MonsterType.Champion)] }).Action);
        // Life going with one that shoots in reach: the same.
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(hurt with { Enemies = [Foe(40)], LifeSeen = [new LifeReading(Now.AddSeconds(-1), 72), new LifeReading(Now, 60)] }).Action);
        // The belt's is a key: at any time.
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(hurt with { Enemies = Pack(3, 10), Belt = BeltOf(Potion(PotionType.Healing, 0)) }).Action);
        // About to die, a rejuvenation in the pack only: out, not the panel.
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(hurt with { Life = 20, LifeSeen = [new LifeReading(Now, 20)], Enemies = Pack(3, 10) }).Action);
        // Out of mana among them: to town, the potions in the pack of no use.
        var dry = Policy.Evaluate(hurt with { Life = 90, LifeSeen = [new LifeReading(Now, 90)], Mana = 2, Enemies = Pack(3, 10), TownPortals = 5 });
        Assert.Equal("Mana is at 2% with monsters near, and they leave no time for a potion from the inventory: to town.", dry.Reason);
        Assert.Equal(SurvivalAction.Retreat, dry.Action);
        Assert.Equal(SurvivalAction.DrinkMana, Policy.Evaluate(hurt with { Life = 90, LifeSeen = [new LifeReading(Now, 90)], Mana = 2, Enemies = [Foe(20)] }).Action);
    }

    [Fact]
    public void A_healing_potion_from_the_inventory_when_the_belt_has_none()
    {
        var decision = Policy.Evaluate(Context(life: 60) with { Carried = [Carried(PotionType.Healing)] });
        Assert.Equal(new SurvivalDecision(SurvivalAction.DrinkHealing) { Need = PotionType.Healing }, decision);
        Assert.Equal("DrinkHealing (need Healing, inventory)", decision.ToString());
    }

    [Fact]
    public void A_surplus_from_another_kind_s_column_is_drunk_first()
    {
        var planned = Potion(PotionType.Healing, 0);
        var surplus = Potion(PotionType.Rejuvenation, 3);
        var decision = Policy.Evaluate(Context(life: 60, belt: BeltOf(planned, surplus)) with { HealingSurplus = () => surplus });
        Assert.Equal(SurvivalAction.DrinkRejuvenation, decision.Action);
        Assert.Same(surplus, decision.BeltPotion);
        Assert.False(decision.Emergency);
    }

    [Fact]
    public void A_rejuvenation_need_takes_the_largest_healing_potion_without_one()
    {
        // Below 30, nothing about (no way out to take): a rejuvenation is asked for; with none, healing in its place.
        var minor = Potion(PotionType.Healing, 0, id: ItemId.MinorHealingPotion);
        var greater = Potion(PotionType.Healing, 1, id: ItemId.GreaterHealingPotion);
        var decision = Policy.Evaluate(Context(life: 25, belt: BeltOf(minor, greater)));
        Assert.Equal(SurvivalAction.DrinkHealing, decision.Action);
        Assert.Equal(PotionType.Rejuvenation, decision.Need);
        Assert.Same(greater, decision.BeltPotion);

        // Nothing at all: out of the game below a quarter, else on (the need still marked).
        Assert.Equal(new SurvivalDecision(SurvivalAction.LeaveGame, "Life is at 20% and the belt has no healing potion left.") { Need = PotionType.Rejuvenation },
            Policy.Evaluate(Context(life: 20)));
        Assert.Equal(SurvivalDecision.Continue with { Need = PotionType.Rejuvenation }, Policy.Evaluate(Context(life: 27)));
    }

    [Fact]
    public void With_monsters_about_below_a_quarter_a_rejuvenation_else_out_of_the_game()
    {
        var rejuvenation = Potion(PotionType.Rejuvenation, 3);
        var drink = Policy.Evaluate(Context(life: 20, belt: BeltOf(rejuvenation), enemies: Pack(5)));
        Assert.Equal(new SurvivalDecision(SurvivalAction.DrinkRejuvenation, "5 monsters about, instead of leaving") { BeltPotion = rejuvenation, Emergency = true }, drink);

        // Not twice within 3 s: out.
        var again = Policy.Evaluate(Context(life: 20, belt: BeltOf(rejuvenation), enemies: Pack(5)) with { Timers = new() { LastRejuvenation = Now.AddSeconds(-2) } });
        Assert.Equal(new SurvivalDecision(SurvivalAction.LeaveGame, "Life is at 20% with 5 monsters about."), again);

        // The belt dry and a boss close are said.
        var dry = Policy.Evaluate(Context(life: 20, enemies: [Foe(4, MonsterType.Champion), Foe(8)]));
        Assert.Equal("Life is at 20% with 2 monsters about, a boss close, the belt dry.", dry.Reason);
    }

    [Fact]
    public void A_dangerous_curse_in_a_crowd_or_by_a_champion_leaves_20_higher()
    {
        var healing = BeltOf(Potion(PotionType.Healing, 0));
        var context = Context(life: 40, belt: healing, enemies: Pack(6, 8)) with { States = [StateId.AmplifyDamage] };
        Assert.Equal(new SurvivalDecision(SurvivalAction.LeaveGame, "Life is at 40% with 6 monsters about, cursed."), Policy.Evaluate(context));
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(context with { Enemies = [Foe(8, MonsterType.Champion)] }).Action);
        // Three ordinary ones: half of it; one: a fight like any other (at 59% she left the game for it, 2026-12-14).
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(context with { Enemies = Pack(3, 8) }).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(context with { Enemies = Pack(3, 8), Life = 30 }).Action);
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(context with { Enemies = [Foe(8)], Life = 30 }).Action);
        // Weaken does not count; nor a curse with the monster 12 away.
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(context with { States = [StateId.Weaken] }).Action);
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(context with { Enemies = [Foe(12, MonsterType.Champion)] }).Action);
    }

    [Fact]
    public void The_leave_level_follows_the_difficulty_and_the_options()
    {
        var context = Context(life: 35, belt: BeltOf(Potion(PotionType.Healing, 0)), enemies: [Foe(8)]);
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(context).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(context with { Difficulty = Difficulty.Nightmare }).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(context with { Difficulty = Difficulty.Hell, Life = 45 }).Action);

        var careful = new DefaultSurvivalPolicy(new SurvivalOptions { LeaveBelow = new(Normal: 40, Nightmare: 45, Hell: 55) }, _ => false);
        Assert.Equal(SurvivalAction.LeaveGame, careful.Evaluate(context).Action);
        Assert.Equal(40, careful.Options.LeaveBelow.For(null));
    }

    [Fact]
    public void Falling_fast_a_rejuvenation_else_a_town_portal_else_out()
    {
        var context = Context(life: 45, enemies: Pack(2)) with
        {
            LifeSeen = [new LifeReading(Now.AddSeconds(-1), 70), new LifeReading(Now, 45)],
            TownPortals = 3,
        };
        var flee = Policy.Evaluate(context);
        Assert.Equal(SurvivalAction.Retreat, flee.Action);
        Assert.Equal("Life is falling fast: 45% with 2 monsters about; to town to heal.", flee.Reason);
        Assert.True(flee.FleeToTown);

        // Fled within the minute, or no scroll: out of the game.
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(context with { Timers = new() { LastFleeToTown = Now.AddSeconds(-30) } }).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(context with { TownPortals = 0 }).Action);
        // A fall seen 2 s or more ago is not falling fast.
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(context with { LifeSeen = [new LifeReading(Now.AddSeconds(-2), 70), new LifeReading(Now, 45)] }).Action);

        // With a rejuvenation: that first, and the fight goes on.
        var rejuvenation = Potion(PotionType.Rejuvenation, 3);
        var drink = Policy.Evaluate(context with { Belt = BeltOf(rejuvenation) });
        Assert.Equal(new SurvivalDecision(SurvivalAction.DrinkRejuvenation, "falling fast with 2 monsters about") { BeltPotion = rejuvenation, Emergency = true }, drink);
    }

    [Fact]
    public void On_the_way_to_town_out_of_the_game_below_a_quarter_but_a_tenth_beside_her_portal_in_a_boss_s_level()
    {
        var context = Context(life: 20, enemies: [Foe(10)]) with { Retreating = true };
        Assert.Equal(new SurvivalDecision(SurvivalAction.LeaveGame, "Life is at 20% on the way to town."), Policy.Evaluate(context));

        var rejuvenation = Potion(PotionType.Rejuvenation, 3);
        Assert.Equal("instead of leaving the game on the way to town", Policy.Evaluate(context with { Belt = BeltOf(rejuvenation) }).Reason);

        var lair = context with { Area = AreaId.DuranceOfHateLevel3, InHitAndRunLevel = true, OwnPortalDistance = 30 };
        Assert.NotEqual(SurvivalAction.LeaveGame, Policy.Evaluate(lair).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(lair with { Life = 8 }).Action);
    }

    [Fact]
    public void In_a_hit_and_run_level_a_boss_near_sends_her_through_her_portal()
    {
        var lair = Context(life: 65, enemies: [Foe(20, MonsterType.Unique, MonsterId.Mephisto)], area: AreaId.DuranceOfHateLevel3) with
        {
            InHitAndRunLevel = true,
            OwnPortalDistance = 60,
        };
        Assert.Equal(new SurvivalDecision(SurvivalAction.Retreat, "Life is at 65% with a boss near; to town through her standing portal."), Policy.Evaluate(lair));
        // Above 70 with an act boss: on.
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(lair with { Life = 75, LifeSeen = [new LifeReading(Now, 75)] }).Action);
        // No portal standing and no scroll: no hit and run.
        Assert.NotEqual(SurvivalAction.Retreat, Policy.Evaluate(lair with { OwnPortalDistance = null }).Action);
        // A super unique: from 60.
        var council = lair with { Enemies = [Foe(20, MonsterType.SuperUnique, MonsterId.Zombie)] };
        Assert.NotEqual(SurvivalAction.Retreat, Policy.Evaluate(council).Action);
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(council with { Life = 55, LifeSeen = [new LifeReading(Now, 55)] }).Action);
        // Below 50, a rejuvenation first.
        var rejuvenation = Potion(PotionType.Rejuvenation, 3);
        Assert.Equal("a boss near, instead of the way to town",
            Policy.Evaluate(lair with { Life = 45, LifeSeen = [new LifeReading(Now, 45)], Belt = BeltOf(rejuvenation) }).Reason);
        // Low with monsters about and her portal within 15: into it, the boss stays hurt.
        var low = Context(life: 20, enemies: Pack(3), area: AreaId.DuranceOfHateLevel3) with { InHitAndRunLevel = true, OwnPortalDistance = 10, Timers = new() };
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(low with { Retreating = false }).Action);
    }

    [Fact]
    public void An_antidote_when_poisoned_or_beside_a_boss_that_poisons_and_a_thawing_potion_beside_Duriel()
    {
        var antidote = Potion(PotionType.Antidote, 2);
        var poisoned = Context(life: 80, belt: BeltOf(antidote)) with { States = [StateId.Poison] };
        Assert.Equal(new SurvivalDecision(SurvivalAction.DrinkAntidote, "poisoned") { BeltPotion = antidote }, Policy.Evaluate(poisoned));
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(poisoned with { Timers = new() { LastAntidote = Now.AddSeconds(-20) } }).Action);

        // Among monsters: from the belt, a key; not from the inventory, whose panel holds her still under their blows.
        Assert.Equal(SurvivalAction.DrinkAntidote, Policy.Evaluate(poisoned with { Enemies = [Foe(8)] }).Action);
        var carried = Context(life: 80) with { States = [StateId.Poison], Carried = [Carried(PotionType.Antidote)] };
        Assert.Equal(SurvivalAction.DrinkAntidote, Policy.Evaluate(carried).Action);
        Assert.NotEqual(SurvivalAction.DrinkAntidote, Policy.Evaluate(carried with { Enemies = [Foe(8)] }).Action);

        var andariel = Context(life: 89, enemies: [Foe(10, MonsterType.Unique, MonsterId.Andariel)]) with { Carried = [Carried(PotionType.Antidote)] };
        var decision = Policy.Evaluate(andariel);
        Assert.Equal(new SurvivalDecision(SurvivalAction.DrinkAntidote, "a poisoning boss near"), decision);

        var duriel = Context(life: 95, enemies: [Foe(15, MonsterType.Unique, MonsterId.Duriel)]) with { Carried = [Carried(PotionType.Thawing)] };
        Assert.Equal(new SurvivalDecision(SurvivalAction.DrinkThawing, "Duriel near"), Policy.Evaluate(duriel));
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(duriel with { States = [StateId.Thawing] }).Action);
    }

    [Fact]
    public void Mana_while_fighting_a_caster_s_first_and_the_wait_when_none_is_left()
    {
        var mana = Potion(PotionType.Mana, 1);
        var fight = Context(life: 60, mana: 10, belt: BeltOf(Potion(PotionType.Healing, 0), mana), enemies: [Foe(20)]);
        // A caster at 10% with life holding: mana before healing.
        Assert.Equal(SurvivalAction.DrinkMana, Policy.Evaluate(fight).Action);
        // A Barbarian: healing first. (Stage 44: not the Paladin, whose Hammerdin lives on mana.)
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(fight with { Class = CharacterClass.Barbarian }).Action);
        // Not fighting: none (mana comes back on its own).
        Assert.Equal(SurvivalAction.Continue, Policy.Evaluate(Context(mana: 10, belt: BeltOf(mana))).Action);

        // A Sorceress at 3% with none to drink: monsters within 25 but not 20, wait for it to come back.
        var dry = Context(life: 80, mana: 3, enemies: [Foe(22)]);
        Assert.Equal(new SurvivalDecision(SurvivalAction.WaitForMana, "Mana is at 3% and no mana potion is left: waiting for it to come back.") { Need = PotionType.Mana },
            Policy.Evaluate(dry));
        // Monsters within 20: through a portal with life still good, else out.
        var near = dry with { Enemies = [Foe(15)], TownPortals = 2 };
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(near).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(near with { TownPortals = 0 }).Action);
        // A rejuvenation fills mana too: below 15 with no mana potion (not a Sorceress, so no wait).
        var rejuvenation = Potion(PotionType.Rejuvenation, 3);
        var necro = Context(life: 80, mana: 10, belt: BeltOf(rejuvenation), enemies: [Foe(22)], @class: CharacterClass.Necromancer);
        Assert.Equal(new SurvivalDecision(SurvivalAction.DrinkRejuvenation, "no mana potion left") { BeltPotion = rejuvenation, Emergency = true, Need = PotionType.Mana },
            Policy.Evaluate(necro));
    }

    [Fact]
    public void Out_of_mana_with_none_to_drink_any_build_that_lives_on_mana_waits_or_leaves()
    {
        // (Stage 41 of docs/architecture.md: her profile's UsesMana, was a Sorceress only.)
        var dry = Context(life: 80, mana: 3, enemies: [Foe(22)]);
        var wait = new SurvivalDecision(SurvivalAction.WaitForMana, "Mana is at 3% and no mana potion is left: waiting for it to come back.") { Need = PotionType.Mana };
        // The Fire Sorceress, as before.
        Assert.Equal(wait, Policy.Evaluate(dry with { UsesMana = true }));
        // A Necromancer's build that lives on mana too.
        Assert.Equal(wait, Policy.Evaluate(dry with { Class = CharacterClass.Necromancer, UsesMana = true }));
        // A build that does not: nothing to drink, the fight goes on.
        Assert.NotEqual(SurvivalAction.WaitForMana, Policy.Evaluate(dry with { Class = CharacterClass.Paladin, UsesMana = false }).Action);
        // Not known: the class's built-in profile (stage 42; the caster predicate before).
        Assert.Equal(wait, Policy.Evaluate(dry with { Class = CharacterClass.Warlock }));
    }

    [Fact]
    public void A_caster_hemmed_in_past_Normal_leaves_while_there_is_time()
    {
        var hemmed = Context(life: 60) with { Difficulty = Difficulty.Nightmare, Enemies = [.. Enumerable.Range(0, 6).Select(_ => Foe(3))] };
        Assert.Equal(new SurvivalDecision(SurvivalAction.LeaveGame, "Hemmed in: life is at 60% with 6 monsters about."), Policy.Evaluate(hemmed));
        // Five, Normal, a fighter, or life in hand: the fight goes on.
        Assert.NotEqual(SurvivalAction.LeaveGame, Policy.Evaluate(hemmed with { Enemies = [.. hemmed.Enemies.Skip(1)] }).Action);
        Assert.NotEqual(SurvivalAction.LeaveGame, Policy.Evaluate(hemmed with { Difficulty = Difficulty.Normal }).Action);
        Assert.NotEqual(SurvivalAction.LeaveGame, Policy.Evaluate(hemmed with { Fights = CombatKind.Melee }).Action);
        // (A Paladin lives on mana, and stands in the pack he fights.)
        Assert.NotEqual(SurvivalAction.LeaveGame, Policy.Evaluate(hemmed with { UsesMana = true, Fights = CombatKind.Melee, Class = CharacterClass.Paladin }).Action);
        Assert.NotEqual(SurvivalAction.LeaveGame, Policy.Evaluate(hemmed with { Life = 80 }).Action);

        // A rejuvenation heals at once: drunk before she leaves, whatever the life (not twice within 3 s).
        var rejuvenation = hemmed with { Belt = BeltOf(Potion(PotionType.Rejuvenation, 3)) };
        Assert.Equal(SurvivalAction.DrinkRejuvenation, Policy.Evaluate(rejuvenation).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(rejuvenation with { Timers = new() { LastRejuvenation = Now.AddSeconds(-2) } }).Action);

        // Her portal a few steps off in a boss's level: into it, so that the boss stays hurt; too far, out of the game.
        var lair = hemmed with { InHitAndRunLevel = true, OwnPortalDistance = 10 };
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(lair).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(lair with { OwnPortalDistance = 30 }).Action);
        // One teleport off: as good as beside her.
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(lair with { OwnPortalDistance = 30, OwnPortalOneHopOff = true }).Action);
    }

    [Fact]
    public void Low_with_her_portal_one_teleport_off_she_takes_it_while_a_quarter_of_her_life_is_left()
    {
        var low = Context(life: 35, enemies: Pack(3), area: AreaId.ChaosSanctuary) with
        {
            Difficulty = Difficulty.Nightmare, InHitAndRunLevel = true, OwnPortalDistance = 30, OwnPortalOneHopOff = true,
        };
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(low).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(low with { OwnPortalOneHopOff = false }).Action);
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(low with { Life = 20, LifeSeen = [new LifeReading(Now, 20)] }).Action);
    }

    [Fact]
    public void Gold_farming_without_potions_goes_to_town_to_heal()
    {
        var farming = Context(life: 45) with { NoPotions = true, TownPortals = 1 };
        Assert.Equal(new SurvivalDecision(SurvivalAction.Retreat, "Life 45%, mana 100%: no potions while gold farming, to town to heal."), Policy.Evaluate(farming));
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(farming with { TownPortals = 0 }).Action);
        Assert.Equal("Life is at 20% (no potions while gold farming).", Policy.Evaluate(farming with { Life = 20, Enemies = [Foe(10)] }).Reason);
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(farming with { Life = 80 }));
        // A healing potion bought for it in the belt: the usual tree.
        Assert.Equal(SurvivalAction.DrinkHealing, Policy.Evaluate(farming with { Belt = BeltOf(Potion(PotionType.Healing, 0)) }).Action);
    }

    [Fact]
    public void Gold_farming_out_of_mana_waits_for_it_or_drinks_and_leaves_only_with_monsters_near_and_nothing_to_cast()
    {
        // 87% life, no mana, nothing near: 600 games were left for this in two days.
        var dry = Context(life: 87, mana: 0) with { NoPotions = true, TownPortals = 0 };
        Assert.Equal(SurvivalAction.WaitForMana, Policy.Evaluate(dry).Action);
        // Monsters near: a few points still cast the cheapest spell; with none, out (by portal when there is one).
        var beset = dry with { Enemies = [Foe(10)] };
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(beset with { Mana = 7 }));
        Assert.Equal(SurvivalAction.LeaveGame, Policy.Evaluate(beset).Action);
        Assert.Equal(SurvivalAction.Retreat, Policy.Evaluate(beset with { TownPortals = 2 }).Action);
        // A mana potion in the belt is drunk, with no healing potion left too.
        Assert.Equal(SurvivalAction.DrinkMana, Policy.Evaluate(beset with { Belt = BeltOf(Potion(PotionType.Mana, 0)) }).Action);
        // A fighter needs no mana.
        Assert.Equal(SurvivalDecision.Continue, Policy.Evaluate(beset with { UsesMana = false }));
    }
}
