using System.Collections.Frozen;
using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Microsoft.Extensions.Time.Testing;

namespace D2Dotnet.Automation.Tests.Characters;

/// <summary>
/// Stage 47 of the architecture's migration: <see cref="Profiles.Javazon"/>, the Amazon's build. Its decisions: ranged, Poison
/// Javelin and Fire Arrow, then Exploding Arrow from its first point, then Lightning Fury after the respec at 38 in
/// Nightmare; the weapon each attack is cast with (a bow and its quiver, javelins and their throws); the Lower Resist wand
/// rule (wanted from Nightmare and 30 on the weapon swap, bought, worn, kept, cast at a monster their element does not hurt
/// and counted in its resistance); the points and stats level by level. The live run is the stage's deferred check.
/// </summary>
public sealed class JavazonProfileTests
{
    private static CharacterProfile Zon => Profiles.Javazon;

    private static GameDatabase Data => GoldenGame.Install!.Data;

    private static MainPlayer Character(int level = 10, params (SkillId Skill, int Points)[] skills) => new()
    {
        Class = CharacterClass.Amazon,
        IsMainPlayer = true,
        Name = "Ayla",
        Area = AreaId.BloodMoor,
        Stats = new StatList([new Stat(StatId.Level, level)]),
        BaseStats = new StatList([new Stat(StatId.Level, level)]),
        Skills = skills.ToFrozenDictionary(s => s.Skill, s => new SkillPoints((ushort)s.Points, 0, 0)),
    };

    // ---- The profile ----

    [Fact]
    public void The_amazon_plays_the_javazon_proven_live()
    {
        Assert.Same(Zon, Profiles.Builtin[CharacterClass.Amazon]);
        Assert.Same(Zon, CharacterProfileProvider.Default.For(CharacterClass.Amazon));
        Assert.Equal(("Javazon", CharacterClass.Amazon), (Zon.Build, Zon.Class));
        Assert.False(Zon.Preview);
        Assert.Empty(Zon.Auras);
        Assert.Empty(Zon.Summons);
        Assert.Empty(Zon.Buffs);
        Assert.Null(Zon.CorpseFollowUp);
        Assert.True(NewBuilds.Has(CharacterClass.Amazon));
    }

    [Fact]
    public void The_character_fights_from_afar_with_javelins_and_arrows_then_exploding_arrow_then_lightning_fury()
    {
        Assert.Equal(CombatKind.Ranged, Zon.Style.Kind);
        Assert.True(Zon.Style.MeleeIsFallback);
        Assert.Equal([SkillId.PoisonJavelin, SkillId.FireArrow, SkillId.MagicArrow], Zon.Skills.Attacks);
        // Before Exploding Arrow: the base table.
        Assert.Same(Zon, Zon.AsPlayed(Character(8, (SkillId.FireArrow, 4), (SkillId.PoisonJavelin, 2))));
        // From its first point: Exploding Arrow, Fire Arrow and Magic Arrow.
        var arrows = Zon.AsPlayed(Character(12, (SkillId.FireArrow, 4), (SkillId.ExplodingArrow, 1)));
        Assert.Equal([SkillId.ExplodingArrow, SkillId.FireArrow, SkillId.MagicArrow], arrows.Skills.Attacks);
        Assert.Equal(CombatKind.Ranged, arrows.Style.Kind);
        // After the respec: Lightning Fury (the last phase the character has points in).
        var fury = Zon.AsPlayed(Character(38, (SkillId.LightningFury, 9), (SkillId.ChargedStrike, 18)));
        Assert.Equal([SkillId.LightningFury], fury.Skills.Attacks);
        Assert.Equal([SkillId.ChargedStrike], fury.Skills.Strikes);
        // The ranged tactics are theirs.
        Assert.True(new ForCombatKinds(new NoTactic(), CharacterProfileProvider.Default, ForCombatKinds.RangedKinds).AppliesTo(Zon));
    }

    [Fact]
    public void Every_skill_the_character_casts_is_bound_the_attacks_of_every_phase_and_lower_resist()
    {
        Assert.Equal(
            [SkillId.TomeOfTownPortal, SkillId.PoisonJavelin, SkillId.FireArrow, SkillId.MagicArrow, SkillId.ExplodingArrow, SkillId.LightningFury, SkillId.ChargedStrike, SkillId.LowerResist],
            SkillTableAttack.SkillsToBind(Zon, []));
    }

    [Fact]
    public void The_character_takes_the_act_2_might_mercenary_drinks_mana_and_leaves_what_the_wand_cannot_break_to_them()
    {
        Assert.True(Zon.UsesMana);
        Assert.Equal([PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Mana], Zon.Belt.Columns());
        foreach (var difficulty in Enum.GetValues<Difficulty>())
            Assert.Equal(MercenaryKind.Act2Offensive, Zon.Mercenary.For(difficulty));
        Assert.Equal(AreaId.LutGholein, Zon.Mercenary.HireIn);
        Assert.Equal((null, true, (SkillId?)null), (Zon.Immunity.Secondary, Zon.Immunity.Mercenary, Zon.Immunity.AtCorpse));
        Assert.Equal([SkillId.LowerResist], Zon.Immunity.Curses);
        Assert.Empty(Zon.MobilityManaReserve);
        // Today's gear numbers for an Amazon, kept.
        var old = Profiles.Generic(CharacterClass.Amazon);
        Assert.Equal((old.LifePerVitality, old.ManaPerEnergy), (Zon.LifePerVitality, Zon.ManaPerEnergy));
    }

    // ---- The respec ----

    [Fact]
    public void The_respec_is_asked_from_38_in_nightmare_only()
    {
        var respec = Zon.Plan!.Respec!;
        Assert.Equal(QuestId.Act1DenOfEvil, respec.Reward);
        Assert.False(respec.Holds(Character(37), Difficulty.Nightmare));
        Assert.True(respec.Holds(Character(38), Difficulty.Nightmare));
        Assert.False(respec.Holds(Character(40), Difficulty.Normal));
        Assert.False(respec.Holds(Character(70), Difficulty.Hell));
        var plan = Zon.Plan!;
        Assert.Same(plan, plan.Current(Difficulty.Nightmare, _ => false));
        Assert.Same(plan.AfterRespec, plan.Current(Difficulty.Nightmare, d => d == Difficulty.Nightmare));
        Assert.Same(plan.AfterRespec, plan.Current(Difficulty.Hell, _ => false));
    }

    // ---- The Lower Resist wand ----

    private static Item Weapon(ItemId id, ItemLocation location = ItemLocation.Inventory, int x = 0, int? quantity = null, (SkillId Skill, int Level, int Charges)? charges = null)
    {
        var stats = new List<Stat>();
        if (quantity is { } q)
            stats.Add(new Stat(StatId.Quantity, q));
        if (charges is { } c)
            stats.Add(new Stat(StatId.ItemChargedSkill, c.Charges | (c.Charges << 8), (ushort)(((int)c.Skill << 6) | c.Level)));
        return new Item
        {
            Id = new UnitId(10 + (uint)id + (uint)x),
            Class = id,
            Info = Data.Items.Find(id),
            Quality = ItemQuality.Magic,
            IsIdentified = true,
            Location = location,
            Position = new Point(x, 0),
            Stats = new StatList(stats),
        };
    }

    [Fact]
    public void The_wand_is_wanted_from_nightmare_and_30_while_the_character_has_no_lower_resist_of_their_own()
    {
        Assert.Empty(SwapCurses.Wanted(Zon, Character(29), Difficulty.Nightmare));
        Assert.Empty(SwapCurses.Wanted(Zon, Character(35), Difficulty.Normal));
        Assert.Equal([SkillId.LowerResist], SwapCurses.Wanted(Zon, Character(30), Difficulty.Nightmare));
        Assert.Equal([SkillId.LowerResist], SwapCurses.Wanted(Zon, Character(60), Difficulty.Hell));
        // The wand's charges in their skills (the swap worn) are not theirs: still wanted.
        var charged = Character(30) with { Skills = new Dictionary<SkillId, SkillPoints> { [SkillId.LowerResist] = new(3, 0, 12) }.ToFrozenDictionary() };
        Assert.Equal([SkillId.LowerResist], SwapCurses.Wanted(Zon, charged, Difficulty.Nightmare));
        // A build that casts its curse itself wants none (the Bone Necromancer's Amplify Damage).
        Assert.Empty(SwapCurses.Wanted(Profiles.BoneNecro, Character(30) with { Class = CharacterClass.Necromancer, Skills = new Dictionary<SkillId, SkillPoints> { [SkillId.AmplifyDamage] = new(1, 0, 0) }.ToFrozenDictionary() }, Difficulty.Nightmare));
    }

    [GoldenFact]
    public void The_wand_with_the_most_charges_is_bought_worn_on_the_swap_and_kept()
    {
        var few = Weapon(ItemId.Wand, charges: (SkillId.LowerResist, 2, 4));
        var most = Weapon(ItemId.YewWand, charges: (SkillId.LowerResist, 1, 30));
        var other = Weapon(ItemId.Wand, x: 1, charges: (SkillId.Teeth, 3, 40));
        Assert.Same(most, SwapCurses.ToBuy(Data, [few, most, other], SkillId.LowerResist, _ => true));
        Assert.Null(SwapCurses.ToBuy(Data, [few, other], SkillId.LowerResist, _ => true));
        Assert.Null(SwapCurses.ToBuy(Data, [most], SkillId.LowerResist, _ => false));
        Assert.Equal((1, 30), WeaponSkills.ChargesOf(most, SkillId.LowerResist));
        Assert.Null(WeaponSkills.ChargesOf(other, SkillId.LowerResist));

        // Carried: put on the swap; already on the swap: nothing to wear.
        Assert.Same(most, SwapCurses.ToWear(Data, [few, most], SkillId.LowerResist, _ => true));
        var stashed = most with { Location = ItemLocation.SharedStash };
        Assert.Same(stashed, SwapCurses.ToWear(Data, [stashed], SkillId.LowerResist, _ => true));
        var onSwap = most with { Location = ItemLocation.Equipped, Position = new Point(WeaponSkills.SwapWeaponHand, 0) };
        Assert.True(WeaponSkills.IsOnSwap(onSwap));
        Assert.Null(SwapCurses.ToWear(Data, [few, onSwap], SkillId.LowerResist, _ => true));
        Assert.True(SwapCurses.Holds([onSwap], SkillId.LowerResist));
        Assert.True(WeaponSwapCast.OnSwap([onSwap], SkillId.LowerResist));
        Assert.False(WeaponSwapCast.OnSwap([most], SkillId.LowerResist));

        // Kept from the sale while the character has no Lower Resist of their own.
        Assert.True(SwapCurses.Keeps(Zon, Character(20), most));
        Assert.False(SwapCurses.Keeps(Zon, Character(20), other));
        Assert.False(SwapCurses.Keeps(Profiles.WarCryBarb, Character(20), most));
        // (The Sorceress too since 2026-12-16: a Lower Resist wand is their first answer to a fire immune.)
        Assert.True(SwapCurses.Keeps(Profiles.FireSorceress, Character(20), most));
    }

    // (magicsuffix.txt: "of Lower Resistance", level 36, 30 for a Necromancer.)
    [GoldenFact]
    public void A_wand_of_lower_resistance_asks_a_necromancer_for_30_and_anyone_else_for_36()
    {
        var gear = new GearEvaluator(Data, _ => null);
        var suffix = Enumerable.Range(1, 2000).First(n => Data.ItemNames.RequiredLevel(Wand(n)) == 36 && Data.ItemNames.RequiredLevel(Wand(n), CharacterClass.Necromancer) == 30);
        Assert.False(gear.CanWear(Character(35) with { Class = CharacterClass.Sorceress }, Wand(suffix)));
        Assert.True(gear.CanWear(Character(36) with { Class = CharacterClass.Sorceress }, Wand(suffix)));
        Assert.True(gear.CanWear(Character(30) with { Class = CharacterClass.Necromancer }, Wand(suffix)));

        static Item Wand(int suffix) => Weapon(ItemId.YewWand, charges: (SkillId.LowerResist, 1, 67)) with
        {
            Quality = ItemQuality.Magic, IsIdentified = true, Affixes = new ItemAffixes(0, 0, 0, suffix),
        };
    }

    [Fact]
    public void Lower_resist_takes_31_to_70_off_and_a_fifth_of_it_off_an_immune()
    {
        Assert.Equal(31, CurseMarks.LowerResistReduction(1));
        Assert.Equal(37, CurseMarks.LowerResistReduction(2));
        Assert.Equal(41, CurseMarks.LowerResistReduction(3));
        Assert.Equal(70, CurseMarks.LowerResistReduction(200));
        Assert.Equal(9, CurseMarks.Cursed(40, 1));
        // An immune keeps most of it: 100 less a fifth of 31.
        Assert.Equal(94, CurseMarks.Cursed(100, 1));
    }

    [Fact]
    public void A_curse_cast_counts_for_15_seconds_on_that_monster_only()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero));
        var marks = new CurseMarks(time);
        marks.Note(new UnitId(5), SkillId.LowerResist, 3);
        Assert.Equal(3, marks.LowerResistOn(new UnitId(5)));
        Assert.Null(marks.LowerResistOn(new UnitId(6)));
        time.Advance(TimeSpan.FromSeconds(16));
        Assert.Null(marks.LowerResistOn(new UnitId(5)));
        // Another curse is no Lower Resist.
        marks.Note(new UnitId(7), SkillId.AmplifyDamage, 1);
        Assert.Null(marks.LowerResistOn(new UnitId(7)));
    }

    // ---- The weapons ----

    private static Item InHand(Item item, int hand = WeaponSkills.WeaponHand) => item with { Location = ItemLocation.Equipped, Position = new Point(hand, 0) };

    [GoldenFact]
    public void Arrows_need_a_bow_and_a_quiver_with_arrows_javelins_need_throws_and_a_curse_needs_no_weapon()
    {
        var bow = InHand(Weapon(ItemId.ShortBow));
        var quiver = InHand(Weapon(ItemId.Arrows, quantity: 250), WeaponSkills.OtherHand);
        var javelins = InHand(Weapon(ItemId.Javelin, quantity: 40));
        Assert.Contains("miss", WeaponSkills.WeaponsFor(Data, SkillId.ExplodingArrow));
        Assert.Contains("jave", WeaponSkills.WeaponsFor(Data, SkillId.LightningFury));
        Assert.Empty(WeaponSkills.WeaponsFor(Data, SkillId.LowerResist));

        Assert.True(WeaponSkills.CanCast(Data, SkillId.ExplodingArrow, [bow, quiver]));
        Assert.False(WeaponSkills.CanCast(Data, SkillId.ExplodingArrow, [bow]));
        Assert.False(WeaponSkills.CanCast(Data, SkillId.ExplodingArrow, [bow, quiver with { Stats = new StatList([new Stat(StatId.Quantity, 0)]) }]));
        Assert.False(WeaponSkills.CanCast(Data, SkillId.ExplodingArrow, [javelins]));
        Assert.True(WeaponSkills.CanCast(Data, SkillId.PoisonJavelin, [javelins]));
        Assert.True(WeaponSkills.CanCast(Data, SkillId.LightningFury, [javelins]));
        Assert.False(WeaponSkills.CanCast(Data, SkillId.LightningFury, [javelins with { Stats = new StatList([new Stat(StatId.Quantity, 0)]) }]));
        Assert.False(WeaponSkills.CanCast(Data, SkillId.PoisonJavelin, [bow, quiver]));
        Assert.True(WeaponSkills.CanCast(Data, SkillId.LowerResist, []));
        // A wand on the swap is not in their hands.
        Assert.False(WeaponSkills.CanCast(Data, SkillId.PoisonJavelin, [InHand(Weapon(ItemId.Javelin, quantity: 40), WeaponSkills.SwapWeaponHand)]));

        // The javelins' throws, which the repair fills: their share left counts as durability.
        Assert.Equal(1, WeaponSkills.ThrowsLeft(Data, [bow, quiver]));
        Assert.True(WeaponSkills.ThrowsLeft(Data, [javelins with { Stats = new StatList([new Stat(StatId.Quantity, 5)]) }]) < 0.5);
    }

    [GoldenFact]
    public void A_bow_s_arrows_are_bought_at_the_smith_and_a_fuller_quiver_put_on()
    {
        var bow = InHand(Weapon(ItemId.ShortBow));
        Assert.Equal("bowq", WeaponSkills.AmmunitionOf(Data, bow));
        Assert.Equal("xboq", WeaponSkills.AmmunitionOf(Data, InHand(Weapon(ItemId.LightCrossbow))));
        Assert.Null(WeaponSkills.AmmunitionOf(Data, InHand(Weapon(ItemId.Javelin))));

        // None worn nor carried: arrows bought (bolts for a crossbow), none for javelins.
        Assert.Equal(ItemId.Arrows, WeaponSkills.AmmunitionToBuy(Data, [bow]));
        Assert.Equal(ItemId.Bolts, WeaponSkills.AmmunitionToBuy(Data, [InHand(Weapon(ItemId.LightCrossbow))]));
        Assert.Null(WeaponSkills.AmmunitionToBuy(Data, [InHand(Weapon(ItemId.Javelin, quantity: 40))]));
        var worn = InHand(Weapon(ItemId.Arrows, quantity: 20), WeaponSkills.OtherHand);
        var spare = Weapon(ItemId.Arrows, x: 3, quantity: 350);
        Assert.Equal(ItemId.Arrows, WeaponSkills.AmmunitionToBuy(Data, [bow, worn]));
        Assert.Null(WeaponSkills.AmmunitionToBuy(Data, [bow, worn, spare]));

        // A low quiver gives way to the fuller spare; a full one stays.
        Assert.Same(spare, WeaponSkills.AmmunitionToWear(Data, [bow, worn, spare]));
        Assert.Same(spare, WeaponSkills.AmmunitionToWear(Data, [bow, spare]));
        Assert.Null(WeaponSkills.AmmunitionToWear(Data, [bow, worn with { Stats = new StatList([new Stat(StatId.Quantity, 300)]) }, spare]));
        // The spare is kept from the sale while the character has a bow; not with javelins.
        Assert.True(WeaponSkills.Keeps(Data, [bow, spare], spare));
        Assert.False(WeaponSkills.Keeps(Data, [InHand(Weapon(ItemId.Javelin, quantity: 40)), spare], spare));
    }

    [GoldenFact]
    public void The_weapon_the_character_wants_is_the_one_their_first_attack_with_points_is_cast_with()
    {
        var gear = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default);
        Assert.Contains("miss", gear.WeaponsWanted(Character(3, (SkillId.FireArrow, 3))));
        // (A point on the way to Poison Javelin is no attack yet: Fire Arrow's bow still, SkillTable.Played, b35e6272.)
        Assert.Contains("miss", gear.WeaponsWanted(Character(6, (SkillId.FireArrow, 4), (SkillId.PoisonJavelin, 1))));
        Assert.Contains("jave", gear.WeaponsWanted(Character(9, (SkillId.FireArrow, 4), (SkillId.PoisonJavelin, 4))));
        Assert.Contains("miss", gear.WeaponsWanted(Character(12, (SkillId.PoisonJavelin, 5), (SkillId.ExplodingArrow, 1))));
        Assert.Contains("jave", gear.WeaponsWanted(Character(38, (SkillId.LightningFury, 9))));
        // A build whose attacks name no weapon wants none.
        Assert.Empty(gear.WeaponsWanted(Character(10) with { Class = CharacterClass.Sorceress, Skills = new Dictionary<SkillId, SkillPoints> { [SkillId.FireBolt] = new(5, 0, 0) }.ToFrozenDictionary() }));
    }

    // (A trip to Normal was made with a Short Spear in hand: what is worn did not count as owned, run4172 13:46:56, 26 December 2026.)
    [GoldenFact]
    public void Javelins_in_hand_in_the_bag_or_the_stash_are_the_weapon_wanted_and_a_sword_is_not()
    {
        var gear = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default);
        var character = Character(38, (SkillId.LightningFury, 9)) with { BaseStats = new StatList([new Stat(StatId.Strength, 102), new Stat(StatId.Dexterity, 110)]) };
        Assert.True(gear.HasWantedWeapon(character, [InHand(Weapon(ItemId.ShortSpear, quantity: 35))]));
        Assert.True(gear.HasWantedWeapon(character, [Weapon(ItemId.Javelin, quantity: 40)]));
        Assert.True(gear.HasWantedWeapon(character, [Weapon(ItemId.Javelin, ItemLocation.SharedStash, quantity: 40)]));
        Assert.False(gear.HasWantedWeapon(character, [InHand(Weapon(ItemId.ShortSword)), Weapon(ItemId.Javelin, ItemLocation.Vendor, quantity: 40)]));
        // (A Pilum they are too weak for is no weapon of theirs; a Sorceress's spells ask none.)
        Assert.False(gear.HasWantedWeapon(character with { BaseStats = new StatList([new Stat(StatId.Dexterity, 20)]) }, [Weapon(ItemId.Pilum, quantity: 40)]));
        Assert.True(gear.HasWantedWeapon(character with { Class = CharacterClass.Sorceress, Skills = new Dictionary<SkillId, SkillPoints> { [SkillId.FireBolt] = new(5, 0, 0) }.ToFrozenDictionary() }, []));
    }

    // (Thrown to the last, the game keeps no quantity: it was read as one left, and nothing was thrown for two minutes; run4172 13:52:40, 26 December 2026.)
    [GoldenFact]
    public void Javelins_thrown_to_the_last_cast_nothing_and_give_way_to_the_spare_stack()
    {
        var spent = InHand(Weapon(ItemId.ShortSpear));
        Assert.Equal((0, 0.0), (WeaponSkills.Left(spent), WeaponSkills.ThrowsLeft(Data, [spent])));
        Assert.False(WeaponSkills.CanCast(Data, SkillId.LightningFury, [spent]));
        Item few = Weapon(ItemId.Javelin, x: 1, quantity: 10) with { IsIdentified = true }, many = Weapon(ItemId.Pilum, x: 2, quantity: 30) with { IsIdentified = true };
        var unknown = Weapon(ItemId.Javelin, x: 3, quantity: 90) with { IsIdentified = false };
        Assert.Same(many, WeaponSkills.SpareThrows(Data, [spent, few, many, unknown], _ => true, ["jave"]));
        Assert.Same(few, WeaponSkills.SpareThrows(Data, [spent, few, many], i => i.Class != ItemId.Pilum, ["jave"]));
        // Not a throwing axe for javelins, nor a stack with less left than the one in hand, nor anything for a sword.
        Assert.Null(WeaponSkills.SpareThrows(Data, [spent, Weapon(ItemId.ThrowingAxe, x: 1, quantity: 90) with { IsIdentified = true }], _ => true, ["jave"]));
        Assert.Null(WeaponSkills.SpareThrows(Data, [InHand(Weapon(ItemId.Javelin, quantity: 40)), few, many], _ => true, ["jave"]));
        Assert.Null(WeaponSkills.SpareThrows(Data, [InHand(Weapon(ItemId.ShortSword)), few], _ => true, ["jave"]));
        // A plain stack is gone from the hand with its last throw: the fullest of what their attack asks for.
        Assert.Same(many, WeaponSkills.SpareThrows(Data, [few, many, unknown], _ => true, ["jave"]));
        Assert.Null(WeaponSkills.SpareThrows(Data, [few, many], _ => true, ["bow"]));
        Assert.Equal((true, false), (WeaponSkills.Keeps(Data, [few, many], many), WeaponSkills.Keeps(Data, [few, many], few)));
        // (Two stacks near their end are not changed to and fro: 21 throws and 20, four times in 38 s, run4178 15:23:40.)
        Assert.Equal((true, true, false), (WeaponSkills.WorthTaking(few, spent), WeaponSkills.WorthTaking(few, null), WeaponSkills.WorthTaking(many, InHand(Weapon(ItemId.Javelin, quantity: 20)))));
        Assert.True(WeaponSkills.WorthTaking(many, InHand(Weapon(ItemId.Javelin, quantity: 15))));
        // The fullest spare is kept from the sale, the other is not.
        Assert.Equal((true, false), (WeaponSkills.Keeps(Data, [spent, few, many], many), WeaponSkills.Keeps(Data, [spent, few, many], few)));
    }

    // ---- The points, spent level by level ----

    /// <summary>
    /// A new Amazon's skill points, one a level, the Den of Evil's at 3, Radament's at 15, Izual's two at 21 and Nightmare's
    /// Den of Evil at 33, spent as the plan asks (a point the game refuses, a skill at the most their level allows, waits, as
    /// the panel's click does), then the reset at 38 and the plan after it. Read with the game's skill table.
    /// </summary>
    [GoldenFact]
    public void The_skill_points_go_as_the_guide_levels_them_with_arrows_then_javelins()
    {
        var bot = GoldenServices.At(GoldenMoments.All[0]);
        var data = bot.Get<GameDatabase>();
        var before = CharacterBuild.From(Zon.Plan!);
        var after = CharacterBuild.From(Zon.Plan!.AfterRespec!);
        var character = Character(1);
        var unspent = 0;
        var atLevel = new Dictionary<int, IReadOnlyDictionary<SkillId, SkillPoints>>();
        var left = new Dictionary<int, int>();
        for (var level = 2; level <= 40; level++)
        {
            character = character with { Stats = new StatList([new Stat(StatId.Level, level)]) };
            unspent += level switch { 3 or 15 or 33 => 2, 21 => 3, _ => 1 };
            if (level == 38)
            {
                // Akara's reset in Nightmare: every point back (37 levels, the two Dens of Evil, Radament's and Izual's two).
                character = character with { Skills = FrozenDictionary<SkillId, SkillPoints>.Empty };
                unspent = 42;
            }

            var build = level >= 38 ? after : before;
            while (unspent > 0 && bot.Points.NextSkill(build, character) is { } skill)
            {
                var points = character.Skills.TryGetValue(skill, out var p) ? p.Level : 0;
                // (The game takes a skill\'s points one a level from its required one: never a point it would refuse.)
                Assert.True(points < level - data.Skills.Find(skill)!.RequiredLevel + 1, $"At level {level} the spender chose a point the game refuses: {skill} at {points}.");
                character = character with { Skills = character.Skills.Append(new(skill, new SkillPoints((ushort)(points + 1), 0, 0))).GroupBy(s => s.Key).ToFrozenDictionary(g => g.Key, g => g.Last().Value) };
                unspent--;
            }

            atLevel[level] = character.Skills;
            left[level] = unspent;
        }

        int At(int level, SkillId skill) => atLevel[level].ContainsKey(skill) ? atLevel[level][skill].Level : 0;

        // Fire Arrow from 2 to 4 (the Den of Evil's point with it), Magic Arrow at 5, Poison Javelin from 6 to 10.
        Assert.Equal(1, At(2, SkillId.FireArrow));
        Assert.Equal(4, At(4, SkillId.FireArrow));
        Assert.Equal(1, At(5, SkillId.MagicArrow));
        Assert.Equal(1, At(6, SkillId.PoisonJavelin));
        Assert.Equal(5, At(10, SkillId.PoisonJavelin));
        Assert.Equal(1, At(11, SkillId.MultipleShot));
        // Exploding Arrow a point a level from 12 (as many as their level allows), to 20 at 31.
        Assert.Equal(1, At(12, SkillId.ExplodingArrow));
        Assert.Equal(9, At(20, SkillId.ExplodingArrow));
        Assert.Equal(20, At(31, SkillId.ExplodingArrow));
        // The quests' points Exploding Arrow could not take then go to Fire Arrow at 31, every point spent.
        Assert.Equal(7, At(31, SkillId.FireArrow));
        Assert.Equal(0, left[31]);
        Assert.Equal(14, At(37, SkillId.FireArrow));
        Assert.Equal(0, left[37]);

        // After the reset at 38: Lightning Fury at its most for 38 (9), Pierce 5, the three dodges, and the rest into Charged
        // Strike, with what each needs first: every point spent.
        Assert.Equal(9, At(38, SkillId.LightningFury));
        Assert.Equal(5, At(38, SkillId.Pierce));
        Assert.Equal((1, 1, 1), (At(38, SkillId.Dodge), At(38, SkillId.Avoid), At(38, SkillId.Evade)));
        Assert.Equal((1, 1, 1), (At(38, SkillId.PoisonJavelin), At(38, SkillId.LightningBolt), At(38, SkillId.PlagueJavelin)));
        // (18: the guide's 19 counts Nightmare's Radament too; the point of 39 makes it 19.)
        Assert.Equal(18, At(38, SkillId.ChargedStrike));
        Assert.Equal(42, atLevel[38].Values.Sum(p => p.Level));
        Assert.Equal(0, left[38]);
        // Then Charged Strike to the guide's 19, and Lightning Fury a point a level.
        Assert.Equal(19, At(39, SkillId.ChargedStrike));
        Assert.Equal(10, At(40, SkillId.LightningFury));
        Assert.Equal(0, At(40, SkillId.ExplodingArrow));
    }

    [GoldenFact]
    public void Their_stats_go_to_dexterity_and_strength_at_12_energy_at_14_then_strength_dexterity_and_vitality_after_the_respec()
    {
        var bot = GoldenServices.At(GoldenMoments.All[0]);
        var before = CharacterBuild.From(Zon.Plan!);
        MainPlayer With(int level, int strength, int dexterity, int energy = 15) => Character(level) with
        {
            BaseStats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, strength), new Stat(StatId.Dexterity, dexterity),
                new Stat(StatId.Vitality, 20), new Stat(StatId.Energy, energy)]),
            Stats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, strength)]),
        };
        // Strength past what any gear asks where only the plan's own targets are read.
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(before, With(11, 160, 25), default));
        Assert.Equal(StatId.Dexterity, bot.Points.NextStat(before, With(12, 160, 25), default));
        Assert.Equal(StatId.Strength, bot.Points.NextStat(before, With(12, 20, 28), default));
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(before, With(13, 160, 28), default));
        Assert.Equal(StatId.Energy, bot.Points.NextStat(before, With(14, 160, 28), default));
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(before, With(17, 160, 28, energy: 30), default));

        var after = CharacterBuild.From(Zon.Plan!.AfterRespec!);
        Assert.Equal(StatId.Strength, bot.Points.NextStat(after, With(38, 30, 25), default));
        Assert.Equal(StatId.Dexterity, bot.Points.NextStat(after, With(38, 160, 25), default));
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(after, With(38, 160, 110), default));
        Assert.Equal(StatId.Dexterity, bot.Points.NextStat(after, With(44, 160, 110), default));
    }

    private sealed class NoTactic : IFightTactic
    {
        public int Order => 0;

        public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) => ValueTask.FromResult(Try(context));

        public TacticResult Try(FightContext context) => TacticResult.Pass;
    }
}
