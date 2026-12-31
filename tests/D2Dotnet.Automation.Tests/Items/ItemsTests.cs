using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Movement;
using D2Dotnet.Automation.Town;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>
/// Stage 39 of the architecture's migration: the items and the mercenary moved into the library (ItemRules as GearEvaluator,
/// GearStrengthGoal, KeepPolicy, SellPolicy and the stash's GearStashPolicy; Runewords as RunewordPlanner and
/// RunewordCrafter; TownChores' look over the shops and hunt for bases as BaseHunter, its mercenary as
/// MercenaryService). The golden <c>DecisionGoldenTests.ItemRules_decisions</c> and <c>Runewords_decisions</c> pin the
/// moved decisions over the recorded moments; these pin each piece on its own: what is kept and a supply, what gear is
/// for which slot (theirs and the mercenary's), what the build weighs, the Strength a clear upgrade asks, a charm, a
/// runeword planned, the bases refused this game only (the behaviour commit), the sockets remembered, the mercenary's
/// kind and price, the shops' budget and vendors, and the seams.
/// </summary>
public sealed class ItemsTests
{
    private static GameDatabase Data => GoldenGame.Install!.Data;

    [GoldenTheory]
    [InlineData(ItemId.ChippedRuby)]
    [InlineData(ItemId.Ruby)]
    [InlineData(ItemId.FlawlessRuby)]
    [InlineData(ItemId.PerfectRuby)]
    [InlineData(ItemId.PerfectSkull)]
    public void Every_gem_kept_is_picked_up_too(ItemId gem)
    {
        var gear = new GearEvaluator(Data, _ => null);
        Assert.True(KeepPolicy.IsKept(Plain(gem)));
        Assert.True(gear.IsWorthPickingUp(Plain(gem), Character(CharacterClass.Sorceress, level: 59, strength: 55), [], 200_000));
    }

    // ---- KeepPolicy ----

    [Fact]
    public void Tomes_keys_runes_gems_treasures_and_runewords_are_kept()
    {
        Assert.True(KeepPolicy.IsKept(Plain(ItemId.TomeOfTownPortal)));
        Assert.True(KeepPolicy.IsKept(Plain(ItemId.Key)));
        Assert.True(KeepPolicy.IsKept(Plain(ItemId.TirRune)));
        Assert.True(KeepPolicy.IsKept(Plain(ItemId.HoradricCube)));
        Assert.True(KeepPolicy.IsKept(Plain(ItemId.ShortSword) with { Quality = ItemQuality.Unique }));
        Assert.True(KeepPolicy.IsKept(Plain(ItemId.ShortSword) with { Quality = ItemQuality.Set }));
        Assert.False(KeepPolicy.IsKept(Plain(ItemId.ShortSword) with { Quality = ItemQuality.Magic }));
        Assert.True(KeepPolicy.IsTreasure(Plain(ItemId.ShortSword) with { Quality = ItemQuality.Unique }));
        Assert.True(KeepPolicy.IsRune(Plain(ItemId.ZodRune)));
        Assert.False(KeepPolicy.IsRune(Plain(ItemId.Key)));
    }

    [Fact]
    public void Gold_and_the_two_scrolls_are_supplies_and_a_scroll_goes_into_its_tome()
    {
        Assert.True(KeepPolicy.IsSupply(Plain(ItemId.Gold)));
        Assert.True(KeepPolicy.IsSupply(Plain(ItemId.ScrollOfTownPortal)));
        Assert.False(KeepPolicy.IsSupply(Plain(ItemId.Key)));
        Assert.Equal(ItemId.TomeOfIdentify, KeepPolicy.TomeOf(Plain(ItemId.ScrollOfIdentify)));
        Assert.Equal(ItemId.TomeOfTownPortal, KeepPolicy.TomeOf(Plain(ItemId.ScrollOfTownPortal)));
        Assert.Null(KeepPolicy.TomeOf(Plain(ItemId.Key)));
        var tome = Plain(ItemId.TomeOfTownPortal) with { Stats = new StatList([new Stat(StatId.Quantity, 12)]) };
        Assert.True(KeepPolicy.IsLooseScroll(Plain(ItemId.ScrollOfTownPortal), [tome], full: false));
        Assert.False(KeepPolicy.IsLooseScroll(Plain(ItemId.ScrollOfTownPortal), [tome], full: true));
        Assert.False(KeepPolicy.IsLooseScroll(Plain(ItemId.ScrollOfIdentify), [tome], full: false));
    }

    [Fact]
    public void An_item_with_no_durability_left_is_broken_and_one_that_never_wears_out_is_not()
    {
        Assert.True(KeepPolicy.IsBroken(Plain(ItemId.ShortSword) with
        {
            Stats = new StatList([new Stat(StatId.MaxDurability, 20), new Stat(StatId.Durability, 0)]),
        }));
        Assert.False(KeepPolicy.IsBroken(Plain(ItemId.ShortSword) with
        {
            Stats = new StatList([new Stat(StatId.MaxDurability, 20), new Stat(StatId.Durability, 3)]),
        }));
        Assert.False(KeepPolicy.IsBroken(Plain(ItemId.ShortSword)));
    }

    // ---- GearEvaluator ----

    [GoldenTheory]
    [InlineData("cap", GearSlot.Head)]
    [InlineData("rin", GearSlot.Ring)]
    [InlineData("amu", GearSlot.Neck)]
    [InlineData("lbl", GearSlot.Belt)]
    [InlineData("lsd", GearSlot.Weapon)]
    [InlineData("lrg", GearSlot.Shield)]
    [InlineData("hp1", GearSlot.None)]
    public void Each_kind_of_gear_has_its_slot(string code, GearSlot slot) => Assert.Equal(slot, Gear().SlotOf(Of(code)));

    [GoldenFact]
    public void The_mercenary_s_weapon_is_their_act_s_and_class_items_are_theirs()
    {
        var gear = Gear();
        Assert.Equal(GearSlot.Weapon, gear.MercenarySlotOf(Of("pax"), MonsterId.Guard));
        Assert.Equal(GearSlot.None, gear.MercenarySlotOf(Of("pax"), MonsterId.Rogue2));
        Assert.Equal(GearSlot.Weapon, gear.MercenarySlotOf(Of("sbw"), MonsterId.Rogue2));
        Assert.Equal(GearSlot.Head, gear.MercenarySlotOf(Of("cap"), MonsterId.Guard));
        Assert.Equal(GearSlot.Shield, gear.MercenarySlotOf(Of("lrg"), MonsterId.IronWolf));
        Assert.Equal(GearSlot.None, gear.MercenarySlotOf(Of("lrg"), MonsterId.Guard));
    }

    [GoldenFact]
    public void The_character_wears_what_their_level_strength_and_dexterity_meet()
    {
        var gear = Gear();
        var shield = Of("lrg");
        var needs = shield.Info!.RequiredStrength;
        Assert.True(needs > 10);
        Assert.False(gear.CanWear(Character(CharacterClass.Sorceress, level: 30, strength: needs - 1), shield));
        Assert.True(gear.CanWear(Character(CharacterClass.Sorceress, level: 30, strength: needs), shield));
    }

    // (run3651 18:42:33, 19 December 2026: a Stealth armour put on a Barbarian of level 2, refused by the game.)
    [GoldenFact]
    public void A_runeword_asks_for_the_level_of_its_highest_rune()
    {
        var gear = Gear();
        var leaf = Of("cst") with
        {
            IsRuneword = true, IsSocketed = true,
            Stats = new StatList([new Stat(StatId.FireMinDamage, 5), new Stat(StatId.FireMaxDamage, 30), new Stat(StatId.FireSkills, 3, 1),
                new Stat(StatId.SingleSkill, 3, 36), new Stat(StatId.SingleSkill, 3, 37), new Stat(StatId.SingleSkill, 3, 41),
                new Stat(StatId.ColdResist, 33), new Stat(StatId.ManaAfterKill, 2), new Stat(StatId.NumSockets, 2), new Stat(StatId.DefensePerLevel, 2)]),
        };
        Assert.False(gear.CanWear(Character(CharacterClass.Sorceress, level: 18, strength: 60), leaf));
        Assert.True(gear.CanWear(Character(CharacterClass.Sorceress, level: 19, strength: 60), leaf));
    }

    // (run3661 21:04:56-21:05:01, 19 December 2026: a second Wirt's Leg clicked nine times at Wirt's body, one in their bag.)
    [GoldenFact]
    public void A_quest_item_the_character_holds_one_of_is_not_one_the_character_can_take_from_the_ground()
    {
        var held = Of("leg") with { Id = new UnitId(1), Location = ItemLocation.Inventory };
        var lying = Of("leg") with { Id = new UnitId(2), Location = ItemLocation.Ground };
        Assert.True(lying.IsQuestItem);
        Assert.True(new Inventory { Items = [held, lying] }.HoldsAnother(lying));
        Assert.False(new Inventory { Items = [lying] }.HoldsAnother(lying));
        Assert.False(new Inventory { Items = [held with { Location = ItemLocation.Vendor }, lying] }.HoldsAnother(lying));
    }

    // (Live at level 60: a Light Belt of 83 life, two rows, over every belt of four.)
    [GoldenFact]
    public void Two_rows_more_of_potions_are_worth_more_than_sixty_life_on_a_belt()
    {
        var gear = Gear();
        Item Belt(string code, int life) => Of(code) with { Quality = ItemQuality.Magic, IsIdentified = true, Stats = new StatList([new Stat(StatId.MaxLife, life)]) };
        Assert.True(gear.Score(Belt("hbl", 20), CharacterClass.Sorceress) > gear.Score(Belt("vbl", 80), CharacterClass.Sorceress));
        Assert.True(gear.Score(Belt("hbl", 20), CharacterClass.Sorceress) < gear.Score(Belt("vbl", 95), CharacterClass.Sorceress));
    }

    [GoldenFact]
    public void The_build_weighs_its_maxed_attacks_most_and_a_one_point_utility_least()
    {
        var gear = new GearEvaluator(Data, c => c == CharacterClass.Sorceress
            ? [(SkillId.FireBall, 20), (SkillId.FireMastery, 20), (SkillId.Warmth, 1)]
            : null);
        var needs = gear.NeedsOf(CharacterClass.Sorceress);
        Assert.InRange(needs.Skills[SkillId.FireBall], 30, 50);
        Assert.InRange(needs.Skills[SkillId.FireMastery], 13, 18);
        Assert.Equal(1, needs.Skills[SkillId.Warmth]);
        Assert.True(needs.Caster);
        Assert.Equal(Element.Fire, needs.SpellElement);
        var barbarian = gear.NeedsOf(CharacterClass.Barbarian);
        Assert.Empty(barbarian.Skills);
        // (The War Cry Barbarian spends mana on each cry, ed41cec0: their gear weighs mana as a caster's.)
        Assert.True(barbarian.Caster);
        Assert.Equal(3, barbarian.LifePerVitality);
    }

    [GoldenFact]
    public void A_broken_item_is_worth_repairing_when_it_would_be_worn_repaired_and_the_smith_can()
    {
        var gear = Gear();
        var character = Character(CharacterClass.Sorceress, level: 58, strength: 50);
        Stat[] stats = [new(StatId.MaxDurability, 24), new(StatId.Defense, 16), new(StatId.LightningResist, 30), new(StatId.AllSkills, 1)];
        var lore = Of("hlm") with { Id = new UnitId(1), IsIdentified = true, Stats = new StatList(stats) };
        var worn = Of("skp") with { Id = new UnitId(2), IsIdentified = true, Stats = new StatList([new(StatId.Durability, 11), new(StatId.MaxDurability, 18), new(StatId.Defense, 8)]) };
        Assert.True(KeepPolicy.IsBroken(lore));
        Assert.False(gear.IsUpgrade(lore, character, [worn]));
        Assert.True(gear.IsWorthRepairing(lore, character, [worn]));
        Assert.True(gear.IsUpgrade(GearEvaluator.Repaired(lore), character, [worn]));
        Assert.False(gear.IsWorthRepairing(lore with { IsEthereal = true }, character, [worn]));
        // Whole already, or no better than what is worn.
        Assert.False(gear.IsWorthRepairing(GearEvaluator.Repaired(lore), character, [worn]));
        Assert.False(gear.IsWorthRepairing(worn with { Id = new UnitId(3), Stats = new StatList([new(StatId.MaxDurability, 18), new(StatId.Defense, 8)]) }, character, [worn]));
    }

    [GoldenFact]
    public void Unidentified_magic_has_no_score_and_a_broken_item_scores_nothing()
    {
        var gear = Gear();
        Assert.Null(gear.Score(Of("cap") with { Quality = ItemQuality.Magic, IsIdentified = false }, CharacterClass.Sorceress));
        Assert.Equal(0, gear.Score(Of("cap") with
        {
            Stats = new StatList([new Stat(StatId.MaxDurability, 12), new Stat(StatId.Durability, 0), new Stat(StatId.Defense, 5)]),
        }, CharacterClass.Sorceress));
    }

    [GoldenFact]
    public void Anything_the_character_can_wear_beats_an_empty_slot()
    {
        var gear = Gear();
        var character = Character(CharacterClass.Sorceress, level: 30, strength: 200);
        Assert.True(gear.IsUpgrade(Of("cap"), character, []));
        Assert.False(gear.IsUpgrade(Of("hp1"), character, []));
    }

    [GoldenFact]
    public void A_clear_upgrade_kept_out_by_strength_alone_is_the_strength_wanted_and_one_out_of_reach_is_not()
    {
        var gear = Gear();
        var plate = Of("plt");
        var needs = plate.Info!.RequiredStrength;
        var character = Character(CharacterClass.Sorceress, level: 40, strength: needs - 3);
        Assert.False(gear.CanWear(character, plate));
        Assert.True(gear.Gain(plate, character, []) >= 8, $"a {plate.Class} gains {gear.Gain(plate, character, [])} over no armour");
        Assert.False(gear.IsUpgrade(plate, character, []));
        Assert.Equal(needs, gear.StrengthWanted);
        Assert.Equal(needs, gear.Strength.StrengthWanted);

        var far = Gear();
        far.IsUpgrade(plate, Character(CharacterClass.Sorceress, level: 40, strength: needs - 11), []);
        Assert.Equal(0, far.StrengthWanted);
    }

    // ---- SellPolicy ----

    [GoldenFact]
    public void Keys_tomes_unidentified_magic_and_what_the_character_would_wear_are_not_sold()
    {
        var gear = Gear();
        var sell = new SellPolicy(Data, gear);
        var character = Character(CharacterClass.Sorceress, level: 30, strength: 200);
        Assert.False(sell.IsToSell(Carried(ItemId.Key), character, []));
        Assert.False(sell.IsToSell(Carried(ItemId.TomeOfIdentify), character, []));
        Assert.False(sell.IsToSell(Of("cap") with { Location = ItemLocation.Inventory, Quality = ItemQuality.Magic, IsIdentified = false }, character, []));
        // (Nothing worn on their head: a cap is worn, not sold. Whether the character would wear it is the wish list's, the outfit planner's.)
        var cap = Of("cap") with { Id = new UnitId(40), Location = ItemLocation.Inventory, IsIdentified = true };
        var bank = new D2Dotnet.Automation.Tests.Town.Bank(cap);
        Assert.False(bank.Get<SellPolicy>().IsToSell(cap, bank.Game.Player!, []));
        Assert.True(sell.IsCharm(Of("cm1")));
        Assert.False(sell.IsCharm(Of("cap")));
    }

    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Barbarian)]
    public void Charms_leave_a_4x4_block_of_the_bag_free_the_weakest_going(CharacterClass characterClass)
    {
        var sell = new SellPolicy(Data, Gear());
        var character = Character(characterClass, level: 60, strength: 100);
        Item Charm(string code, int id, int resist) => Of(code) with
        {
            Id = new UnitId((uint)id), Location = ItemLocation.Inventory, Quality = ItemQuality.Magic, IsIdentified = true,
            Stats = new StatList([new Stat(StatId.FireResist, resist), new Stat(StatId.ColdResist, resist), new Stat(StatId.LightningResist, resist)]),
        };
        // Seven grand charms, one cell wide and three high: six fill six columns and leave four free, the seventh would not.
        var grand = Enumerable.Range(1, 7).Select(n => Charm("cm3", 100 + n, 5 + n)).ToList();
        var carried = grand.Select((c, n) => c with { Position = new Point(n, 0) }).ToList();
        Assert.False(sell.IsKeptCharm(carried[0], character, carried));
        Assert.All(carried.Skip(1), c => Assert.True(sell.IsKeptCharm(c, character, carried)));
        // A small one fits under a grand one: still kept, whatever its rank.
        var small = Charm("cm1", 200, 5);
        Assert.True(sell.IsKeptCharm(small, character, carried));
        Assert.True(CharmRules.LeavesFree(carried.Skip(1)));
        Assert.False(CharmRules.LeavesFree(carried));
    }

    [GoldenFact]
    public async Task The_carried_gear_is_explained_once_a_game()
    {
        var sell = new SellPolicy(Data, Gear());
        Assert.True(sell.ExplainOnce(new UnitId(7)));
        Assert.False(sell.ExplainOnce(new UnitId(7)));
        await sell.AfterEnteringAsync(new GameLifecycleContext(GameEntryKind.NewGame, Difficulty.Normal));
        Assert.True(sell.ExplainOnce(new UnitId(7)));
    }

    [GoldenFact]
    public void The_loot_carried_is_worth_the_middle_price_of_its_quality_and_nothing_where_it_is_kept()
    {
        var sell = new SellPolicy(Data, Gear());
        var character = Character(CharacterClass.Sorceress, level: 30, strength: 200);
        Item[] worn = [Of("crn") with { Location = ItemLocation.Equipped, Quality = ItemQuality.Unique, IsIdentified = true }];
        Assert.Equal(0, sell.WorthSelling([Carried(ItemId.Key), Carried(ItemId.TomeOfIdentify)], character, worn));
        // A plain club, and a magic one not identified yet (it is sold once it is).
        var club = Of("clb") with { Location = ItemLocation.Inventory, Quality = ItemQuality.Normal, IsIdentified = true };
        Assert.Equal(125, sell.WorthSelling([club], character, [.. worn, Of("crs") with { Location = ItemLocation.Equipped }]));
        Assert.Equal(1_625, sell.WorthSelling([club, club with { Quality = ItemQuality.Magic, IsIdentified = false }], character, [.. worn, Of("crs") with { Location = ItemLocation.Equipped }]));
    }

    // ---- The stash's policy ----

    [GoldenFact]
    public void The_stash_asks_the_gear_rules()
    {
        var gear = Gear();
        var policy = new GearStashPolicy(gear, new SellPolicy(Data, gear));
        var unique = Of("cap") with { Quality = ItemQuality.Unique, IsIdentified = true };
        Assert.True(policy.IsTreasure(unique));
        Assert.Equal(GearSlot.Head, policy.SlotOf(unique));
        Assert.Equal(GearSlot.Head, policy.MercenarySlotOf(unique, MonsterId.Guard));
        Assert.Equal(gear.Score(unique, CharacterClass.Sorceress), policy.Score(unique, CharacterClass.Sorceress));
        Assert.Equal(gear.MercenaryScore(unique), policy.MercenaryScore(unique));
        Assert.True(policy.IsCharm(Of("cm1")));
    }

    [GoldenFact]
    public void Life_leech_weighs_most_for_the_mercenary_who_drinks_no_potion()
    {
        var gear = Gear();
        var plain = Of("cap") with { Quality = ItemQuality.Magic, IsIdentified = true };
        var leech = plain with { Stats = new StatList([new Stat(StatId.LifeSteal, 8)]) };
        var life = plain with { Stats = new StatList([new Stat(StatId.MaxLife, 30)]) };

        var forThem = gear.MercenaryScore(leech)!.Value - gear.MercenaryScore(plain)!.Value;
        var forABarbarian = gear.Score(leech, CharacterClass.Barbarian)!.Value - gear.Score(plain, CharacterClass.Barbarian)!.Value;

        // (The score smooths a little: about 10 life points a percent.)
        Assert.InRange(forThem, 0.9 * 8 * GearEvaluator.MercenaryLifeStealWorth, 8 * GearEvaluator.MercenaryLifeStealWorth);
        Assert.True(forThem > 4 * forABarbarian);
        Assert.True(gear.MercenaryScore(leech) > gear.MercenaryScore(life));
    }

    // (An Edge's Thorns kept an Insight from ever being planned: Brakka's Rogue, run4145, 26 December 2026.)
    [GoldenTheory]
    [InlineData(SkillId.Thorns, 15)]
    [InlineData(SkillId.Vigor, 10)]
    public void An_aura_that_does_little_does_not_outweigh_Insights_mana(SkillId little, int level)
    {
        var bow = Of("sbb") with { Quality = ItemQuality.Magic, IsIdentified = true };
        Item With(SkillId aura, int at) => bow with { Stats = new StatList([new Stat(StatId.Aura, at, (ushort)aura)]) };
        Assert.True(Gear().MercenaryScore(With(SkillId.Meditation, 12)) > Gear().MercenaryScore(With(little, level)) + 100);
    }

    // (Thornwyn's guard of Hell was given a Stealth of 58 defence for an Iceblink of 256: run4326 08:12:01, 28 December 2026.)
    [GoldenFact]
    public void A_mercenary_is_not_given_a_runeword_for_being_one_in_place_of_the_defence_they_wear()
    {
        var gear = Gear();
        gear.Difficulty = Difficulty.Hell;
        // (Act 2's weights, as that run had them.)
        gear.ResistWorthOf = _ => new ResistWorth(1.96, 0.88, 0.84, 0.52);
        _ = gear.Needs(Character(CharacterClass.Druid, level: 63, strength: 113) with { Area = AreaId.LutGholein });
        var guard = new Monster { Id = new UnitId(9), Class = MonsterId.Guard, Stats = new StatList([new Stat(StatId.Level, 63)]) };
        Item Made(string code, params (StatId Id, int Value)[] stats) => Of(code) with { Stats = new StatList([.. stats.Select(s => new Stat(s.Id, s.Value))]) };
        var stealth = Made("scl", (StatId.Dexterity, 6), (StatId.MaxStamina, 15), (StatId.ManaRecoveryBonus, 15), (StatId.Defense, 58), (StatId.MagicDamageReduction, 3), (StatId.PoisonResist, 30),
            (StatId.FasterRunWalk, 25), (StatId.FasterHitRecovery, 25), (StatId.FasterCastRate, 25)) with { IsRuneword = true };
        var iceblink = Made("spl", (StatId.Defense, 256), (StatId.MagicDamageReduction, 1), (StatId.ColdResist, 30), (StatId.FreezesTarget, 1));
        Assert.True(gear.MercenaryScore(iceblink, guard) > gear.MercenaryScore(stealth, guard));
    }

    // (An Insight foreseen 139 better than the mercenary's was sold once made: run4279 21:16:52, 27 December 2026.)
    [GoldenFact]
    public void A_runeword_is_foreseen_as_it_is_read_once_made_its_damage_in_the_weapon_s_own()
    {
        var @base = Of("9vo") with { Stats = new StatList([new Stat(StatId.NumSockets, 4), new Stat(StatId.TwoHandedMinDamage, 14), new Stat(StatId.TwoHandedMaxDamage, 53)]) };
        var made = Data.RunewordCatalog.Simulate(Data.Runewords.First(r => r.Name == "Insight"), @base, GemSlot.Weapon);
        Assert.Null(made.GetStat(StatId.EnhancedDamage));
        // (What a real one read: 51 to 161, Insight's 200 to 260 %, a Sol's 9 to the least.)
        Assert.InRange(made.GetStat(StatId.TwoHandedMinDamage)!.Value, 14 * 3 + 9, 14 * 36 / 10 + 9);
        Assert.InRange(made.GetStat(StatId.TwoHandedMaxDamage)!.Value, 53 * 3, 53 * 36 / 10);
        // The score sees it: a better roll is a better weapon, and any beats the bare Bill by its damage.
        Item At(int most) => @base with { Stats = new StatList([new Stat(StatId.TwoHandedMinDamage, 51), new Stat(StatId.TwoHandedMaxDamage, most)]) };
        Assert.True(Gear().MercenaryScore(At(190)) > Gear().MercenaryScore(At(161)));
        Assert.True(Gear().MercenaryScore(At(161)) > Gear().MercenaryScore(@base) + 50);
    }

    // ---- RunewordPlanner ----

    [GoldenFact]
    public void A_fingerprint_leaves_out_the_sockets_and_the_durability()
    {
        var a = Of("lsd") with { Stats = new StatList([new Stat(StatId.NumSockets, 3), new Stat(StatId.Durability, 10)]) };
        var b = Of("lsd") with { Stats = new StatList([new Stat(StatId.NumSockets, 2), new Stat(StatId.Durability, 4)]) };
        Assert.Equal(RunewordPlanner.Fingerprint(a), RunewordPlanner.Fingerprint(b));
        Assert.NotEqual(RunewordPlanner.Fingerprint(a), RunewordPlanner.Fingerprint(a with { IsEthereal = true }));
    }

    [GoldenFact]
    public void A_planned_base_is_told_apart_from_one_in_the_game()
    {
        var kind = Data.FindItem("sst")!;
        var planned = RunewordPlanner.Planned(kind, 2);
        Assert.True(RunewordPlanner.IsPlanned(planned));
        Assert.Equal(2, planned.GetStat(StatId.NumSockets));
        Assert.False(RunewordPlanner.IsPlanned(Of("sst")));
    }

    [GoldenFact]
    public void Sockets_read_are_remembered_and_a_base_not_flagged_socketed_has_none()
    {
        var (planner, store, _) = Planner([]);
        var staff = Base("sst", 2);
        Assert.Equal(2, planner.Sockets(staff));
        Assert.True(store.TryGet(RunewordPlanner.Fingerprint(staff), out var kept));
        Assert.Equal(2, kept);
        // (Carried, the count does not always read: the remembered one.)
        Assert.Equal(2, planner.Sockets(staff with { Stats = new StatList([new Stat(StatId.Defense, staff.Info!.MaxDefense)]) }));
        Assert.Equal(0, planner.Sockets(Of("sst")));
    }

    [GoldenFact]
    public async Task Leaf_is_planned_in_a_two_socket_staff_with_Tir_and_Ral_and_a_refused_base_only_for_this_game()
    {
        var (planner, _, _) = Planner([Owned(ItemId.TirRune), Owned(ItemId.RalRune)]);
        var staff = Base("sst", 2);
        var plan = planner.BestFor(staff);
        Assert.NotNull(plan);
        Assert.Equal("Leaf", plan.Runeword.Name);
        Assert.False(plan.ForMercenary);
        Assert.True(plan.Gain > RunewordPlanner.WorthMaking);
        Assert.StartsWith("Leaf (Tir Ral) in a ", plan.ToString(), StringComparison.Ordinal);

        planner.Refuse(staff.Id);
        Assert.Null(planner.BestFor(staff));
        await planner.AfterEnteringAsync(new GameLifecycleContext(GameEntryKind.NewGame, Difficulty.Normal));
        Assert.NotNull(planner.BestFor(staff));
    }

    [GoldenFact]
    public void Their_runewords_are_planned_while_the_mercenary_is_dead_as_they_were_last_seen()
    {
        var (planner, _, game) = Planner(InsightRunes);
        game.Player = Character(CharacterClass.Sorceress, level: 59, strength: 30); // (too weak for a polearm of their own)
        var voulge = Base("vou", 4) with { Location = ItemLocation.Ground };
        Assert.Null(planner.BestFor(voulge)); // (never seen: nobody to plan for)
        game.Monsters = [Guard];
        game.Inventory = new Inventory { Items = [.. InsightRunes, Base("pik", 1) with { Id = new UnitId(31), Location = ItemLocation.Mercenary }] };
        Assert.Equal("Insight", planner.BestFor(voulge)?.Runeword.Name);
        game.Monsters = [];
        game.Inventory = new Inventory { Items = InsightRunes };
        Assert.Equal("Insight", planner.BestFor(voulge)?.Runeword.Name);
        Assert.Contains(planner.Wanted(), p => p is { ForMercenary: true, Runeword.Name: "Insight" });
        Assert.True(planner.IsWorthyBase(voulge));
        // (Another character's is not theirs.)
        game.Player = game.Player! with { Name = "Bram" };
        Assert.Null(planner.BestFor(voulge));
    }

    [GoldenFact]
    public void A_base_for_their_Insight_is_worth_the_last_room_and_a_trip_to_town()
    {
        var (planner, _, game) = Planner(InsightRunes);
        game.Player = Character(CharacterClass.Sorceress, level: 59, strength: 30);
        game.Monsters = [Guard];
        var gear = Gear();
        gear.IsRunewordBase = planner.IsWorthyBase;
        var policy = new DefaultPickupPolicy(gear, TestHost.Stand<IRestockPlan>(), new D2Dotnet.Automation.Survival.FieldMode());
        var voulge = Base("vou", 4) with { Location = ItemLocation.Ground };
        PickupVerdict Asked(int freeColumns, IReadOnlyList<Item> stash)
        {
            var junk = Enumerable.Range(0, 10 - freeColumns).SelectMany(x => Enumerable.Range(0, 4).Select(y => Carried(ItemId.ScrollOfIdentify) with
            {
                Id = new UnitId(1000 + (uint)(x * 4 + y)), Position = new Point(x, y),
            }));
            return policy.Decide(voulge, new PickupContext(game.Player!, new Inventory { Items = [.. stash, .. junk], StashGold = [2_000_000] }, null)).Verdict;
        }

        Assert.Equal(PickupVerdict.Take, Asked(freeColumns: 2, InsightRunes));
        Assert.Equal(PickupVerdict.NeedsRoom, Asked(freeColumns: 0, InsightRunes));
        // Without the runes it is a plain polearm: left.
        game.Inventory = new Inventory();
        Assert.Equal(PickupVerdict.Leave, Asked(freeColumns: 2, []));
    }

    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Barbarian)]
    public void Late_in_a_hunt_for_gold_magic_items_for_the_vendor_are_left_and_what_is_worth_more_or_needed_is_not(CharacterClass characterClass)
    {
        var clock = new Session.FakeClock();
        var hunt = new D2Dotnet.Automation.Survival.GoldHunt(clock);
        var said = new ListLogger<DefaultPickupPolicy>();
        var policy = new DefaultPickupPolicy(Gear(), TestHost.Stand<IRestockPlan>(), new D2Dotnet.Automation.Survival.FieldMode()) { Hunt = hunt, Logger = said };
        var character = Character(characterClass, level: 60, strength: 60);
        Item Found(string code, ItemQuality quality) => Of(code) with { Quality = quality, IsIdentified = false, Location = ItemLocation.Ground };
        var worn = new[] { "cap", "lea" }.Select((c, i) => Of(c) with { Id = new UnitId(70 + (uint)i), Location = ItemLocation.Equipped });
        PickupVerdict Asked(Item item, int full = 0) => policy.Decide(item, new PickupContext(character, new Inventory
        {
            Items = [.. worn, .. Enumerable.Range(0, full).SelectMany(x => Enumerable.Range(0, 4).Select(y => Carried(ItemId.ScrollOfIdentify) with { Id = new UnitId(1000 + (uint)(x * 4 + y)), Position = new Point(x, y) }))],
        }, null)).Verdict;

        hunt.BeginRound();
        Assert.Equal(PickupVerdict.Take, Asked(Found("cap", ItemQuality.Magic)));
        // Taken as long as it fits, and left at once when it does not.
        Assert.Equal(PickupVerdict.Take, Asked(Found("cap", ItemQuality.Magic), full: 7));
        Assert.Equal(PickupVerdict.Leave, Asked(Found("cap", ItemQuality.Magic), full: 9));
        Assert.Equal(PickupVerdict.Take, Asked(Found("cap", ItemQuality.Rare), full: 7));
        // And after the first part of the hunt, said once.
        clock.Fake.Advance(hunt.Options.MagicFor);
        Assert.Equal(PickupVerdict.Leave, Asked(Found("cap", ItemQuality.Magic)));
        Assert.Equal(PickupVerdict.Leave, Asked(Found("lea", ItemQuality.Magic)));
        Assert.All(new[] { ItemQuality.Rare, ItemQuality.Set, ItemQuality.Unique }, quality => Assert.Equal(PickupVerdict.Take, Asked(Found("cap", quality))));
        Assert.Equal(PickupVerdict.Take, Asked(Found("lgl", ItemQuality.Magic))); // (their hands are bare)
        Assert.Equal(PickupVerdict.Take, Asked(Found("cm1", ItemQuality.Magic))); // (a charm)
        Assert.Equal("Magic items are left lying now, the bag is nearly full: only gold, rare, set and unique items, and what the character needs.", Assert.Single(said.Lines));
    }

    // (The hundredth Flawless Diamond: picked up, tried on its full stash tab at every visit, and carried on; run4395 01:06:30, 29 December 2026.)
    [GoldenTheory]
    [InlineData(ItemId.FlawlessDiamond, "glw", 98, false)]
    [InlineData(ItemId.FlawlessDiamond, "glw", 99, true)]
    [InlineData(ItemId.RalRune, "r08", 99, true)]
    [InlineData(ItemId.FalRune, "r19", 99, false)]
    public void A_gem_or_rune_whose_stack_in_the_stash_is_full_is_left_and_the_one_carried_sold(ItemId kind, string code, int stacked, bool full)
    {
        IReadOnlyList<Item> items = [.. Enumerable.Range(0, stacked).Select(i => Of(code) with { Id = new UnitId(5000 + (uint)i), Location = ItemLocation.StackedStash })];
        var character = Character(CharacterClass.Druid, level: 79, strength: 60);
        var policy = new DefaultPickupPolicy(Gear(), TestHost.Stand<IRestockPlan>(), new D2Dotnet.Automation.Survival.FieldMode());
        Assert.Equal(kind, Of(code).Class);
        Assert.Equal(full ? PickupVerdict.Leave : PickupVerdict.Take,
            policy.Decide(Of(code) with { Location = ItemLocation.Ground }, new PickupContext(character, new Inventory { Items = items }, null)).Verdict);
        var carried = Of(code) with { Location = ItemLocation.Inventory };
        Assert.Equal(full, new SellPolicy(Data, Gear()) { Items = () => items }.IsToSell(carried, character, []));
        Assert.False(new SellPolicy(Data, Gear()).IsToSell(carried, character, []));
    }

    // (The bot started anew with the mercenary dead planned nothing for them, and the trip for their Smoke's armour was not made; run4341 12:09:29, 28 December 2026.)
    [GoldenFact]
    public void A_dead_mercenary_still_wants_their_runeword_after_a_restart()
    {
        var (_, sockets, game) = Planner(InsightRunes);
        game.Player = Character(CharacterClass.Sorceress, level: 59, strength: 30) with { Name = "Ysmira" };
        var gear = new GearEvaluator(Data, c => c == CharacterClass.Sorceress ? [(SkillId.FireBall, 20), (SkillId.FireBolt, 20)] : null);
        RunewordPlanner Started() => new(game.Reader, Data, gear, sockets, () => game.Player!, new EverLater());
        game.Monsters = [Guard];
        Assert.Equal(true, Started().BestFor(Base("vou", 4))?.ForMercenary);
        game.Monsters = [];
        // (What they wear not read: nothing is known of what it would be better than. The save tells who they are: a guard of Nightmare's Lut Gholein.)
        game.Save = Saves.Of("Ysmira", new SavedMercenary(11, 25_000_000, IsDead: true));
        Assert.NotEqual(true, Started().BestFor(Base("vou", 4))?.ForMercenary);
        game.Inventory = new Inventory { Items = [.. InsightRunes, Base("cap", 0) with { Id = new UnitId(41), Location = ItemLocation.Mercenary }] };
        Assert.Equal(true, Started().BestFor(Base("vou", 4))?.ForMercenary);
        // Another character's save says nothing of them.
        game.Save = Saves.Of("Another", new SavedMercenary(11, 25_000_000, IsDead: true));
        Assert.NotEqual(true, Started().BestFor(Base("vou", 4))?.ForMercenary);
    }

    [GoldenFact]
    public void A_runeword_made_waits_for_a_dead_mercenary_until_they_wear_as_good()
    {
        var (planner, _, game) = Planner(InsightRunes);
        game.Player = Character(CharacterClass.Sorceress, level: 59, strength: 30);
        game.Monsters = [Guard];
        Assert.False(planner.RunewordWaitsForMercenary());
        game.Monsters = [];
        var insight = Base("vou", 4) with { Id = new UnitId(42), Location = ItemLocation.Stash, IsRuneword = true };
        game.Inventory = new Inventory { Items = [insight] };
        Assert.True(planner.RunewordWaitsForMercenary());
        game.Inventory = new Inventory { Items = [insight with { IsRuneword = false }] };
        Assert.False(planner.RunewordWaitsForMercenary());
        game.Inventory = new Inventory { Items = [insight with { Location = ItemLocation.Mercenary }] };
        Assert.False(planner.RunewordWaitsForMercenary());
    }

    // (A Rogue until Act 2 is reached, a guard planned: the runes wait for the guard's polearm, run4075 08:51:42, 25 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.Guard, false)]
    [InlineData(MonsterId.Rogue2, true)]
    public void No_runeword_is_made_for_a_mercenary_who_only_stands_in(MonsterId planned, bool made)
    {
        var (_, store, game) = Planner(InsightRunes);
        game.Player = Character(CharacterClass.Sorceress, level: 59, strength: 30);
        game.Monsters = [Guard with { Class = MonsterId.Rogue2 }];
        var gear = new GearEvaluator(Data, c => c == CharacterClass.Sorceress ? [(SkillId.FireBall, 20), (SkillId.FireBolt, 20)] : null);
        var planner = new RunewordPlanner(game.Reader, Data, gear, store, () => game.Player!, new EverLater()) { PlannedMercenary = () => planned };
        Assert.Equal(made, planner.BestFor(Base("sbb", 4)) is { ForMercenary: true });
    }

    // (Osmund's in Hell, 38,880 gold a life and dead within minutes, 31 December 2026.)
    [GoldenTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void No_runes_are_hunted_for_a_mercenary_who_stays_dead(bool staysDead)
    {
        var (_, store, game) = Planner([.. InsightRunes.Where(r => r.Class != ItemId.SolRune)]);
        game.Player = Character(CharacterClass.Sorceress, level: 59, strength: 30);
        game.Monsters = [Guard];
        var gear = new GearEvaluator(Data, c => c == CharacterClass.Sorceress ? [(SkillId.FireBall, 20), (SkillId.FireBolt, 20)] : null);
        var planner = new RunewordPlanner(game.Reader, Data, gear, store, () => game.Player!, new EverLater()) { MercenaryStaysDead = () => staysDead };
        Assert.Equal(!staysDead, planner.CountessTarget(Difficulty.Hell, 30) is { Plan.ForMercenary: true });
    }

    [GoldenFact]
    public void Their_Insight_goes_in_the_first_polearm_with_four_sockets_and_in_another_only_when_clearly_better()
    {
        var (planner, _, game) = Planner(InsightRunes);
        game.Player = Character(CharacterClass.Sorceress, level: 59, strength: 30);
        game.Monsters = [Guard];
        // (The best kind wanted is another; a Voulge at hand is taken for all that.)
        Assert.NotEqual(ItemId.Voulge, planner.Wanted().First(p => p.Runeword.Name == "Insight").Base.Class);
        var plan = planner.BestFor(Base("vou", 4));
        Assert.Equal(("Insight", true), (plan?.Runeword.Name, plan?.ForMercenary));
        // A staff takes Insight, but they do not; a spear they do, but it takes none.
        Assert.DoesNotContain(new[] { planner.BestFor(Base("cst", 4)), planner.BestFor(Base("bst", 4)), planner.BestFor(Base("spr", 4)) }, p => p is { ForMercenary: true, Runeword.Name: "Insight" });
        // With one in hand, the same again is nothing.
        var worn = planner.Made(plan!.Runeword, Base("vou", 4)) with { Id = new UnitId(31), Location = ItemLocation.Mercenary };
        game.Inventory = new Inventory { Items = [.. InsightRunes, worn] };
        Assert.Null(planner.BestFor(Base("vou", 4)));
    }

    [GoldenFact]
    public void A_runeword_asks_for_its_runes_level_too()
    {
        // (Spirit: Tal Thul Ort Amn; the Crystal Sword is level 0, its Amn 25.)
        Item[] spirit = [Owned(ItemId.TalRune), Owned(ItemId.ThulRune), Owned(ItemId.OrtRune), Owned(ItemId.AmnRune)];
        var (planner, _, game) = Planner(spirit);
        var sword = Base("crs", 4);
        Assert.Equal("Spirit", planner.BestFor(sword)?.Runeword.Name);
        game.Player = Character(CharacterClass.Sorceress, level: 20, strength: 100);
        Assert.Null(planner.BestFor(sword));
        Assert.Equal(27, Data.RunewordCatalog.RequiredLevel(Data.Runewords.First(r => r.Name == "Insight"), Base("vou", 4)));
    }

    [GoldenFact]
    public void Without_the_runes_nothing_is_planned()
    {
        var (planner, _, _) = Planner([Owned(ItemId.TirRune)]);
        Assert.Null(planner.BestFor(Base("sst", 2)));
        Assert.False(planner.IsWorthyBase(Base("sst", 2)));
    }

    // ---- MercenaryService ----

    [Theory]
    [InlineData(CharacterClass.Sorceress, MercenaryKind.Act2Defensive)]
    [InlineData(CharacterClass.Necromancer, MercenaryKind.Act2Defensive)]
    [InlineData(CharacterClass.Paladin, MercenaryKind.Act2Offensive)]
    [InlineData(CharacterClass.Amazon, MercenaryKind.Act2Offensive)]
    public void A_caster_takes_the_defensive_guard_and_the_others_the_offensive_one(CharacterClass characterClass, MercenaryKind kind) =>
        Assert.All(new[] { Difficulty.Normal, Difficulty.Nightmare, Difficulty.Hell },
            difficulty => Assert.Equal(kind, D2Dotnet.Automation.Characters.CharacterProfileProvider.Default.For(characterClass).Mercenary.For(difficulty)));

    [Fact]
    public void The_mercenary_s_kind_is_read_from_their_own_skills()
    {
        static Dictionary<SkillId, SkillPoints> With(params SkillId[] skills) => skills.ToDictionary(s => s, _ => default(SkillPoints)!);
        Assert.True(MercenaryService.IsKind(With(SkillId.Jab, SkillId.BlessedAim), MercenaryKind.Act2Offensive, Difficulty.Normal));
        Assert.False(MercenaryService.IsKind(With(SkillId.Jab, SkillId.Defiance), MercenaryKind.Act2Offensive, Difficulty.Normal));
        Assert.True(MercenaryService.IsKind(With(SkillId.Jab, SkillId.Defiance), MercenaryKind.Act2Defensive, Difficulty.Normal));
        // Hell's guards have Nightmare's auras for hire too: one brought along from there is kept.
        Assert.True(MercenaryService.IsKind(With(SkillId.Jab, SkillId.HolyFreeze), MercenaryKind.Act2Defensive, Difficulty.Hell));
        Assert.True(MercenaryService.IsKind(With(SkillId.Jab, SkillId.Might), MercenaryKind.Act2Offensive, Difficulty.Hell));
        Assert.False(MercenaryService.IsKind(With(SkillId.Jab, SkillId.Defiance), MercenaryKind.Act2Defensive, Difficulty.Hell));
        Assert.True(MercenaryService.IsKind(With(SkillId.Jab, SkillId.HolyFreeze), MercenaryKind.Act2Defensive, Difficulty.Nightmare));
        Assert.True(MercenaryService.IsKind(With(SkillId.Jab, SkillId.Might), MercenaryKind.Act2Offensive, Difficulty.Nightmare));
        Assert.True(MercenaryService.IsKind(With(SkillId.InnerSight, SkillId.FireArrow), MercenaryKind.Act1Fire, Difficulty.Normal));
        Assert.False(MercenaryService.IsKind(With(SkillId.InnerSight, SkillId.ColdArrow), MercenaryKind.Act1Fire, Difficulty.Normal));
        // Nothing read of them yet: not told.
        Assert.Null(MercenaryService.IsKind(With(), MercenaryKind.Act2Offensive, Difficulty.Normal));
    }

    [Theory]
    [InlineData(35, 9_180)]
    [InlineData(36, 9_720)]
    [InlineData(38, 10_830)]
    [InlineData(55, 22_680)]
    [InlineData(90, 50_000)]
    public void The_resurrection_costs_at_most_the_game_s_price_at_their_level(int level, int gold) =>
        Assert.Equal(gold, MercenaryService.ResurrectionCostAtMost(level));

    [GoldenTheory]
    [InlineData(35, 9_180)]
    [InlineData(55, 22_680)]
    [InlineData(88, 50_000)]
    public void The_resurrection_price_is_read_from_the_game_s_hireling_table(int level, int gold) =>
        Assert.Equal(gold, new D2Dotnet.Data.Hirelings(D2Dotnet.Automation.Tests.Golden.GoldenGame.Install!.Data).ResurrectionCostAtMost(level));

    // (An Act 2 mercenary is 350 gold in Normal, not the 10,000 a swap once waited for: run3853, 22 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.Guard, 9, Difficulty.Normal, 350)]
    [InlineData(MonsterId.Guard, 15, Difficulty.Normal, 665)] // (612 paid, run3858 17:12:26: at most, never under it)
    [InlineData(MonsterId.Guard, 5, Difficulty.Normal, 350)] // (below the first row's level: the first row)
    [InlineData(MonsterId.Guard, 45, Difficulty.Nightmare, 10_270)]
    [InlineData(MonsterId.Rogue2, 3, Difficulty.Normal, 150)] // (the dearer of the two)
    public void A_hire_s_most_is_read_from_the_game_s_hireling_table(MonsterId kind, int level, Difficulty difficulty, int gold) =>
        Assert.Equal(gold, new D2Dotnet.Data.Hirelings(D2Dotnet.Automation.Tests.Golden.GoldenGame.Install!.Data).HirePriceAtMost(kind, level, difficulty));

    [Fact]
    public void The_routine_s_state_is_the_mercenary_s()
    {
        MercenaryState state = new D2Dotnet.Automation.Activities.TownVisitState();
        Assert.Null(state.RightMercenaryKind);
        Assert.Null(state.MercenaryDead);
        Assert.True(typeof(IGameLifecycleHandler).IsAssignableFrom(typeof(MercenaryService)));
    }

    // ---- BaseHunter ----

    [Theory]
    [InlineData(10_000, 3_500)]
    [InlineData(29_000, 10_150)]
    [InlineData(100_000, 25_000)]
    [InlineData(1_000_000, 25_000)]
    public void A_look_over_the_shops_spends_35_percent_of_their_gold_at_most_25000(int gold, int budget)
    {
        Assert.Equal(budget, BaseHunter.ShopBudget(gold));
    }

    [Fact]
    public void The_gear_vendors_are_the_town_s_and_out_of_town_the_smith_and_the_potion_seller()
    {
        Assert.Equal([MonsterId.Fara, MonsterId.Drognan, MonsterId.Elzix], BaseHunter.GearVendorsIn(AreaId.LutGholein));
        Assert.Equal([MonsterId.Charsi, MonsterId.Akara], BaseHunter.GearVendorsIn(AreaId.RogueEncampment));
        Assert.Equal([MonsterId.Larzuk, MonsterId.Akara], BaseHunter.GearVendorsIn(AreaId.BloodMoor));
    }

    // ---- The seams ----

    [Fact]
    public void The_seams_the_mercenary_and_the_base_hunt_borrowed_through_are_gone()
    {
        // (Stage 39: ILegacyItems; stage 69, step 14: ILegacyMercenary and ILegacyTownServices.)
        var library = typeof(RunewordPlanner).Assembly;
        Assert.Null(library.GetType("D2Dotnet.Automation.Migration.ILegacyItems"));
        Assert.Null(library.GetType("D2Dotnet.Automation.Migration.ILegacyMercenary"));
        Assert.Null(library.GetType("D2Dotnet.Automation.Migration.ILegacyTownServices"));
    }

    // ---- Fixture ----

    private static GearEvaluator Gear() => new(Data, _ => null);

    private static Item Plain(ItemId id) => new() { Id = new UnitId(10), Class = id, Quality = ItemQuality.Normal, IsIdentified = true };

    private static Item Carried(ItemId id) => Plain(id) with { Info = Data.Items.Find(id), Location = ItemLocation.Inventory };

    private static Item Of(string code)
    {
        var info = Data.FindItem(code) ?? throw new InvalidOperationException($"No item {code}.");
        return new Item
        {
            Id = new UnitId(20), Class = info.Id, Info = info, Quality = ItemQuality.Normal, IsIdentified = true,
            Stats = new StatList([new Stat(StatId.Defense, info.MaxDefense)]),
        };
    }

    private static Item Base(string code, int sockets) => Of(code) with
    {
        Id = new UnitId(30), IsSocketed = true, Location = ItemLocation.Inventory,
        Stats = new StatList([new Stat(StatId.NumSockets, sockets), new Stat(StatId.Defense, Data.FindItem(code)!.MaxDefense)]),
    };

    private static readonly Item[] InsightRunes = [Owned(ItemId.RalRune), Owned(ItemId.TirRune), Owned(ItemId.TalRune), Owned(ItemId.SolRune)];

    private static readonly Monster Guard = new()
    {
        Id = new UnitId(9), Class = MonsterId.Guard,
        Stats = new StatList([new Stat(StatId.Life, 100), new Stat(StatId.Level, 40), new Stat(StatId.Strength, 150), new Stat(StatId.Dexterity, 120)]),
    };

    private static Item Owned(ItemId rune) =>
        new() { Id = new UnitId(100 + (uint)rune), Class = rune, Info = Data.Items.Find(rune), Quality = ItemQuality.Normal, Location = ItemLocation.Stash };

    private static MainPlayer Character(CharacterClass characterClass, int level, int strength) => new()
    {
        Class = characterClass, IsMainPlayer = true, Name = "Ayla",
        BaseStats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, strength), new Stat(StatId.Dexterity, 100)]),
    };

    private static (RunewordPlanner Planner, KnownSockets Store, ItemsGame Game) Planner(IReadOnlyList<Item> owned)
    {
        var game = new ItemsGame { Player = Character(CharacterClass.Sorceress, level: 30, strength: 100), Inventory = new Inventory { Items = owned } };
        var store = new KnownSockets();
        var gear = new GearEvaluator(Data, c => c == CharacterClass.Sorceress ? [(SkillId.FireBall, 20), (SkillId.FireBolt, 20)] : null);
        return (new RunewordPlanner(game.Reader, Data, gear, store, () => game.Player!, new EverLater()), store, game);
    }
}
