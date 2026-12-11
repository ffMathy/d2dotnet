using D2Dotnet.Game;

namespace D2Dotnet.Automation.Characters;

// Stage 40 of docs/architecture.md (section 6.1): a build as data. The records hold today's tables as they are, not
// yet the kolbot-shaped slots the section sketches: the attack table is today's list strongest first (SkillTableAttack),
// the build plan today's stat targets and skill steps with the Strength that follows the gear (the SampleBot's
// CharacterBuild), the respec today's Energy rule (RespecQuest), the mercenary today's KindFor, the belt today's caster
// layout (ProfileRestockPlan.BeltLayout), the mana kept for the attack after a Teleport today's Fire Ball and Meteor
// (Bot.CanCast), her own fire on the ground today's OwnFire (HazardService, stage 41). The slots the other classes need (a pre-attack, a boss skill, phases by level, a respec by level and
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
public sealed record CombatStyle(CombatKind Kind, int CastRange, double MissileHalfWidth, bool MeleeIsFallback = false);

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

/// <summary>What the belt's four columns hold when nothing special lies ahead.</summary>
/// <param name="HealingColumns">Columns of healing potions (the first ones).</param>
/// <param name="ManaColumns">Columns of mana potions.</param>
/// <param name="RejuvenationColumns">Columns of rejuvenation potions.</param>
public sealed record BeltLayout(int HealingColumns, int ManaColumns, int RejuvenationColumns)
{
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
public sealed record SummonSpec(SkillId Skill, int Count = 1, int From = 1);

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

    /// <summary>True for a build that lives on mana (the one caster flag).</summary>
    public bool UsesMana { get; init; }

    /// <summary>The skills whose mana a Teleport leaves for the fight after it (unless fleeing).</summary>
    public IReadOnlyList<SkillId> MobilityManaReserve { get; init; } = [];

    /// <summary>
    /// The missiles (missiles.txt names) her own skills leave burning on the ground, which do not hurt her: left out of
    /// the fire she steps out of.
    /// </summary>
    public IReadOnlyList<string> OwnGroundFire { get; init; } = [];

    /// <summary>Every skill the build casts, to bind to keys.</summary>
    public IEnumerable<SkillId> SkillsToBind() =>
        Skills.All.Concat(Buffs.Select(b => b.Skill)).Concat(Summons.Select(s => s.Skill));
}
