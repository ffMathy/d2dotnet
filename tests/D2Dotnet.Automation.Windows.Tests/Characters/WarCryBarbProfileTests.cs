using D2Dotnet.Data;
using System.Collections.Frozen;
using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Town;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Characters;

/// <summary>
/// Stage 46 of the architecture's migration: <see cref="Profiles.WarCryBarb"/>, the Barbarian's build. Its decisions: melee with
/// Bash, then War Cry once it has its points; the shouts kept up (Battle Command, Battle Orders, Shout); the bind list (Leap
/// with the movement's skills); the Act 1 Fire Rogue, hired from Kashya and told by their arrows; the respec at 31 in Normal
/// and the plan after it; the points as the plan spends them level by level (the game's skill table, the reset at 31); the
/// stats; the belt and the immunity. Leap's own decisions are MovementTests'. The live run is the stage's deferred check.
/// </summary>
public sealed class WarCryBarbProfileTests
{
    private static CharacterProfile Barb => Profiles.WarCryBarb;

    private static MainPlayer Character(int level = 10, AreaId area = AreaId.BloodMoor, params (SkillId Skill, int Points)[] skills) => new()
    {
        Class = CharacterClass.Barbarian,
        IsMainPlayer = true,
        Name = "Ayla",
        Area = area,
        Stats = new StatList([new Stat(StatId.Level, level)]),
        BaseStats = new StatList([new Stat(StatId.Level, level)]),
        Skills = skills.ToFrozenDictionary(s => s.Skill, s => new SkillPoints((ushort)s.Points, 0, 0)),
    };

    // ---- The profile ----

    [Fact]
    public void The_barbarian_plays_the_war_cry_barbarian_marked_as_a_preview()
    {
        Assert.Same(Barb, Profiles.Builtin[CharacterClass.Barbarian]);
        Assert.Same(Barb, CharacterProfileProvider.Default.For(CharacterClass.Barbarian));
        Assert.Same(Barb, CharacterProfileProvider.Default.For(Character(31, skills: [(SkillId.WarCry, 2)])));
        Assert.Equal(("War Cry Barbarian", CharacterClass.Barbarian), (Barb.Build, Barb.Class));
        Assert.True(Barb.Preview);
        Assert.Empty(Barb.Phases);
        Assert.Empty(Barb.Auras);
        Assert.Empty(Barb.Summons);
        Assert.Null(Barb.CorpseFollowUp);
    }

    [Fact]
    public void They_fight_in_melee_with_war_cry_then_bash_and_the_ranged_tactics_are_off()
    {
        Assert.Equal(CombatKind.Melee, Barb.Style.Kind);
        Assert.Equal(3, Barb.Style.AttackRange);
        Assert.False(Barb.Style.MeleeIsFallback);
        Assert.Equal([SkillId.WarCry, SkillId.Bash], Barb.Skills.Attacks);
        Assert.False(new ForCombatKinds(new NoTactic(), CharacterProfileProvider.Default, ForCombatKinds.RangedKinds).AppliesTo(Barb));
        // No two-weapon skill in the table: the gear is one weapon and a shield.
        Assert.DoesNotContain(SkillId.DoubleSwing, Barb.SkillsToBind());
        Assert.DoesNotContain(SkillId.Frenzy, Barb.SkillsToBind());
    }

    [Fact]
    public void The_shouts_are_due_once_they_have_their_points_battle_command_first()
    {
        Assert.Empty(ProfileBuffs.Due(Barb, Character(5, skills: [(SkillId.Bash, 4)]), _ => true));
        Assert.Equal([SkillId.Shout], ProfileBuffs.Due(Barb, Character(15, skills: [(SkillId.Shout, 1)]), _ => true).Select(b => b.Skill));
        var all = Character(31, skills: [(SkillId.Shout, 1), (SkillId.BattleOrders, 8), (SkillId.BattleCommand, 2)]);
        Assert.Equal([SkillId.BattleCommand, SkillId.BattleOrders, SkillId.Shout], ProfileBuffs.Due(Barb, all, _ => true).Select(b => b.Skill));
        Assert.Equal([StateId.BattleCommand, StateId.BattleOrders, StateId.Shout], Barb.Buffs.Select(b => b.State));
        // One that is on them is not cast again; none in town, none without the mana.
        Assert.Equal([SkillId.BattleCommand, SkillId.Shout],
            ProfileBuffs.Due(Barb, all with { States = [StateId.BattleOrders] }, _ => true).Select(b => b.Skill));
        Assert.Empty(ProfileBuffs.Due(Barb, all with { Area = AreaId.RogueEncampment }, _ => true));
        Assert.Empty(ProfileBuffs.Due(Barb, all, _ => false));
    }

    [Fact]
    public void Every_skill_they_cast_is_bound_their_attacks_the_shouts_and_leap()
    {
        Assert.Equal(
            [SkillId.Teleport, SkillId.Leap, SkillId.TomeOfTownPortal, SkillId.WarCry, SkillId.Bash, SkillId.BattleCommand, SkillId.BattleOrders, SkillId.Shout],
            SkillTableAttack.SkillsToBind(Barb, [SkillId.Teleport, SkillId.Leap]));
        // The other builds' lists as before (Leap, which they do not have, is skipped when the keys are bound).
        Assert.Equal(
            [SkillId.TomeOfTownPortal, SkillId.BoneSpear, SkillId.Teeth, SkillId.BoneArmor, SkillId.ClayGolem, SkillId.CorpseExplosion, SkillId.IronMaiden, SkillId.AmplifyDamage],
            SkillTableAttack.SkillsToBind(Profiles.BoneNecro, []));
    }

    [Fact]
    public void They_live_on_mana_takes_an_act_1_fire_rogue_and_leaves_physical_immunes_to_them()
    {
        // War Cry costs mana: two columns of it, as a caster's (run3711, 20 December 2026: Bash at 3 to 11 mana).
        Assert.True(Barb.UsesMana);
        Assert.Equal([PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Mana], Barb.Belt.Columns());
        foreach (var difficulty in Enum.GetValues<Difficulty>())
            Assert.Equal(MercenaryKind.Act1Fire, Barb.Mercenary.For(difficulty));
        Assert.Equal(AreaId.RogueEncampment, Barb.Mercenary.HireIn);
        Assert.Equal(MonsterId.Kashya, D2Dotnet.Data.TownNpcs.Of(Barb.Mercenary.HireIn)?.Hireling);
        Assert.Equal(new ImmunityFallback(Mercenary: true), Barb.Immunity);
        Assert.Empty(Barb.MobilityManaReserve);
        Assert.Empty(Barb.OwnGroundFire);
        // The generic Barbarian's numbers for the gear, kept.
        var old = Profiles.Generic(CharacterClass.Barbarian);
        Assert.Equal((old.LifePerVitality, old.ManaPerEnergy), (Barb.LifePerVitality, Barb.ManaPerEnergy));
        // The other builds keep Greiz's.
        Assert.All(new[] { Profiles.FireSorceress, Profiles.Hammerdin, Profiles.BoneNecro }, p => Assert.Equal(AreaId.LutGholein, p.Mercenary.HireIn));
    }

    // ---- The Fire Rogue ----

    private static Monster Rogue(MonsterId kind = MonsterId.Rogue2) => new()
    {
        Id = new UnitId(9),
        Class = kind,
        Position = new Point(100, 100),
        Stats = new StatList([new Stat(StatId.Life, 100)]),
    };

    private static Missile Arrow(string name, string element, Point at) => new() { Id = new UnitId(50), Name = name, Element = element, Position = at };

    [Fact]
    public void A_rogue_s_kind_is_told_by_the_arrows_they_shoot()
    {
        Assert.True(MercenaryService.IsRogue(MercenaryKind.Act1Fire));
        Assert.False(MercenaryService.IsRogue(MercenaryKind.Act2Defensive));
        Assert.False(MercenaryService.IsRogue(MercenaryKind.Act2Offensive));
        var by = new Point(102, 100);
        Assert.True(MercenaryService.IsRogueKind(Rogue(), [Arrow("firearrow", "fire", by)], MercenaryKind.Act1Fire));
        Assert.False(MercenaryService.IsRogueKind(Rogue(), [Arrow("coldarrow", "cold", by)], MercenaryKind.Act1Fire));
        // Not shooting yet, a plain arrow, or arrows far from them (not theirs): not told.
        Assert.Null(MercenaryService.IsRogueKind(Rogue(), [], MercenaryKind.Act1Fire));
        Assert.Null(MercenaryService.IsRogueKind(Rogue(), [Arrow("arrow", "", by)], MercenaryKind.Act1Fire));
        Assert.Null(MercenaryService.IsRogueKind(Rogue(), [Arrow("firearrow", "fire", new Point(130, 100))], MercenaryKind.Act1Fire));
        // A burning missile that is no arrow (a monster's fire): not theirs.
        Assert.Null(MercenaryService.IsRogueKind(Rogue(), [Arrow("firebolt", "fire", by)], MercenaryKind.Act1Fire));
        // Another act's mercenary is not a Rogue of any kind.
        Assert.False(MercenaryService.IsRogueKind(Rogue(MonsterId.Guard), [Arrow("firearrow", "fire", by)], MercenaryKind.Act1Fire));
    }

    // ---- The respec ----

    [Fact]
    public void The_respec_is_asked_from_31_in_normal_only_the_den_of_evil_asked_last()
    {
        var respec = Barb.Plan!.Respec!;
        Assert.Equal(QuestId.Act1DenOfEvil, respec.Reward);
        Assert.False(respec.Holds(Character(30), Difficulty.Normal));
        Assert.True(respec.Holds(Character(31), Difficulty.Normal));
        Assert.False(respec.Holds(Character(40), Difficulty.Nightmare));
        Assert.False(respec.Holds(Character(70), Difficulty.Hell));

        QuestId? asked = null;
        Assert.False(D2Dotnet.Automation.Activities.RespecActivity.Wanted(Barb, Character(30), Difficulty.Normal, q => (asked = q) is not null));
        Assert.Null(asked);
        Assert.True(D2Dotnet.Automation.Activities.RespecActivity.Wanted(Barb, Character(31), Difficulty.Normal, q => (asked = q) is not null));
        Assert.Equal(QuestId.Act1DenOfEvil, asked);
    }

    [Fact]
    public void Their_points_follow_the_plan_after_the_respec_once_it_was_used()
    {
        var plan = Barb.Plan!;
        var after = plan.AfterRespec!;
        Assert.Same(plan, plan.Current(Difficulty.Normal, _ => false));
        Assert.Same(after, plan.Current(Difficulty.Normal, d => d == Difficulty.Normal));
        Assert.Same(after, plan.Current(Difficulty.Nightmare, _ => false));
    }

    // ---- The points, spent level by level ----

    /// <summary>
    /// A new Barbarian's skill points, one a level, the Den of Evil's at 5, Radament's at 15 and Izual's two at 21, spent at
    /// each level as the plan asks (a point the game refuses, a skill at the most their level allows, waits, as the panel's
    /// click does), then the reset at 31 and the plan after it. Read with the game's skill table (the skills each needs
    /// first, the level each asks).
    /// </summary>
    [GoldenFact]
    public void The_skill_points_go_as_the_guide_levels_them_with_a_weapon_and_a_shield()
    {
        var bot = GoldenServices.At(GoldenMoments.All[0]);
        var data = bot.Get<GameDatabase>();
        var before = CharacterBuild.From(Barb.Plan!);
        var after = CharacterBuild.From(Barb.Plan!.AfterRespec!);
        var character = Character(1);
        var unspent = 0;
        var atLevel = new Dictionary<int, IReadOnlyDictionary<SkillId, SkillPoints>>();
        var left = new Dictionary<int, int>();
        for (var level = 2; level <= 34; level++)
        {
            character = character with { Stats = new StatList([new Stat(StatId.Level, level)]) };
            unspent += level switch { 5 or 15 => 2, 21 => 3, _ => 1 };
            if (level == 31)
            {
                // Akara's reset: every point back (30 levels, the Den of Evil's, Radament's and Izual's two).
                character = character with { Skills = FrozenDictionary<SkillId, SkillPoints>.Empty };
                unspent = 34;
            }

            var build = level >= 31 ? after : before;
            while (unspent > 0 && bot.Points.NextSkill(build, character) is { } skill)
            {
                var points = character.Skills.TryGetValue(skill, out var p) ? p.Level : 0;
                // The game's limit: a skill's level is at most their level less its own, plus one.
                // (The game takes a skill\'s points one a level from its required one: never a point it would refuse.)
                Assert.True(points < level - data.Skills.Find(skill)!.RequiredLevel + 1, $"At level {level} the spender chose a point the game refuses: {skill} at {points}.");
                character = character with { Skills = character.Skills.Append(new(skill, new SkillPoints((ushort)(points + 1), 0, 0))).GroupBy(s => s.Key).ToFrozenDictionary(g => g.Key, g => g.Last().Value) };
                unspent--;
            }

            atLevel[level] = character.Skills;
            left[level] = unspent;
        }

        int At(int level, SkillId skill) => atLevel[level].ContainsKey(skill) ? atLevel[level][skill].Level : 0;

        // Bash from 2, with the Den of Evil's point; the point of 5 waits for Leap at 6.
        Assert.Equal(1, At(2, SkillId.Bash));
        Assert.Equal(4, At(5, SkillId.Bash));
        Assert.Equal(1, left[5]);
        Assert.Equal((1, 5), (At(6, SkillId.Leap), At(6, SkillId.Bash)));
        Assert.Equal(12, At(13, SkillId.Bash));
        // Howl, then Shout and Taunt with Radament's point.
        Assert.Equal(1, At(14, SkillId.Howl));
        Assert.Equal((1, 1), (At(15, SkillId.Shout), At(15, SkillId.Taunt)));
        Assert.Equal(1, At(18, SkillId.BattleCry));
        Assert.Equal(1, At(24, SkillId.BattleOrders));
        Assert.Equal(1, At(25, SkillId.IncreasedSpeed));
        Assert.Equal(20, At(25, SkillId.Bash));
        Assert.Equal(5, At(29, SkillId.BattleOrders));
        Assert.Equal(1, At(30, SkillId.WarCry));
        // No point stands unspent for long before the respec: Bash takes what the plan's skills cannot yet.
        Assert.All(Enumerable.Range(6, 24), level => Assert.Equal(0, left[level]));
        // No two-weapon skill nor mastery.
        Assert.All(new[] { SkillId.DoubleSwing, SkillId.Frenzy, SkillId.DoubleThrow, SkillId.MaceMastery }, s => Assert.Equal(0, At(30, s)));

        // After the reset at 31: War Cry, Battle Orders and Battle Command at their most for 31, Leap, Increased Speed and
        // Natural Resistance with what they need, Bash 1, and the rest into Battle Cry: every point spent.
        Assert.Equal(2, At(31, SkillId.WarCry));
        Assert.Equal(8, At(31, SkillId.BattleOrders));
        Assert.Equal(2, At(31, SkillId.BattleCommand));
        Assert.Equal((1, 1, 1, 1), (At(31, SkillId.Leap), At(31, SkillId.IncreasedSpeed), At(31, SkillId.NaturalResistance), At(31, SkillId.Bash)));
        Assert.True(At(31, SkillId.BattleCry) >= 13);
        Assert.Equal(34, atLevel[31].Values.Sum(p => p.Level));
        Assert.Equal(0, left[31]);
        // Then War Cry a point a level.
        Assert.Equal(5, At(34, SkillId.WarCry));
    }

    [GoldenFact]
    public void Their_stats_go_to_dexterity_at_8_strength_at_11_then_vitality_and_dexterity_at_the_respec()
    {
        var bot = GoldenServices.At(GoldenMoments.All[0]);
        var before = CharacterBuild.From(Barb.Plan!);
        MainPlayer With(int level, int strength, int dexterity) => Character(level) with
        {
            BaseStats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, strength), new Stat(StatId.Dexterity, dexterity), new Stat(StatId.Vitality, 25)]),
            Stats = new StatList([new Stat(StatId.Level, level), new Stat(StatId.Strength, strength)]),
        };
        // Strength past what any gear asks (the cap) where only the plan's own targets are read.
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(before, With(7, 160, 20)));
        Assert.Equal(StatId.Dexterity, bot.Points.NextStat(before, With(8, 160, 20)));
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(before, With(10, 160, 35)));
        Assert.Equal(StatId.Strength, bot.Points.NextStat(before, With(11, 30, 35)));
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(before, With(14, 160, 35)));

        var after = CharacterBuild.From(Barb.Plan!.AfterRespec!);
        Assert.Equal(StatId.Strength, bot.Points.NextStat(after, With(31, 30, 20)));
        Assert.Equal(StatId.Dexterity, bot.Points.NextStat(after, With(31, 160, 20)));
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(after, With(33, 160, 60)));
        Assert.Equal(StatId.Dexterity, bot.Points.NextStat(after, With(34, 160, 60)));
        Assert.Equal(StatId.Dexterity, bot.Points.NextStat(after, With(38, 160, 65)));
        Assert.Equal(StatId.Vitality, bot.Points.NextStat(after, With(40, 160, 70)));
    }

    // ---- The gear ----

    // War Cry is cast, its damage the skill's and not the weapon's: the guides gear them as a caster, faster cast rate to 63 %
    // or 105 % (the Sorceress's breakpoints), Heart of the Oak, Spirit, Arachnid Mesh, Magefist (maxroll.gg's, icy-veins.com's
    // and diablobytes.com's War Cry Barbarian, read 21 December 2026). Their profile uses mana since ed41cec0, which weighs theirs
    // gear so.
    [GoldenFact]
    public void Their_gear_is_weighed_by_war_cry_as_a_caster()
    {
        var needs = GearEvaluator.FromProfiles(GoldenGame.Install!.Data, CharacterProfileProvider.Default).NeedsOf(CharacterClass.Barbarian);
        Assert.True(needs.Caster);
        Assert.Contains(SkillId.WarCry, needs.Skills.Keys);
        Assert.Equal(3, needs.LifePerVitality);
    }

    private sealed class NoTactic : IFightTactic
    {
        public int Order => 0;

        public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) => ValueTask.FromResult(Try(context));

        public TacticResult Try(FightContext context) => TacticResult.Pass;
    }
}
