using D2Dotnet.Game;

namespace D2Dotnet.Automation.Characters;

// Stage 40 of docs/architecture.md (section 6.1): a build as data. The records hold today's tables as they are, not
// yet the kolbot-shaped slots the section sketches: the attack table is today's list strongest first (SkillTableAttack),
// the build plan today's stat targets and skill steps with the Strength that follows the gear (the SampleBot's
// CharacterBuild), the respec today's Energy rule (RespecQuest), the mercenary today's KindFor, the belt today's caster
// layout (ProfileRestockPlan.BeltLayout), the mana kept for the attack after a Teleport today's Fire Ball and Meteor
// (Bot.CanCast), her own fire on the ground today's OwnFire (HazardService, stage 41), the life and mana a point of
// Vitality and Energy gives today's GearEvaluator.NeedsOf numbers, the spares today's ProfileRestockPlan's (stage 42). The slots the other classes need (a pre-attack, a boss skill, phases by level, a respec by level and
// quest) come with the first profile that uses them (stages 43 to 50), so nothing here is a table nobody reads.

/// <summary>How a build fights.</summary>
public enum CombatKind
{
    /// <summary>Casts from afar, with a clear line to the target.</summary>
    Ranged,

    /// <summary>Walks up to the target and swings.</summary>
    Melee,

    /// <summary>Fights through summons.</summary>
    Summoner,

    /// <summary>Lays traps and waits by them.</summary>
    Trapper,

    /// <summary>Casts where she stands, the target brought into the skill's reach (Blessed Hammer).</summary>
    Stationary,
}

/// <summary>How a build stands to fight.</summary>
/// <param name="Kind">Ranged, melee, summoner, trapper or stationary.</param>
/// <param name="CastRange">How far she casts from (subtiles).</param>
/// <param name="MissileHalfWidth">Half the width of her missiles, for a clear line (subtiles).</param>
/// <param name="MeleeIsFallback">True when a swing is only what she does without a castable skill (a caster's staff).</param>
public sealed record CombatStyle(CombatKind Kind, int CastRange, double MissileHalfWidth, bool MeleeIsFallback = false)
{
    // (Stage 43 of docs/architecture.md: section 6.1's AttackRange, the reach of a swing, read by MeleePositioning and
    // MeleeSwing. An init property beside the positional ones, so the profiles of before need no change.)

    /// <summary>How far a swing reaches, in subtiles (a melee build stands this close to hit).</summary>
    public int AttackRange { get; init; } = 3;
}

/// <summary>The attack skills of a build.</summary>
/// <param name="Attacks">The attack skills, strongest first (none: the right skill, else the left one).</param>
public sealed record SkillTable(IReadOnlyList<SkillId> Attacks)
{
    /// <summary>No table: the right skill when it can be paid for, else the left skill.</summary>
    public static SkillTable None { get; } = new([]);

    /// <summary>Every skill of the table.</summary>
    public IEnumerable<SkillId> All => Attacks;
}

/// <summary>A stat raised to a value before the rest of the stats.</summary>
/// <param name="Stat">The stat.</param>
/// <param name="UpTo">The value (hard points) it is raised to.</param>
public sealed record StatTarget(StatId Stat, int UpTo);

/// <summary>A step of the skill plan: the skill raised to a level (hard points).</summary>
/// <param name="Skill">The skill.</param>
/// <param name="Level">The level it is raised to.</param>
public sealed record SkillStep(SkillId Skill, int Level);

/// <summary>
/// The Strength her gear asks for over one difficulty: from <paramref name="From"/> at level
/// <paramref name="FromLevel"/> rising to <paramref name="To"/> at <paramref name="ToLevel"/>.
/// </summary>
/// <param name="Difficulty">The difficulty.</param>
/// <param name="From">The Strength at the start.</param>
/// <param name="To">The Strength at the end.</param>
/// <param name="FromLevel">The level it starts rising from.</param>
/// <param name="ToLevel">The level it is reached at.</param>
public sealed record StrengthRamp(Difficulty Difficulty, int From, int To, int FromLevel, int ToLevel)
{
    /// <summary>The Strength wanted at <paramref name="level"/>.</summary>
    public int At(int level)
    {
        var share = Math.Clamp((level - FromLevel) / (double)(ToLevel - FromLevel), 0, 1);
        return (int)Math.Round(From + (To - From) * share);
    }
}

/// <summary>
/// The reset of points a build asks for: when more than <paramref name="Above"/> hard points are in
/// <paramref name="Stat"/> (points the plan no longer spends there), the reward of <paramref name="Reward"/> is used.
/// </summary>
/// <param name="Reward">The quest whose reward resets the points (the Den of Evil's, Akara's).</param>
/// <param name="Stat">The stat the plan no longer spends on.</param>
/// <param name="Above">The hard points in it from which the reset is worth it.</param>
public sealed record RespecTrigger(QuestId Reward, StatId Stat, int Above);

/// <summary>
/// Where a build spends its points: stats by targets, then the rest into one stat; skills by a plan of steps taken in
/// order (a step whose skill needs others first spends on those).
/// </summary>
/// <param name="Stats">The stats raised first, in order.</param>
/// <param name="RestOfTheStats">Where the other stat points go.</param>
/// <param name="Skills">The skill steps, in order.</param>
public sealed record BuildPlan(IReadOnlyList<StatTarget> Stats, StatId RestOfTheStats, IReadOnlyList<SkillStep> Skills)
{
    /// <summary>
    /// The Strength her gear asks at her stage of the game, by difficulty (the last for a difficulty not listed); none:
    /// no Strength beyond <see cref="Stats"/> and what the worn gear needs.
    /// </summary>
    public IReadOnlyList<StrengthRamp> StrengthGoal { get; init; } = [];

    /// <summary>The most Strength the gear is given (the most a guide asks of the build).</summary>
    public int GearStrengthCap { get; init; } = 156;

    /// <summary>The reset of points the build asks for, or none.</summary>
    public RespecTrigger? Respec { get; init; }

    /// <summary>The Strength <see cref="StrengthGoal"/> asks on <paramref name="difficulty"/> at <paramref name="level"/>, or null without one.</summary>
    public int? StrengthGoalAt(Difficulty difficulty, int level) =>
        StrengthGoal.Count == 0 ? null : (StrengthGoal.FirstOrDefault(r => r.Difficulty == difficulty) ?? StrengthGoal[^1]).At(level);
}

/// <summary>The mercenary a build takes on each difficulty, and the town he is hired in.</summary>
/// <param name="Normal">In Normal.</param>
/// <param name="Nightmare">In Nightmare.</param>
/// <param name="Hell">In Hell.</param>
/// <param name="HireIn">The town of his hirer.</param>
public sealed record MercenaryPlan(MercenaryKind Normal, MercenaryKind Nightmare, MercenaryKind Hell, AreaId HireIn)
{
    /// <summary>The kind on <paramref name="difficulty"/>.</summary>
    public MercenaryKind For(Difficulty difficulty) => difficulty switch
    {
        Difficulty.Hell => Hell,
        Difficulty.Nightmare => Nightmare,
        _ => Normal,
    };
}

/// <summary>What the belt's four columns hold when nothing special lies ahead, and the potions carried beside it.</summary>
/// <param name="HealingColumns">Columns of healing potions (the first ones).</param>
/// <param name="ManaColumns">Columns of mana potions.</param>
/// <param name="RejuvenationColumns">Columns of rejuvenation potions.</param>
public sealed record BeltLayout(int HealingColumns, int ManaColumns, int RejuvenationColumns)
{
    // (Stage 42 of docs/architecture.md: the spares of ProfileRestockPlan's SpareHealing and SpareMana, the same numbers
    // for every class, as before.)

    /// <summary>How many healing potions to carry in the inventory besides the belt.</summary>
    public int SpareHealing { get; init; } = 6;

    /// <summary>
    /// How many mana potions to carry in the inventory besides the belt (bought for a build that lives on mana, kept by
    /// every build when selling). (5 were drunk before the last of the three Ancients, who are whole again once she
    /// leaves for more.)
    /// </summary>
    public int SpareMana { get; init; } = 14;

    /// <summary>The columns' potions, left to right.</summary>
    public IReadOnlyList<PotionType> Columns() =>
    [
        .. Enumerable.Repeat(PotionType.Healing, HealingColumns),
        .. Enumerable.Repeat(PotionType.Mana, ManaColumns),
        .. Enumerable.Repeat(PotionType.Rejuvenation, RejuvenationColumns),
    ];
}

/// <summary>A buff kept up: cast on herself when its state is missing, from a level on.</summary>
/// <param name="Skill">The skill cast.</param>
/// <param name="State">The state it puts on her.</param>
/// <param name="From">The level from which it is cast.</param>
public sealed record BuffSpec(SkillId Skill, StateId State, int From = 1);

/// <summary>A summon kept up: cast again while fewer than <paramref name="Count"/> stand, from a level on.</summary>
/// <param name="Skill">The skill cast.</param>
/// <param name="Count">How many are kept.</param>
/// <param name="From">The level from which it is cast.</param>
public sealed record SummonSpec(SkillId Skill, int Count = 1, int From = 1)
{
    /// <summary>
    /// The monsters the skill brings (monstats.txt's classes, as skills.txt's <c>summon</c> column names them: Clay Golem's
    /// <see cref="MonsterId.ClayGolem"/>), by which hers are told and counted. (Stage 43.)
    /// </summary>
    public IReadOnlyList<MonsterId> Units { get; init; } = [];
}

/// <summary>
/// What a build does with a monster none of its attacks hurts (section 5.3's order: a secondary skill, a curse that breaks
/// the immunity, the mercenary, skip).
/// </summary>
/// <param name="Secondary">A skill of another element cast at it instead, or none.</param>
/// <param name="Curses">Curses that bring its resistance under 100 (Lower Resist, Amplify Damage), cast on it once a fight.</param>
/// <param name="Mercenary">True when it is left to the mercenary (she goes on, he kills it); else, with nothing of the above to cast, it is left alone (what every build did before stage 43).</param>
public sealed record ImmunityFallback(SkillId? Secondary = null, IReadOnlyList<SkillId>? Curses = null, bool Mercenary = false)
{
    /// <summary>Left alone: the fight ends ("immune to every attack"), as before.</summary>
    public static ImmunityFallback Default { get; } = new();
}

/// <summary>A build as data (docs/architecture.md, section 6.1). The default roles read it; only unusual mechanics need code.</summary>
public sealed record CharacterProfile
{
    /// <summary>The class played.</summary>
    public required CharacterClass Class { get; init; }

    /// <summary>The build's name, as a player says it ("Fire Sorceress").</summary>
    public required string Build { get; init; }

    /// <summary>How she stands to fight.</summary>
    public required CombatStyle Style { get; init; }

    /// <summary>Her attack skills.</summary>
    public required SkillTable Skills { get; init; }

    /// <summary>Where her points go; null: they are left unspent (a class nobody wrote a build for).</summary>
    public BuildPlan? Plan { get; init; }

    /// <summary>The buffs she keeps up.</summary>
    public IReadOnlyList<BuffSpec> Buffs { get; init; } = [];

    /// <summary>The summons she keeps up.</summary>
    public IReadOnlyList<SummonSpec> Summons { get; init; } = [];

    /// <summary>Her mercenary.</summary>
    public required MercenaryPlan Mercenary { get; init; }

    /// <summary>Her belt.</summary>
    public required BeltLayout Belt { get; init; }

    /// <summary>
    /// True for a build that lives on mana (the one caster flag): her gear weighs cast rate and mana, the belt keeps two
    /// mana columns and spares of it are bought, mana is drunk before healing while life holds, and out of it she waits
    /// or leaves.
    /// </summary>
    public bool UsesMana { get; init; }

    /// <summary>Life a point of Vitality gives her, as her gear is weighed.</summary>
    public double LifePerVitality { get; init; } = 2;

    /// <summary>Mana a point of Energy gives her, as her gear is weighed.</summary>
    public double ManaPerEnergy { get; init; } = 2;

    /// <summary>The skills whose mana a Teleport leaves for the fight after it (unless fleeing).</summary>
    public IReadOnlyList<SkillId> MobilityManaReserve { get; init; } = [];

    /// <summary>
    /// The missiles (missiles.txt names) her own skills leave burning on the ground, which do not hurt her: left out of
    /// the fire she steps out of.
    /// </summary>
    public IReadOnlyList<string> OwnGroundFire { get; init; } = [];

    /// <summary>What she does with a monster none of her attacks hurts (left alone by default, as before).</summary>
    public ImmunityFallback Immunity { get; init; } = ImmunityFallback.Default;

    /// <summary>Every skill the build casts, to bind to keys.</summary>
    public IEnumerable<SkillId> SkillsToBind() =>
        Skills.All.Concat(Buffs.Select(b => b.Skill)).Concat(Summons.Select(s => s.Skill));
}
