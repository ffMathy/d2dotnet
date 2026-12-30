using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Town;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Characters;

/// <summary>
/// Stage 42 of the architecture's migration: the class checks of items and town are the profile's: the caster predicates are
/// <see cref="CharacterProfile.UsesMana"/>, the gear's spell element comes from the build's main attacks
/// (<see cref="SkillTraits"/>) and the life and mana a point from the profile, the belt and spares from
/// <see cref="CharacterProfile.Belt"/>, the mercenary from <see cref="CharacterProfile.Mercenary"/>, the respec gate from
/// the plan's <see cref="RespecTrigger"/>, and the overlay's tree names from the game's tables. The old code is written
/// out here as it stood, and the Sorceress's (and every built-in class's) answers must be the old ones.
/// </summary>
public sealed class ClassChecksItemsTownTests
{
    // ---- The old code, as it stood before stage 42 ----

    // The caster predicate (GearEvaluator.NeedsOf, DefaultSurvivalPolicy, Shop.cs's three copies).
    private static bool OldCaster(CharacterClass c) => c is CharacterClass.Sorceress or CharacterClass.Necromancer or CharacterClass.Warlock;

    // GearEvaluator.NeedsOf's tables.
    private static double OldLifePerVitality(CharacterClass c) => c is CharacterClass.Barbarian or CharacterClass.Paladin or CharacterClass.Druid ? 3 : 2;

    private static double OldManaPerEnergy(CharacterClass c) => c is CharacterClass.Sorceress or CharacterClass.Necromancer or CharacterClass.Druid ? 2 : 1.5;

    // ProfileRestockPlan.BeltLayout.
    private static PotionType[] OldBelt(CharacterClass c, PotionType? special) => special is { } kind
        ? [PotionType.Healing, PotionType.Healing, PotionType.Mana, kind]
        : OldCaster(c)
            ? [PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Mana]
            : [PotionType.Healing, PotionType.Healing, PotionType.Healing, PotionType.Mana];

    private static GameDatabase Data => GoldenGame.Install!.Data;

    public static TheoryData<CharacterClass> Classes => [.. Enum.GetValues<CharacterClass>()];

    // ---- The gear's needs ----

    [GoldenTheory]
    [MemberData(nameof(Classes))]
    public void The_gear_s_needs_are_the_old_ones_for_every_class(CharacterClass characterClass)
    {
        // (Stage 44: a class with a new build of its own keeps the old answers in its generic profile.)
        var gear = GearEvaluator.FromProfiles(Data, NewBuilds.OldProvider);
        var needs = gear.NeedsOf(characterClass);
        Assert.Equal(OldCaster(characterClass), needs.Caster);
        Assert.Equal(OldLifePerVitality(characterClass), needs.LifePerVitality);
        Assert.Equal(OldManaPerEnergy(characterClass), needs.ManaPerEnergy);
        // Old: Fire for a Sorceress, their first page's weight for "+N to Fire Skills"; nothing for the others.
        Assert.Equal(characterClass == CharacterClass.Sorceress ? Element.Fire : null, needs.SpellElement);
        Assert.Equal(characterClass == CharacterClass.Sorceress ? needs.SkillTabs.GetValueOrDefault(SkillLevels.TabLayer(characterClass, 1)) : 0, needs.ElementSkills);
    }

    // (Numbered by threes, a Necromancer's page was a trapper's: run4494 04:44:22, 30 December 2026.)
    [GoldenTheory]
    [MemberData(nameof(Classes))]
    public void A_bonus_to_a_page_of_skills_is_worth_something_to_its_own_class_only(CharacterClass characterClass)
    {
        var gear = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default);
        var needs = gear.NeedsOf(characterClass);
        double Worth(CharacterClass of, int page) => GearValue.Alone(new Item { Id = new UnitId(1), Class = ItemId.GrandCharm,
            Stats = new StatList([new Stat(StatId.AddSkillTab, 1, (ushort)SkillLevels.TabLayer(of, page))]) }, needs);
        Assert.Contains([1, 2, 3], page => Worth(characterClass, page) > 0);
        Assert.All(Enum.GetValues<CharacterClass>().Where(c => c != characterClass), other => Assert.All([1, 2, 3], page => Assert.Equal(0, Worth(other, page))));
    }

    // (A wand with 114 mana given for one with 19 to fire, Fade holding fire at the cap: run4495 05:38:44, 30 December 2026.)
    [GoldenTheory]
    [InlineData(CharacterClass.Assassin, 5, false)]
    [InlineData(CharacterClass.Assassin, 0, true)] // no point in Fade
    [InlineData(CharacterClass.Paladin, 5, true)] // no such buff in their profile
    public void Resistance_that_a_buff_kept_up_gives_already_is_not_paid_for_in_gear(CharacterClass who, int level, bool wanted)
    {
        var player = new MainPlayer
        {
            Class = who, Stats = new StatList([new Stat(StatId.Level, 77)]),
            Skills = level == 0 ? new Dictionary<SkillId, SkillPoints>() : new Dictionary<SkillId, SkillPoints> { [SkillId.Fade] = new SkillPoints((ushort)level, 0, 0) },
        };
        var needs = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default).NeedsOf(player) with { Difficulty = Difficulty.Hell };
        Item Resisting(uint id, int fire) => new() { Id = new UnitId(id), IsIdentified = true, Stats = new StatList([new Stat(StatId.FireResist, fire)]) };
        var gained = GearValue.Of([Resisting(1, 134), Resisting(2, 19)], needs) - GearValue.Of([Resisting(1, 134)], needs);
        Assert.Equal(wanted, gained > 5);
    }

    [GoldenFact]
    public void The_fire_sorceress_s_element_skills_count_them_whole_fire_page()
    {
        var needs = GearEvaluator.FromProfiles(Data, CharacterProfileProvider.Default).NeedsOf(CharacterClass.Sorceress);
        // Fire Ball and Meteor maxed and Fire Mastery, all on their fire page (tab 3), each by the damage its level adds.
        // (Fire Bolt, maxed last for its synergy, is not among them: the game counts its points only.)
        Assert.Equal(needs.Skills[SkillId.FireBall] + needs.Skills[SkillId.Meteor] + needs.Skills[SkillId.FireMastery], needs.ElementSkills, 6);
        Assert.InRange(needs.ElementSkills, 55, 70);
        Assert.Equal(Element.Fire, needs.SpellElement);
    }

    [GoldenFact]
    public void A_cold_build_s_element_is_cold_and_its_pages_are_the_cold_one()
    {
        // Every class's build, not only the Fire Sorceress's: the element is its main attacks'.
        var blizzard = Profiles.FireSorceress with
        {
            Build = "Blizzard Sorceress",
            Skills = new SkillTable([SkillId.Blizzard, SkillId.IceBlast, SkillId.GlacialSpike]),
            Plan = new BuildPlan([], StatId.Vitality, [new(SkillId.Blizzard, 20), new(SkillId.GlacialSpike, 20), new(SkillId.IceBlast, 20), new(SkillId.ColdMastery, 20)]),
        };
        var needs = GearEvaluator.FromProfiles(Data, new CharacterProfileProvider([blizzard])).NeedsOf(CharacterClass.Sorceress);
        Assert.Equal(Element.Cold, needs.SpellElement);
        var coldTab = SkillLevels.TabLayer(CharacterClass.Sorceress, Data.SkillDescriptions.Find(Data.Skills.Find(SkillId.Blizzard)!.Description)!.Page);
        Assert.Equal(needs.SkillTabs[coldTab], needs.ElementSkills);
    }

    [GoldenFact]
    public void A_build_without_a_plan_has_no_element()
    {
        // (The departure of stage 42: a Sorceress with no build of their own is no longer taken for a fire one.)
        var generic = Profiles.Generic(CharacterClass.Sorceress);
        var needs = GearEvaluator.FromProfiles(Data, new CharacterProfileProvider([generic])).NeedsOf(CharacterClass.Sorceress);
        Assert.Null(needs.SpellElement);
        Assert.Equal(0, needs.ElementSkills);
        Assert.True(needs.Caster);
    }

    [Fact]
    public void A_profile_that_does_not_live_on_mana_is_not_weighed_as_a_caster()
    {
        var melee = Profiles.Generic(CharacterClass.Sorceress) with { UsesMana = false, LifePerVitality = 3, ManaPerEnergy = 1 };
        var provider = new CharacterProfileProvider([melee]);
        Assert.False(provider.For(CharacterClass.Sorceress).UsesMana);
        Assert.Equal(3, provider.For(CharacterClass.Sorceress).LifePerVitality);
    }

    // ---- The belt and the spares ----

    [Theory]
    [MemberData(nameof(Classes))]
    public void The_belt_is_the_old_layout_for_every_class_and_every_special_potion(CharacterClass characterClass)
    {
        var belt = NewBuilds.OldAnswers(characterClass).Belt;
        foreach (var special in new PotionType?[] { null, PotionType.Antidote, PotionType.Thawing })
            Assert.Equal(OldBelt(characterClass, special), ProfileRestockPlan.LayoutOf(belt, special));
    }

    [Fact]
    public void A_special_potion_keeps_a_mana_column()
    {
        // Three healing columns and one of mana: the special one takes the last, the mana moves before it.
        Assert.Equal([PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Antidote],
            ProfileRestockPlan.LayoutOf(new BeltLayout(3, 1, 0), PotionType.Antidote));
        // No mana at all: none is made up.
        Assert.Equal([PotionType.Healing, PotionType.Healing, PotionType.Healing, PotionType.Thawing],
            ProfileRestockPlan.LayoutOf(new BeltLayout(4, 0, 0), PotionType.Thawing));
        // A layout of fewer than four columns: healing fills the rest.
        Assert.Equal([PotionType.Healing, PotionType.Mana, PotionType.Healing, PotionType.Healing],
            ProfileRestockPlan.LayoutOf(new BeltLayout(1, 1, 0), null));
    }

    [Theory]
    [MemberData(nameof(Classes))]
    public void The_spares_are_the_old_numbers_for_every_class(CharacterClass characterClass)
    {
        var belt = NewBuilds.OldAnswers(characterClass).Belt;
        Assert.Equal(ProfileRestockPlan.SpareHealing, belt.SpareHealing);
        Assert.Equal(ProfileRestockPlan.SpareMana, belt.SpareMana);
        // (The belt alone: no healing or mana potion beside it.)
        Assert.Equal(0, belt.SpareHealing);
        Assert.Equal(0, belt.SpareMana);
    }

    // ---- The mercenary ----

    [Theory]
    [MemberData(nameof(Classes))]
    public void The_mercenary_is_the_old_kind_on_every_difficulty(CharacterClass characterClass)
    {
        // MercenaryService.KindFor before stage 42. (Stage 46: a class with a new build of its own keeps it in its generic
        // profile; the War Cry Barbarian's Act 1 Fire Rogue is WarCryBarbProfileTests'.)
        var old = characterClass is CharacterClass.Sorceress or CharacterClass.Necromancer ? MercenaryKind.Act2Defensive : MercenaryKind.Act2Offensive;
        foreach (var difficulty in new[] { Difficulty.Normal, Difficulty.Nightmare, Difficulty.Hell })
            Assert.Equal(old, NewBuilds.OldAnswers(characterClass).Mercenary.For(difficulty));
    }

    // ---- The respec gate ----

    private static MainPlayer With(CharacterClass characterClass, int energy) => new()
    {
        Class = characterClass, IsMainPlayer = true, Name = "Ayla",
        BaseStats = new StatList([new Stat(StatId.Level, 30), new Stat(StatId.Energy, energy)]),
    };

    [Theory]
    [MemberData(nameof(Classes))]
    public void The_respec_is_wanted_as_the_old_gate_had_it(CharacterClass characterClass)
    {
        var profile = characterClass == CharacterClass.Sorceress ? Profiles.FireSorceress : CharacterProfileProvider.Default.For(characterClass);
        for (var energy = 0; energy <= 150; energy += 5)
        {
            foreach (var completed in new[] { false, true })
            {
                // RespecQuest.IsDone before stage 42: done for any class but a Sorceress, at Energy <= 45, or with the Den of
                // Evil not completed (the respec's use on disk aside).
                var oldWanted = characterClass == CharacterClass.Sorceress && energy > 45 && completed;
                // (Stage 44: the Hammerdin asks at 19 in Normal whatever their Energy; the character is 30 here.)
                // (The Trap Assassin asks from 24 in Normal whatever their Energy, for Lightning Sentry: the character is 30 here.)
                // (The bone Necromancer from 24 in Normal too, for Bone Spear before Diablo.)
                var expected = characterClass is CharacterClass.Paladin or CharacterClass.Assassin or CharacterClass.Necromancer ? completed : oldWanted;
                Assert.Equal(expected, D2Dotnet.Automation.Activities.RespecActivity.Wanted(profile, With(characterClass, energy), Difficulty.Normal, _ => completed));
            }
        }
    }

    [Fact]
    public void The_respec_asks_the_reward_s_quest_and_only_past_the_mark()
    {
        QuestId? asked = null;
        Assert.False(D2Dotnet.Automation.Activities.RespecActivity.Wanted(Profiles.FireSorceress, With(CharacterClass.Sorceress, 45), Difficulty.Normal, q => (asked = q) is not null));
        Assert.Null(asked);
        Assert.True(D2Dotnet.Automation.Activities.RespecActivity.Wanted(Profiles.FireSorceress, With(CharacterClass.Sorceress, 46), Difficulty.Normal, q => (asked = q) is not null));
        Assert.Equal(QuestId.Act1DenOfEvil, asked);
    }

    // ---- The overlay's tree names ----

    [GoldenFact]
    public void The_tree_names_are_the_game_s_for_every_class()
    {
        var localization = Data.Localization;
        Assert.Equal("Fire", localization.GetSkillTreeName(CharacterClass.Sorceress, 1));
        Assert.Equal("Lightning", localization.GetSkillTreeName(CharacterClass.Sorceress, 2));
        Assert.Equal("Cold", localization.GetSkillTreeName(CharacterClass.Sorceress, 3));
        Assert.Equal("Poison and Bone", localization.GetSkillTreeName(CharacterClass.Necromancer, 2));
        Assert.Equal("Offensive Auras", localization.GetSkillTreeName(CharacterClass.Paladin, 2));
        foreach (var characterClass in Enum.GetValues<CharacterClass>())
        {
            for (var page = 1; page <= 3; page++)
            {
                var name = localization.GetSkillTreeName(characterClass, page);
                Assert.False(string.IsNullOrWhiteSpace(name), $"{characterClass} page {page}: no name.");
                Assert.DoesNotContain("%", name);
                Assert.DoesNotContain("Skills", name);
            }
        }

        Assert.Null(localization.GetSkillTreeName(CharacterClass.Sorceress, 4));
    }
}
