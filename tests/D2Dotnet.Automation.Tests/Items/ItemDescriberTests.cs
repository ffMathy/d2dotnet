using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>An item in the game's own words: the stats as the reader gives them, the lines as the tooltip has them.</summary>
public sealed class ItemDescriberTests
{
    private static GameDatabase Data => GoldenGame.Install!.Data;

    private static ItemDescriber Describer => new(Data);

    private static StatList Stats(params (StatId Id, int Value, int Layer)[] stats) => new(stats.Select(s => new Stat(s.Id, s.Value, (ushort)s.Layer)));

    private static Item Of(ItemId item, ItemQuality quality, params (StatId Id, int Value, int Layer)[] stats) => new()
    {
        Class = item, Info = Data.Items.Find(item), Quality = quality, IsIdentified = true, Stats = Stats(stats),
    };

    private static int UniqueIndex(string name) => Data.UniqueItems.First(u => u.Name == name).Index;

    private static int SetIndex(string name) => Data.SetItems.First(u => u.Name == name).Index;

    private static ItemReader Sorceress(int level = 60, int strength = 60, int dexterity = 40) => new(level, strength, dexterity, CharacterClass.Sorceress);

    private static Item Magefist => Of(ItemId.LightGauntlets, ItemQuality.Unique, (StatId.ManaRecoveryBonus, 25, 0), (StatId.Defense, 24, 0),
        (StatId.FireMinDamage, 1, 0), (StatId.FireMaxDamage, 6, 0), (StatId.FasterCastRate, 20, 0), (StatId.FireSkills, 1, 1), (StatId.Durability, 14, 0), (StatId.MaxDurability, 18, 0))
        with { FileIndex = UniqueIndex("Magefist"), BaseStats = Stats((StatId.Defense, 11, 0), (StatId.Durability, 14, 0), (StatId.MaxDurability, 18, 0)) };

    [GoldenFact]
    public void A_unique_has_its_own_name_its_numbers_what_it_asks_for_and_the_lines_of_its_tooltip()
    {
        var gloves = Describer.Describe(Magefist, Sorceress());
        Assert.Equal(("Magefist", "Light Gauntlets", ItemTone.Unique), (gloves.Name, gloves.Base, gloves.Tone));
        Assert.Equal([new ItemFact("Defense: 24", Raised: true), new ItemFact("Durability: 14 of 18")], gloves.Facts);
        Assert.Equal(["Required Strength: 45", "Required Level: 23"], gloves.Requirements.Select(r => r.Text));
        // (Its defense went from 11 to 24: the 10 it is known to give, and the percent the rest is.)
        Assert.Equal(["+1 to Fire Skills", "+20% Faster Cast Rate", "Adds 1-6 fire damage", "Regenerate Mana 25%"], gloves.Modifiers.Where(m => !m.Contains("Defense", StringComparison.Ordinal)));
        Assert.Contains(gloves.Modifiers, m => m.EndsWith("% Enhanced Defense", StringComparison.Ordinal));
        Assert.Contains("+10 Defense", gloves.Modifiers);
    }

    [GoldenFact]
    public void What_the_character_lacks_is_not_met_and_the_rest_is()
    {
        Assert.Equal([false, false], Describer.Describe(Magefist, Sorceress(level: 22, strength: 44)).Requirements.Select(r => r.Met));
        Assert.Equal([true, true], Describer.Describe(Magefist, Sorceress(level: 23, strength: 45)).Requirements.Select(r => r.Met));
        // (Of one of whom nothing is known nothing is said to be lacking.)
        Assert.All(Describer.Describe(Magefist).Requirements, r => Assert.True(r.Met));
        // A lower requirement, and an ethereal item's.
        var light = Magefist with { IsEthereal = true, Stats = new StatList([.. Magefist.Stats, new Stat(StatId.Requirements, -20)]) };
        Assert.Contains("Required Strength: 26", Describer.Describe(light).Requirements.Select(r => r.Text));
    }

    [GoldenFact]
    public void A_class_s_own_item_says_whose_it_is()
    {
        var orb = Of(ItemId.EagleOrb, ItemQuality.Magic);
        Assert.Contains(new ItemRequirement("(Sorceress Only)", Met: true), Describer.Describe(orb, Sorceress()).Requirements);
        Assert.Contains(new ItemRequirement("(Sorceress Only)", Met: false), Describer.Describe(orb, Sorceress() with { Class = CharacterClass.Paladin }).Requirements);
    }

    [GoldenFact]
    public void Equal_resistances_or_attributes_are_one_line_and_unequal_ones_each_their_own()
    {
        string[] Lines(params (StatId, int, int)[] stats) => [.. Describer.Describe(Of(ItemId.Amulet, ItemQuality.Magic, stats)).Modifiers];
        Assert.Equal(["All Resistances +21"], Lines((StatId.FireResist, 21, 0), (StatId.LightningResist, 21, 0), (StatId.ColdResist, 21, 0), (StatId.PoisonResist, 21, 0)));
        Assert.Equal(4, Lines((StatId.FireResist, 21, 0), (StatId.LightningResist, 21, 0), (StatId.ColdResist, 21, 0), (StatId.PoisonResist, 20, 0)).Length);
        Assert.Equal(["+5 to all Attributes"], Lines((StatId.Strength, 5, 0), (StatId.Energy, 5, 0), (StatId.Dexterity, 5, 0), (StatId.Vitality, 5, 0)));
    }

    [GoldenFact]
    public void A_runeword_is_named_by_its_stats_with_its_runes_and_its_skills_by_name()
    {
        var staff = Of(ItemId.GnarledStaff, ItemQuality.Normal, (StatId.TwoHandedMinDamage, 4, 0), (StatId.TwoHandedMaxDamage, 12, 0),
            (StatId.Defense, 112, 0), (StatId.ColdResist, 33, 0), (StatId.FireMinDamage, 5, 0), (StatId.FireMaxDamage, 30, 0), (StatId.AttackRate, -10, 0),
            (StatId.SingleSkill, 3, 36), (StatId.SingleSkill, 3, 37), (StatId.SingleSkill, 3, 41), (StatId.FireSkills, 3, 1),
            (StatId.ManaAfterKill, 2, 0), (StatId.NumSockets, 2, 0), (StatId.DefensePerLevel, 2, 0))
            with { IsRuneword = true, BaseStats = Stats((StatId.TwoHandedMinDamage, 4, 0), (StatId.TwoHandedMaxDamage, 12, 0)) };
        // (Level 56: its 2 defense a level are in the 112 of it, told once.)
        var leaf = Describer.Describe(staff, Sorceress(level: 56));
        Assert.Equal(("Leaf", "Gnarled Staff", ItemTone.Unique, 2), (leaf.Name, leaf.Base, leaf.Tone, leaf.Sockets));
        Assert.Equal(["Tir Rune", "Ral Rune"], leaf.Socketed.Select(s => s.Name));
        Assert.Equal(["Two-Hand Damage: 4 to 12", "Weapon Speed: -10"], leaf.Facts.Select(f => f.Text));
        Assert.Equal("Required Level: 19", leaf.Requirements[^1].Text);
        Assert.Equal(["+3 to Fire Skills", "Adds 5-30 fire damage", "+3 to Fire Bolt (Sorceress Only)", "+3 to Warmth (Sorceress Only)", "+3 to Inferno (Sorceress Only)",
            "+112 Defense (Based on Character Level)", "Cold Resist +33%", "+2 to Mana after each Kill", "+50% Damage to Undead"], leaf.Modifiers);
        // (With nobody to tell it to, what it gives a level.)
        Assert.Contains("+2 Defense per level", Describer.Describe(staff with { Stats = new StatList(staff.Stats.Where(s => s.Id != StatId.Defense)) }).Modifiers);
    }

    [GoldenFact]
    public void What_the_game_folds_into_an_item_s_damage_is_told_again()
    {
        // "Strength" in a Bardiche: 1-27 became 1-36, and no stat of it says "35% Enhanced Damage".
        var word = Of(ItemId.Bardiche, ItemQuality.Normal, (StatId.TwoHandedMinDamage, 1, 0), (StatId.TwoHandedMaxDamage, 36, 0), (StatId.LifeSteal, 7, 0), (StatId.CrushingBlow, 25, 0),
            (StatId.Strength, 20, 0), (StatId.Vitality, 10, 0), (StatId.ManaAfterKill, 2, 0), (StatId.NumSockets, 2, 0))
            with { IsRuneword = true, BaseStats = Stats((StatId.TwoHandedMinDamage, 1, 0), (StatId.TwoHandedMaxDamage, 27, 0)) };
        var told = Describer.Describe(word);
        Assert.Equal("Strength", told.Name);
        Assert.Equal(new ItemFact("Two-Hand Damage: 1 to 36", Raised: true), told.Facts[0]);
        Assert.Equal("+35% Enhanced Damage", told.Modifiers[0]);

        var armor = Of(ItemId.AncientArmor, ItemQuality.Magic, (StatId.Defense, 329, 0), (StatId.MaxLife, 36, 0)) with { BaseStats = Stats((StatId.Defense, 234, 0)) };
        Assert.Equal(["+41% Enhanced Defense", "+36 to Life"], Describer.Describe(armor).Modifiers);

        // Only the least damage raised: the game keeps the most above it.
        var torch = Of(ItemId.GrimWand, ItemQuality.Set, (StatId.MinDamage, 13, 0), (StatId.MaxDamage, 11, 0))
            with { FileIndex = SetIndex("Infernal Torch"), BaseStats = Stats((StatId.MinDamage, 5, 0), (StatId.MaxDamage, 11, 0)) };
        Assert.Equal("One-Hand Damage: 13 to 14", Describer.Describe(torch).Facts[0].Text);
        Assert.Equal("+8 to Minimum Damage", Describer.Describe(torch).Modifiers[0]);
    }

    [GoldenFact]
    public void A_set_piece_tells_its_set_and_what_more_of_it_adds_active_once_worn()
    {
        var belt = Of(ItemId.PlatedBelt, ItemQuality.Set, (StatId.MaxLife, 20, 0), (StatId.FireResist, 20, 0)) with { FileIndex = SetIndex("Sigon's Wrap") };
        ItemDescription Worn(int pieces) => Describer.Describe(belt, Sorceress() with { WornOfSet = _ => pieces });
        Assert.Equal(("Sigon's Wrap", "Sigon's Complete Steel", ItemTone.Set), (Worn(1).Name, Worn(1).Set, Worn(1).Tone));
        Assert.Equal([new ItemSetBonus("+120 Defense (Based on Character Level) (2 Items)", Active: false)], Worn(1).SetBonuses);
        Assert.True(Worn(2).SetBonuses[0].Active);
    }

    [GoldenFact]
    public void Chances_to_cast_charges_auras_tabs_and_life_a_level_are_worded_as_the_game_words_them()
    {
        int Cast(SkillId skill, int level) => ((int)skill << 6) + level;
        var lines = Describer.Describe(Of(ItemId.GrandCharm, ItemQuality.Magic, (StatId.SkillOnAttack, 10, Cast(SkillId.ChargedBolt, 3)), (StatId.SkillOnGetHit, 5, Cast(SkillId.FrostNova, 2)),
            (StatId.ItemChargedSkill, (20 << 8) + 13, Cast(SkillId.Teleport, 1)), (StatId.Aura, 12, (int)SkillId.Meditation), (StatId.AddSkillTab, 1, (int)CharacterClass.Sorceress * 8),
            (StatId.AddClassSkills, 2, (int)CharacterClass.Paladin), (StatId.NonClassSkill, 3, (int)SkillId.BattleOrders)), Sorceress()).Modifiers;
        Assert.Contains("10% Chance to cast level 3 Charged Bolt on attack", lines);
        Assert.Contains("5% Chance to cast level 2 Frost Nova when struck", lines);
        Assert.Contains("Level 1 Teleport (13/20 Charges)", lines);
        Assert.Contains("Level 12 Meditation Aura When Equipped", lines);
        Assert.Contains("+1 to Fire Skills (Sorceress Only)", lines);
        Assert.Contains("+2 to Paladin Skill Levels", lines);
        Assert.Contains("+3 to Battle Orders", lines);
    }

    [GoldenFact]
    public void A_per_level_stat_is_worked_out_at_their_level_from_the_number_the_game_stores()
    {
        // 1.25 life a level (10 eighths, 2560 as stored): the reader's own number has the fraction cut off.
        var charm = Of(ItemId.GrandCharm, ItemQuality.Magic, (StatId.LifePerLevel, 1, 0)) with { RawStats = Stats((StatId.LifePerLevel, 2560, 0)) };
        Assert.Equal(["+75 to Life (Based on Character Level)"], Describer.Describe(charm, Sorceress(level: 60)).Modifiers);
    }

    [GoldenFact]
    public void Poison_is_told_over_its_seconds_and_damage_as_a_range()
    {
        var charm = Of(ItemId.SmallCharm, ItemQuality.Magic, (StatId.PoisonMinDamage, 128, 0), (StatId.PoisonMaxDamage, 128, 0), (StatId.PoisonLength, 5, 0), (StatId.PoisonCount, 1, 0),
            (StatId.ColdMinDamage, 3, 0), (StatId.ColdMaxDamage, 14, 0), (StatId.ColdLength, 3, 0));
        Assert.Equal(["+63 poison damage over 5 seconds", "Adds 3-14 cold damage", "Chills for 3 seconds"], Describer.Describe(charm).Modifiers.OrderByDescending(m => m.Contains("poison", StringComparison.Ordinal)));
    }

    [GoldenFact]
    public void A_rune_and_a_gem_tell_what_they_give_where()
    {
        var rune = Describer.Describe(Of(ItemId.RalRune, ItemQuality.Normal));
        Assert.Equal(("Ral Rune", ItemTone.Crafted), (rune.Name, rune.Tone));
        Assert.Equal(["Weapons: Adds 5-30 fire damage", "Helms, Armor: Fire Resist +30%", "Shields: Fire Resist +35%"], rune.Modifiers);
        Assert.Equal("Shields: All Resistances +19", Describer.Describe(Of(ItemId.PerfectDiamond, ItemQuality.Normal)).Modifiers[^1]);
    }

    [GoldenFact]
    public void What_sits_in_the_sockets_is_named_and_the_empty_ones_counted()
    {
        var helm = Of(ItemId.Helm, ItemQuality.Normal, (StatId.NumSockets, 3, 0), (StatId.MaxLife, 38, 0)) with { IsSocketed = true };
        var told = Describer.Describe(helm, null, [Of(ItemId.PerfectRuby, ItemQuality.Normal)]);
        Assert.Equal((3, ItemTone.Socketed), (told.Sockets, told.Tone));
        Assert.Equal([new ItemSocket(ItemId.PerfectRuby, "Perfect Ruby")], told.Socketed);
        Assert.Contains("Required Level: 18", told.Requirements.Select(r => r.Text));
    }

    [GoldenFact]
    public void A_potion_is_plain_and_an_unidentified_item_says_so_and_no_more_than_is_known()
    {
        Assert.True(Describer.Describe(Of(ItemId.SuperHealingPotion, ItemQuality.Normal)).IsPlain);
        Assert.True(Describer.Describe(Of(ItemId.TomeOfTownPortal, ItemQuality.Normal, (StatId.Quantity, 14, 0))).IsPlain);
        var ring = Describer.Describe(Of(ItemId.Ring, ItemQuality.Rare, (StatId.MaxLife, 20, 0)) with { IsIdentified = false });
        Assert.Equal((false, "Ring", ItemTone.Rare), (ring.IsIdentified, ring.Name, ring.Tone));
        Assert.Equal([new ItemFact("Unidentified", Bad: true)], ring.Facts);
        Assert.Empty(ring.Modifiers);
        Assert.False(ring.IsPlain);
    }

    [GoldenFact]
    public void A_magic_item_is_named_by_the_affixes_it_has_the_stats_of()
    {
        // (The suffixes' and prefixes' rows counted from 1, as the game stores them.)
        var suffixes = Data.GetTable("magicsuffix")!;
        var row = Enumerable.Range(0, suffixes.RowCount).Where(r => suffixes.GetString(r, 0) != "Expansion").ToList()
            .FindIndex(r => suffixes.GetString(r, 0) == "of Vita" && Enumerable.Range(1, 7).Any(i => suffixes.GetString(r, $"itype{i}") == "lcha"));
        var charm = Of(ItemId.GrandCharm, ItemQuality.Magic, (StatId.MaxLife, 40, 0)) with { Affixes = new ItemAffixes(0, 0, 0, row + 1) };
        Assert.Equal("Grand Charm of Vita", Describer.Describe(charm).Name);
        // One the item has not the stats of is not believed, and its level is then said to be the least.
        var other = charm with { Stats = Stats((StatId.FireResist, 10, 0)) };
        Assert.Equal("Grand Charm", Describer.Describe(other).Name);
    }

    [GoldenFact]
    public void Every_stat_has_a_line_filled_and_none_is_dropped()
    {
        // (A stat told as a fact of the item, or of its sockets, is told there.)
        StatId[] facts = [StatId.Durability, StatId.MaxDurability, StatId.Quantity, StatId.NumSockets, StatId.AttackRate, StatId.VelocityPercent, StatId.LevelRequire];
        // (40: the reader tells one of them in tens.)
        var wrong = Data.StatIds.Values.Except(facts).Select(stat => (stat, Lines: Describer.Describe(Of(ItemId.Ring, ItemQuality.Magic, (stat, 40, 0)), Sorceress()).Modifiers))
            .Where(t => t.Lines is not [var line] || new[] { "%d", "%s", "_", "Unused" }.Any(bad => line.Contains(bad, StringComparison.Ordinal)))
            .Select(t => $"{t.stat}: {string.Join(" / ", t.Lines)}");
        Assert.Empty(wrong);
    }

    [GoldenFact]
    public void The_items_have_their_pictures()
    {
        var art = new ItemArt(Data, GoldenGame.Install!.Files);
        foreach (var picture in new[] { art.Of(Magefist), art.Of(ItemId.RalRune), art.Of(ItemId.SuperHealingPotion), art.Of(ItemId.GrandCharm), art.Of(ItemId.Monarch) })
        {
            Assert.NotNull(picture);
            Assert.Equal(picture.Width * picture.Height * 4, picture.Pixels.Length);
            Assert.True(picture.Pixels.Span.IndexOfAnyExcept((byte)0) >= 0);
        }

        Assert.Same(art.Of(ItemId.RalRune), art.Of(ItemId.RalRune));
    }

    // ---- The skills with what items add ----

    [GoldenFact]
    public void A_skill_s_level_is_its_points_and_all_that_adds_to_it()
    {
        // A fire skiller (+1 to the Fire tree), Spirit (+2 to all skills), Leaf (+3 to fire skills, +3 to Fire Bolt) and a Teleport for anyone.
        MainPlayer Me(params (StatId, int, int)[] stats) => new()
        {
            Class = CharacterClass.Sorceress, Stats = Stats(stats),
            Skills = new Dictionary<SkillId, SkillPoints> { [SkillId.FireBall] = new(20, 0, 0), [SkillId.FireBolt] = new(1, 0, 0), [SkillId.StaticField] = new(1, 0, 0) },
        };
        var me = Me((StatId.AddSkillTab, 1, (int)CharacterClass.Sorceress * 8), (StatId.AllSkills, 2, 0), (StatId.FireSkills, 3, 1), (StatId.SingleSkill, 3, (int)SkillId.FireBolt));
        Assert.Equal(26, SkillLevels.Total(Data, me, SkillId.FireBall));
        Assert.Equal(10, SkillLevels.Total(Data, me, SkillId.FireBolt));
        Assert.Equal(3, SkillLevels.Total(Data, me, SkillId.StaticField));
        // None without a point, unless an item gives the skill itself; what adds to all then adds to it too.
        Assert.Equal(0, SkillLevels.Total(Data, me, SkillId.Meteor));
        var enigma = Me((StatId.AllSkills, 2, 0), (StatId.NonClassSkill, 1, (int)SkillId.Teleport), (StatId.NonClassSkill, 4, (int)SkillId.BattleOrders), (StatId.AddClassSkills, 1, (int)CharacterClass.Sorceress));
        Assert.Equal(4, SkillLevels.Total(Data, enigma, SkillId.Teleport));
        Assert.Equal(6, SkillLevels.Total(Data, enigma, SkillId.BattleOrders));
        Assert.Equal(20, SkillLevels.Total(Data, Me(), SkillId.FireBall));
        Assert.Equal(20, SkillLevels.Total(Data, Me((StatId.AddClassSkills, 3, (int)CharacterClass.Paladin)), SkillId.FireBall));
    }

    [GoldenFact]
    public void Each_class_s_tree_and_class_bonus_reach_its_own_skills()
    {
        foreach (var characterClass in Enum.GetValues<CharacterClass>())
        {
            var own = Data.Skills.Where(s => s.CharacterClass.Length > 0 && characterClass.ToString().StartsWith(s.CharacterClass, StringComparison.OrdinalIgnoreCase)
                && Data.SkillDescriptions.Find(s.Description) is { Page: > 0 }).ToList();
            Assert.NotEmpty(own);
            foreach (var skill in own)
            {
                var page = Data.SkillDescriptions.Find(skill.Description)!.Page;
                var me = new MainPlayer
                {
                    Class = characterClass, Skills = new Dictionary<SkillId, SkillPoints> { [skill.Id] = new(5, 0, 0) },
                    Stats = Stats((StatId.AddClassSkills, 1, (int)characterClass), (StatId.AddSkillTab, 10, (int)characterClass * 8 + page - 1)),
                };
                Assert.Equal(16, SkillLevels.Total(Data, me, skill.Id));
            }
        }
    }
}
