using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Town;
using D2Dotnet.Extensions.DependencyInjection;
using D2Dotnet.Game;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Characters;

/// <summary>
/// Stage 40 of the architecture's migration: <see cref="Profiles.FireSorceress"/> is today's build, its tables copied from where
/// they were. The old tables are written out here as they stood before the move (SkillTableAttack's AttackSkills,
/// CharacterBuild.ByClass[Sorceress] and SorceressStrength, RespecQuest's Energy rule, MercenaryService.KindFor, the
/// caster predicate and belt layout of ProfileRestockPlan, Bot.CanCast's Teleport reserve, RangedPositioning's range and
/// line), and the profile, the generic profiles of the other classes and what is built from them (CharacterBuild.ByClass,
/// SkillTableAttack.AttackSkillsOf, the gear's weights) must give the same answers. The golden
/// <c>DecisionGoldenTests.ClassCombat_decisions</c> and <c>CharacterBuild_decisions</c> pin the decisions over the
/// recorded moments, now read from the profile. Then the provider, the game scope and its character.
/// </summary>
public sealed class SorceressProfileTests
{
    // ---- The old tables, as they were before stage 40 ----

    private static readonly SkillId[] OldAttackSkills =
    [
        SkillId.FrozenOrb, SkillId.Blizzard, SkillId.Meteor, SkillId.ChainLightning, SkillId.GlacialSpike,
        SkillId.FireBall, SkillId.Lightning, SkillId.IceBlast, SkillId.ChargedBolt, SkillId.IceBolt, SkillId.FireBolt,
    ];

    private static readonly (StatId Stat, int UpTo)[] OldStats = [(StatId.Strength, 25), (StatId.Strength, 47)];

    private static readonly (SkillId Skill, int Level)[] OldSkills =
    [
        (SkillId.FireBolt, 4), (SkillId.Warmth, 1), (SkillId.FrozenArmor, 1), (SkillId.FireBolt, 7),
        (SkillId.FireBall, 1), (SkillId.FireBall, 8),
        (SkillId.Teleport, 1), (SkillId.StaticField, 1), (SkillId.Meteor, 1), (SkillId.FireMastery, 1),
        (SkillId.FireBall, 20), (SkillId.Meteor, 20), (SkillId.FireMastery, 20), (SkillId.FireBolt, 20),
    ];

    // CharacterBuild.SorceressStrength.
    private static int OldSorceressStrength(Difficulty difficulty, int level)
    {
        var (from, to, fromLevel, toLevel) = difficulty switch
        {
            Difficulty.Normal => (10, 50, 10, 40),
            Difficulty.Nightmare => (50, 90, 40, 65),
            _ => (90, 156, 65, 80),
        };
        var share = Math.Clamp((level - fromLevel) / (double)(toLevel - fromLevel), 0, 1);
        return (int)Math.Round(from + (to - from) * share);
    }

    // Shop.cs's caster predicate (ProfileRestockPlan.UsesMana).
    private static bool OldCaster(CharacterClass c) => c is CharacterClass.Sorceress or CharacterClass.Necromancer or CharacterClass.Warlock;

    // MercenaryService.KindFor (a static class table before stage 42).
    private static MercenaryKind OldMercenary(CharacterClass c) => c is CharacterClass.Sorceress or CharacterClass.Necromancer
        ? MercenaryKind.Act2Defensive
        : MercenaryKind.Act2Offensive;

    // ProfileRestockPlan.BeltLayout with nothing special ahead.
    private static PotionType[] OldBelt(CharacterClass c) => OldCaster(c)
        ? [PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Mana]
        : [PotionType.Healing, PotionType.Healing, PotionType.Healing, PotionType.Mana];

    private static readonly Difficulty[] Difficulties = [Difficulty.Normal, Difficulty.Nightmare, Difficulty.Hell];

    private static CharacterProfile Sorceress => Profiles.FireSorceress;

    // ---- The Fire Sorceress ----

    [Fact]
    public void The_attack_table_is_the_old_one()
    {
        Assert.Equal(OldAttackSkills, Sorceress.Skills.Attacks);
        Assert.Equal(OldAttackSkills, SkillTableAttack.AttackSkillsOf(CharacterClass.Sorceress));
        // (Stage 43's behaviour: commit: Frozen Armor, their buff, bound after the attacks.)
        // (And Static Field, cast since 2026-12-14; Lower Resist from their weapon swap's wand, for fire immunes, since 2026-12-16.)
        Assert.Equal(OldAttackSkills.Append(SkillId.FrozenArmor).Append(SkillId.LowerResist).Append(SkillId.StaticField), Sorceress.SkillsToBind());
    }

    [Theory]
    [InlineData(20, true)] // the build's attack has its points: Static Field before a filler of one point
    [InlineData(3, false)] // a young one, all of them small: as the build lists them
    public void A_filler_of_one_point_goes_behind_what_a_boss_is_fought_with(int points, bool behind)
    {
        var (real, filler) = (Sorceress.Skills.Attacks[0], Sorceress.Skills.Attacks[^1]);
        static SkillPoints Of(int learned) => new((ushort)learned, 0, 0);
        var player = new MainPlayer { Skills = new Dictionary<SkillId, SkillPoints> { [real] = Of(points), [filler] = Of(1), [SkillId.StaticField] = Of(1) } };

        var list = SkillTableAttack.SkillsToBind(Sorceress, [SkillId.Teleport], player).ToList();

        Assert.Equal(behind, list.IndexOf(filler) > list.IndexOf(SkillId.StaticField));
        Assert.True(list.IndexOf(real) < list.IndexOf(SkillId.StaticField));
        Assert.Equal(SkillTableAttack.SkillsToBind(Sorceress, [SkillId.Teleport]).Order(), list.Order());
    }

    // (Without a key a Meteor was all there was for Hell's Flayers, immune to cold: run4211 03:08:31, 27 December 2026.)
    [Theory]
    [InlineData(11, true)] // Meteor has its points
    [InlineData(1, false)] // not yet: Fire Ball is a filler as before
    public void What_fills_the_time_between_two_Meteors_has_a_key(int meteor, bool bound)
    {
        static SkillPoints Of(int learned) => new((ushort)learned, 0, 0);
        var player = new MainPlayer
        {
            Skills = new Dictionary<SkillId, SkillPoints>
            {
                [SkillId.Blizzard] = Of(20), [SkillId.GlacialSpike] = Of(20), [SkillId.IceBlast] = Of(7), [SkillId.Meteor] = Of(meteor), [SkillId.FireBall] = Of(1), [SkillId.IceBolt] = Of(1),
                [SkillId.StaticField] = Of(5), [SkillId.FrozenArmor] = Of(1), [SkillId.Teleport] = Of(1), [SkillId.TomeOfTownPortal] = Of(1),
            },
        };

        var keys = SkillTableAttack.SkillsToBind(Profiles.BlizzardSorceress, [SkillId.Teleport], player).Where(player.Skills.ContainsKey).Take(8).ToList();

        Assert.Equal((bound, !bound), (keys.Contains(SkillId.FireBall), keys.Contains(SkillId.IceBlast)));
        Assert.All([SkillId.Blizzard, SkillId.GlacialSpike, SkillId.StaticField, SkillId.FrozenArmor, SkillId.Teleport], k => Assert.Contains(k, keys));
    }

    [Theory]
    [InlineData(CharacterClass.Necromancer)]
    [InlineData(CharacterClass.Paladin)]
    [InlineData(CharacterClass.Assassin)]
    public void And_so_for_every_class(CharacterClass characterClass)
    {
        var profile = CharacterProfileProvider.Default.For(characterClass);
        var attacks = profile.Skills.Attacks;
        var player = new MainPlayer { Skills = attacks.ToDictionary(a => a, a => new SkillPoints((ushort)(a == attacks[0] ? 20 : 1), 0, 0)) };

        var list = SkillTableAttack.SkillsToBind(profile, [], player);

        Assert.Equal(attacks.Skip(1).Distinct().Order(), list.TakeLast(attacks.Skip(1).Distinct().Count()).Order());
    }

    [Fact]
    public void The_plan_is_the_old_build()
    {
        var plan = Sorceress.Plan!;
        Assert.Equal(OldStats, plan.Stats.Select(s => (s.Stat, s.UpTo)));
        Assert.Equal(StatId.Vitality, plan.RestOfTheStats);
        Assert.Equal(OldSkills, plan.Skills.Select(s => (s.Skill, s.Level)));
        Assert.Equal(156, plan.GearStrengthCap);

        // The SampleBot's runtime of it, as the golden test asks it.
        var build = CharacterBuild.ByClass[CharacterClass.Sorceress];
        Assert.Equal(OldStats, build.Stats);
        Assert.Equal(StatId.Vitality, build.RestOfTheStats);
        Assert.Equal(OldSkills, build.Skills);
        Assert.NotNull(build.StrengthGoal);
        Assert.Equal(156, build.GearStrengthCap);
        // (Stage 44: and the new builds' classes, each with its plan.)
        Assert.Equal(Profiles.Builtin.Where(p => p.Value.Plan is not null).Select(p => p.Key).Order(), CharacterBuild.ByClass.Keys.Order());
    }

    // (The build put its first 25 points into Strength: level 6 with 47 life, 24 December 2026.)
    [Fact]
    public void The_first_levels_points_are_life()
    {
        Assert.Equal([11, 17], Sorceress.Plan!.Stats.Select(s => s.FromLevel));
        for (var level = 1; level <= 10; level++)
            Assert.True(Sorceress.Plan.StrengthGoalAt(Difficulty.Normal, level) <= 10);
    }

    [Fact]
    public void The_strength_goal_is_the_old_one_at_every_level_and_difficulty()
    {
        foreach (var difficulty in Difficulties)
        {
            for (var level = 1; level <= 99; level++)
                Assert.Equal(OldSorceressStrength(difficulty, level), Sorceress.Plan!.StrengthGoalAt(difficulty, level));
        }
    }

    [Fact]
    public void The_respec_is_the_old_energy_rule()
    {
        var respec = Sorceress.Plan!.Respec!;
        Assert.Equal(QuestId.Act1DenOfEvil, respec.Reward);
        Assert.Equal(StatId.Energy, respec.Stat);
        // RespecQuest.IsDone: done (no respec) while Energy <= 45.
        for (var energy = 0; energy <= 150; energy++)
            Assert.Equal(!(energy <= 45), energy > respec.Above);
    }

    [Fact]
    public void The_style_is_the_ranged_positionings()
    {
        Assert.Equal(CombatKind.Ranged, Sorceress.Style.Kind);
        Assert.Equal(RangedPositioning.CastRange, Sorceress.Style.CastRange);
        Assert.Equal(RangedPositioning.MissileHalfWidth, Sorceress.Style.MissileHalfWidth, 3);
        Assert.True(Sorceress.Style.MeleeIsFallback);
        Assert.True(Sorceress.UsesMana);
        // (Stage 43's behaviour: commit: Frozen Armor kept up, their one buff.)
        Assert.Equal([new BuffSpec(SkillId.FrozenArmor, StateId.FrozenArmor)], Sorceress.Buffs);
        Assert.Empty(Sorceress.Summons);
        Assert.Equal("Fire Sorceress", Sorceress.Build);
    }

    // ---- Every class: the profile gives the old answers ----

    public static TheoryData<CharacterClass> Classes => [.. Enum.GetValues<CharacterClass>()];

    [Theory]
    [MemberData(nameof(Classes))]
    public void Each_class_s_profile_gives_the_old_mercenary_belt_caster_flag_and_reserve(CharacterClass characterClass)
    {
        // (Stage 44: a class with a new build of its own keeps the old answers in its generic profile.)
        var profile = NewBuilds.OldAnswers(characterClass);
        Assert.Equal(characterClass, profile.Class);
        foreach (var difficulty in Difficulties)
            Assert.Equal(OldMercenary(characterClass), profile.Mercenary.For(difficulty));
        Assert.Equal(AreaId.LutGholein, profile.Mercenary.HireIn);
        Assert.Equal(OldBelt(characterClass), profile.Belt.Columns());
        Assert.Equal(OldCaster(characterClass), profile.UsesMana);
        // Bot.CanCast: a Teleport keeps the mana of a Fire Ball and a Meteor, whatever the class.
        Assert.Equal([SkillId.FireBall, SkillId.Meteor], profile.MobilityManaReserve);
    }

    [Theory]
    [MemberData(nameof(Classes))]
    public void A_class_with_no_build_of_its_own_has_no_table_and_no_plan(CharacterClass characterClass)
    {
        // (Stage 44: nor one with a new build of its own, which its own tests cover.)
        if (characterClass == CharacterClass.Sorceress || NewBuilds.Has(characterClass))
            return;
        var profile = CharacterProfileProvider.Default.For(characterClass);
        // (Old: no AttackSkills entry, the right skill; no CharacterBuild.ByClass entry, the points left unspent.)
        Assert.Empty(profile.Skills.Attacks);
        Assert.Empty(SkillTableAttack.AttackSkillsOf(characterClass));
        Assert.Null(profile.Plan);
        Assert.False(CharacterBuild.ByClass.ContainsKey(characterClass));
        Assert.Equal(CombatKind.Ranged, profile.Style.Kind);
    }

    [GoldenFact]
    public void The_gear_weighs_the_profile_s_build_as_it_weighed_the_old_one()
    {
        var data = GoldenGame.Install!.Data;
        var old = new GearEvaluator(data, c => c == CharacterClass.Sorceress ? OldSkills : null, null, c => c == CharacterClass.Sorceress ? OldAttackSkills : []);
        var now = GearEvaluator.FromProfiles(data, new CharacterProfileProvider([Profiles.FireSorceress]));
        // (Stage 44: the classes with a new build of their own are weighed by it, which their own tests cover.)
        foreach (var characterClass in Enum.GetValues<CharacterClass>().Where(c => !NewBuilds.Has(c)))
        {
            foreach (var difficulty in Difficulties)
            {
                (old.Difficulty, now.Difficulty) = (difficulty, difficulty);
                var (a, b) = (old.NeedsOf(characterClass), now.NeedsOf(characterClass));
                Assert.Equal(a.Skills.OrderBy(s => s.Key), b.Skills.OrderBy(s => s.Key));
                Assert.Equal(a.SkillTabs.OrderBy(s => s.Key), b.SkillTabs.OrderBy(s => s.Key));
                Assert.Equal(a.Defense.Of(500), b.Defense.Of(500), 6);
                Assert.Equal(a with { Skills = b.Skills, SkillTabs = b.SkillTabs, Defense = b.Defense }, b);
            }
        }
    }

    // ---- The provider ----

    [Fact]
    public void A_registered_profile_replaces_the_built_in_one_of_its_class_only()
    {
        var blizzard = Sorceress with { Build = "Blizzard Sorceress", Skills = new SkillTable([SkillId.Blizzard, SkillId.IceBlast]) };
        var provider = new CharacterProfileProvider([blizzard]);
        Assert.Same(blizzard, provider.For(CharacterClass.Sorceress));
        Assert.Same(blizzard, provider.For(Player(CharacterClass.Sorceress)));
        Assert.Same(Profiles.BlizzardSorceress, CharacterProfileProvider.Default.For(CharacterClass.Sorceress));
        // (Stage 45: the other classes keep theirs: the Paladin their Hammerdin, the Necromancer their Bone Necromancer, a class
        // with no build of its own its generic one.)
        Assert.Same(Profiles.Hammerdin, provider.For(CharacterClass.Paladin));
        Assert.Same(Profiles.BoneNecro, provider.For(CharacterClass.Necromancer));
        // (Stage 46: the Barbarian their War Cry Barbarian.)
        Assert.Same(Profiles.WarCryBarb, provider.For(CharacterClass.Barbarian));
        // (Stage 48: the Druid their Wind Druid; stage 49: the Assassin their Trap Assassin; stage 50: the Warlock their Abyss
        // Warlock, and only a class the library has no name for plays a generic profile.)
        Assert.Same(Profiles.WindDruid, provider.For(CharacterClass.Druid));
        Assert.Same(Profiles.Trapsin, provider.For(CharacterClass.Assassin));
        Assert.Same(Profiles.AbyssWarlock, provider.For(CharacterClass.Warlock));
        Assert.Equal(("8 (generic)", (CharacterClass)8), (provider.For((CharacterClass)8).Build, provider.For((CharacterClass)8).Class));
    }

    // ---- The game scope ----

    private static ServiceProvider Container(Action<IServiceCollection>? more = null)
    {
        var services = new ServiceCollection().AddCharacterProfiles();
        more?.Invoke(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    private static MainPlayer Player(CharacterClass characterClass, string name = "Tester") =>
        new() { Name = name, Class = characterClass };

    [Fact]
    public async Task A_game_scope_holds_their_class_difficulty_seed_and_profile()
    {
        await using var container = Container();
        var factory = container.GetRequiredService<GameScopeFactory>();
        using var scope = factory.Create(0x1234, Player(CharacterClass.Sorceress, "Fira"), Difficulty.Nightmare);
        Assert.Equal("Fira", scope.Character.Name);
        Assert.Equal(CharacterClass.Sorceress, scope.Character.Class);
        Assert.Equal(Difficulty.Nightmare, scope.Character.Difficulty);
        Assert.Equal(0x1234u, scope.Character.Seed);
        Assert.Same(Profiles.BlizzardSorceress, scope.Profile);
        // The scoped registrations are the scope's character and profile.
        Assert.Same(scope.Character, scope.Services.GetRequiredService<CharacterContext>());
        Assert.Same(Profiles.BlizzardSorceress, scope.Services.GetRequiredService<CharacterProfile>());
    }

    [Fact]
    public async Task Each_game_has_its_own_scope_and_character()
    {
        await using var container = Container(s => s.AddCharacterProfile(Sorceress with { Build = "Test build" }));
        var factory = container.GetRequiredService<GameScopeFactory>();
        using var first = factory.Create(1, Player(CharacterClass.Sorceress), Difficulty.Normal);
        // (Stage 46: a Druid, as the Barbarian has a build of their own since; stage 48: an Assassin, as the Druid has one;
        // stage 49: a Warlock, as the Assassin has one; stage 50: every class has one, the Warlock their Abyss Warlock.)
        using var second = factory.Create(2, Player(CharacterClass.Warlock), Difficulty.Hell);
        Assert.NotSame(first.Character, second.Character);
        Assert.Equal("Test build", first.Profile.Build);
        Assert.Equal(CharacterClass.Warlock, second.Profile.Class);
        Assert.Same(Profiles.AbyssWarlock, second.Profile);
    }

    [Fact]
    public void The_character_is_set_once_and_not_read_before()
    {
        var context = new CharacterContext();
        Assert.False(context.IsSet);
        Assert.Throws<InvalidOperationException>(() => context.Profile);
        context.Set("A", CharacterClass.Sorceress, Difficulty.Normal, 1, Sorceress);
        Assert.True(context.IsSet);
        Assert.Throws<InvalidOperationException>(() => context.Set("B", CharacterClass.Sorceress, Difficulty.Normal, 2, Sorceress));
    }

    [Fact]
    public async Task The_profile_is_not_resolved_outside_a_game_scope()
    {
        await using var container = Container();
        // ValidateScopes: a scoped service from the root provider throws.
        Assert.Throws<InvalidOperationException>(() => container.GetRequiredService<CharacterProfile>());
    }

    private sealed class CapturesTheProfile(CharacterProfile profile)
    {
        public CharacterProfile Profile => profile;
    }

    [Fact]
    public void A_singleton_capturing_the_scoped_profile_fails_the_build()
    {
        // ValidateOnBuild with ValidateScopes: the container refuses a singleton that captures a scoped role.
        Assert.ThrowsAny<Exception>(() => Container(s => s.AddSingleton<CapturesTheProfile>()));
    }
}
