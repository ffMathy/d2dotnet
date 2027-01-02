using D2Dotnet.Game;

namespace D2Dotnet.Automation.Characters;

// Stage 40 of the architecture's migration (.claude/rules/class-profiles.md): a build as data. The records hold today's tables as they are, not
// yet the kolbot-shaped slots the section sketches: the attack table is today's list strongest first (SkillTableAttack),
// the build plan today's stat targets and skill steps with the Strength that follows the gear (the library's Build.
// CharacterBuild since stage 69), the respec today's Energy rule (RespecQuest), the mercenary today's KindFor, the belt today's caster
// layout (ProfileRestockPlan.BeltLayout), the mana kept for the attack after a Teleport today's Fire Ball and Meteor
// (Bot.CanCast), their own fire on the ground today's OwnFire (HazardService, stage 41), the life and mana a point of
// Vitality and Energy gives today's GearEvaluator.NeedsOf numbers, the spares today's ProfileRestockPlan's (stage 42). The slots the other classes need (phases by level, a respec by level and
// quest...) came with the first profile that uses them (stages 43 to 50), so nothing here is a table nobody reads.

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

    /// <summary>Casts where the character stands, the target brought into the skill's reach (Blessed Hammer).</summary>
    Stationary,
}

/// <summary>How a build stands to fight.</summary>
/// <param name="Kind">Ranged, melee, summoner, trapper or stationary.</param>
/// <param name="CastRange">How far the character casts from (subtiles).</param>
/// <param name="MissileHalfWidth">Half the width of their missiles, for a clear line (subtiles).</param>
/// <param name="MeleeIsFallback">True when a swing is only what the character does without a castable skill (a caster's staff, a War Cry Barbarian's wand).</param>
public sealed record CombatStyle(CombatKind Kind, int CastRange, double MissileHalfWidth, bool MeleeIsFallback = false)
{
    // (Stage 43 of the architecture's migration: section 6.1's AttackRange, the reach of a swing, read by MeleePositioning and
    // MeleeSwing. An init property beside the positional ones, so the profiles of before need no change.)

    /// <summary>True for a build that keeps away from those who swing.</summary>
    internal bool FightsFromAfar => Kind is CombatKind.Ranged or CombatKind.Summoner or CombatKind.Trapper;

    /// <summary>
    /// True when their weapon fights on <paramref name="difficulty"/> without their skills: a build's that swings always, one whose
    /// swing is a fallback (a caster's staff or dagger, a War Cry Barbarian's wand: <see cref="MeleeIsFallback"/>) in Normal only; past it the monsters outlast a swing of theirs while
    /// their packs close in (Burning Dead Mages in Nightmare's sewers: 65% to dead in one read).
    /// </summary>
    /// <param name="difficulty">The game's difficulty; null: not known yet, taken as past Normal.</param>
    public bool SwingsWithoutSkills(Difficulty? difficulty) => MeleeIsFallback ? difficulty == Difficulty.Normal : Kind == CombatKind.Melee;

    /// <summary>How far a swing reaches, in subtiles (a melee build stands this close to hit).</summary>
    public int AttackRange { get; init; } = 3;

    // (Stage 49 of the architecture's migration: the trap Assassin's two Wake of Fire traps before their sentries' five.)

    /// <summary>
    /// How many traps a trapper lays at one spot (5, the game's cap, by default; the trap Assassin's Wake of Fire phase lays
    /// 2 and throws Fire Blast while they burn).
    /// </summary>
    public int Traps { get; init; } = 5;
}

/// <summary>The attack skills of a build.</summary>
/// <param name="Attacks">The attack skills, strongest first (none: the right skill, else the left one).</param>
public sealed record SkillTable(IReadOnlyList<SkillId> Attacks)
{
    /// <summary>No table: the right skill when it can be paid for, else the left skill.</summary>
    public static SkillTable None { get; } = new([]);

    /// <summary>
    /// The attacks of the table the character plays with, given their points in each: those with at least 4 points, or as many as the
    /// one the character has most in, strongest first. A point on the way to another skill is no attack: Sereth, an Amazon of level 6
    /// with Fire Arrow 4 and Poison Javelin 1, plays Fire Arrow, and the weapon wanted is its bow, not javelins (run3730,
    /// 20 December 2026). The one answer, asked by the attack's choice and by the weapon wanted.
    /// </summary>
    /// <param name="points">Their points in a skill (0 for none).</param>
    public IReadOnlyList<SkillId> Played(Func<SkillId, int> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        var most = Attacks.Select(points).DefaultIfEmpty(0).Max();
        return most <= 0 ? [] : [.. Attacks.Where(s => Ready(s, points(s), most))];
    }

    /// <summary>
    /// Attacks played from their first point, whatever the points in the others: a swing whose damage is the weapon's and the
    /// aura's, not its own points' (Zeal, whose one point is two swings where Sacrifice is one).
    /// </summary>
    public IReadOnlyList<SkillId> FromOnePoint { get; init; } = [];

    /// <summary>
    /// Whether <paramref name="points"/> in <paramref name="skill"/> make it an attack the character plays with: 4, or as many as the one
    /// they have <paramref name="most"/> in, or one for those of <see cref="FromOnePoint"/>.
    /// </summary>
    public bool Ready(SkillId skill, int points, int most) => points > 0 && (points >= Math.Min(4, most) || FromOnePoint.Contains(skill));

    /// <summary>
    /// Attacks of another element kept for the monsters none of <see cref="Attacks"/> hurts, strongest first: a point in one is
    /// enough to finish what is immune to the rest, and too weak for anything else. None: such a monster is their
    /// <see cref="CharacterProfile.Immunity"/>'s.
    /// </summary>
    public IReadOnlyList<SkillId> Reserve { get; init; } = [];

    /// <summary>The points of their own an attack of <see cref="Reserve"/> has to have before it is one; fewer would only keep the character beside what they cannot kill.</summary>
    public int ReserveFrom { get; init; } = 1;

    /// <summary>The attacks of <see cref="Reserve"/> the character has, given their points in each.</summary>
    /// <param name="points">Their points in a skill (0 for none).</param>
    public IEnumerable<SkillId> InReserve(Func<SkillId, int> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        return Reserve.Where(s => points(s) >= Math.Max(1, ReserveFrom));
    }

    /// <summary>
    /// For a build that fights from afar: the hand-to-hand skills it strikes with, strongest first, at a monster already within its
    /// <see cref="CombatStyle.AttackRange"/> with no pack round it (a javelin Amazon's Charged Strike). It never walks up to one for them. None: it casts at
    /// arm's length as from afar.
    /// </summary>
    public IReadOnlyList<SkillId> Strikes { get; init; } = [];

    /// <summary>Every skill of the table.</summary>
    public IEnumerable<SkillId> All => Attacks.Concat(Reserve).Concat(Strikes);

    /// <summary>
    /// For a build whose attacks are weighed against each other: how many times its damage a cast of each skill deals to one
    /// target (a Frozen Orb's bolts; 1 for a skill not listed). With any, the attack at a target is the one that does most to it,
    /// by the points in it, its synergies and mastery and what the target resists, not the first of <see cref="Attacks"/> with
    /// 4 points. None: the order alone.
    /// </summary>
    public IReadOnlyDictionary<SkillId, double> HitsPerCast { get; init; } = System.Collections.Frozen.FrozenDictionary<SkillId, double>.Empty;
}

/// <summary>A stat raised to a value before the rest of the stats.</summary>
/// <param name="Stat">The stat.</param>
/// <param name="UpTo">The value (hard points) it is raised to.</param>
public sealed record StatTarget(StatId Stat, int UpTo)
{
    // (Stage 44 of the architecture's migration: the Hammerdin's Energy at levels 12 and 13, for Zeal's and Charge's mana.)

    /// <summary>The level from which the target is spent on (before it, the points go on to the next ones).</summary>
    public int FromLevel { get; init; } = 1;
}

/// <summary>A step of the skill plan: the skill raised to a level (hard points).</summary>
/// <param name="Skill">The skill.</param>
/// <param name="Level">The level it is raised to.</param>
public sealed record SkillStep(SkillId Skill, int Level)
{
    // (Stage 44 of the architecture's migration: section 6.1's "save" entry, so two skills arrive together: the Hammerdin's
    // points of levels 10 and 11 kept for Zeal and Charge at 12.)

    /// <summary>
    /// True when the points wait for this step while its skill cannot take one yet (their level is under the skill's), instead
    /// of going on to the steps after it.
    /// </summary>
    public bool SavePoints { get; init; }
}

/// <summary>
/// The Strength their gear asks for over one difficulty: from <paramref name="From"/> at level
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
/// <param name="Stat">The stat the plan no longer spends on (none: no stat rule, see <see cref="AtLevel"/>).</param>
/// <param name="Above">The hard points in it from which the reset is worth it.</param>
public sealed record RespecTrigger(QuestId Reward, StatId? Stat, int Above)
{
    // (Stage 44 of the architecture's migration, .claude/rules/class-profiles.md's RespecTrigger(Level, Difficulty): the Hammerdin's respec at 19 in
    // Normal, from the leveling skills to the hammers. Init properties beside the Sorceress's stat rule, which is unchanged.)

    /// <summary>The level from which the reset is asked for (none: any level).</summary>
    public int? AtLevel { get; init; }

    /// <summary>The only difficulty the reset is asked for on (none: each difficulty, once).</summary>
    public Difficulty? OnlyOn { get; init; }

    /// <summary>
    /// True when the trigger's own rules hold for <paramref name="player"/> on <paramref name="difficulty"/>: the stat past
    /// its mark, their level reached, the difficulty the one asked (each rule there is). The reward's quest is not asked here.
    /// </summary>
    public bool Holds(MainPlayer player, Difficulty difficulty)
    {
        ArgumentNullException.ThrowIfNull(player);
        return (Stat is not { } stat || (player.BaseStats.GetValue(stat) ?? 0) > Above)
               && (AtLevel is not { } level || player.Level >= level)
               && (OnlyOn is not { } only || only == difficulty);
    }
}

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
    /// The Strength their gear asks at their stage of the game, by difficulty (the last for a difficulty not listed); none:
    /// no Strength beyond <see cref="Stats"/> and what the worn gear needs.
    /// </summary>
    public IReadOnlyList<StrengthRamp> StrengthGoal { get; init; } = [];

    /// <summary>The most Strength the gear is given (the most a guide asks of the build).</summary>
    public int GearStrengthCap { get; init; } = 156;

    /// <summary>
    /// The difficulty from which Dexterity is raised until the shield stops three blows in four, the most the game allows (none: Dexterity for
    /// their gear alone).
    /// </summary>
    public Difficulty? FullBlockFrom { get; init; }

    /// <summary>The reset of points the build asks for, or none.</summary>
    public RespecTrigger? Respec { get; init; }

    /// <summary>
    /// The plan their points are spent by once the reset of <see cref="Respec"/> was used (none: this plan all along). (Stage
    /// 44 of the architecture's migration: section 6.1's After, the Hammerdin's hammers after their leveling skills.)
    /// </summary>
    public BuildPlan? AfterRespec { get; init; }

    /// <summary>
    /// The plan in force on <paramref name="played"/>: <see cref="AfterRespec"/> once the reset was used (on its only
    /// difficulty, or a later one; else on the one played), else this one.
    /// </summary>
    /// <param name="played">The difficulty played.</param>
    /// <param name="respecUsed">Whether the reset was used on a difficulty.</param>
    public BuildPlan Current(Difficulty played, Func<Difficulty, bool> respecUsed)
    {
        ArgumentNullException.ThrowIfNull(respecUsed);
        if (AfterRespec is not { } after || Respec is not { } respec)
            return this;
        var used = respec.OnlyOn is { } only ? played > only || respecUsed(only) : respecUsed(played);
        return used ? after : this;
    }

    // So many points in a skill that only the plan after the reset raises are no slip.
    private const int NoSlip = 5;

    /// <summary>
    /// Whether <paramref name="player"/>'s points lie as <see cref="AfterRespec"/> has them already: five or more in a skill this plan never raises.
    /// The reset the build asks for is behind them then, whatever the game says of it: one offered again is kept, not spent on the same points.
    /// </summary>
    /// <param name="player">The character.</param>
    // (Sereth's Nightmare reset, given back on the user's wish with their javelins' points in place: the build would have taken it again on the first
    // errand to a shop of Nightmare; 28 December 2026.)
    public bool IsPastRespec(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return AfterRespec?.Skills.Any(s => s.Level >= NoSlip && Skills.All(b => b.Skill != s.Skill)
            && player.Skills.TryGetValue(s.Skill, out var points) && points.Learned >= NoSlip) == true;
    }

    /// <summary>
    /// True when their gear is weighed for this plan until the reset's difficulty is reached, where the difficulties before it
    /// are played with it: gear for the points to come would cost the fights of now. False: for <see cref="AfterRespec"/> from
    /// the start, where the reset comes soon.
    /// </summary>
    public bool GearUntilRespec { get; init; }

    /// <summary>The plan their gear is weighed for on <paramref name="played"/> (<see cref="GearUntilRespec"/>).</summary>
    /// <param name="played">The difficulty played.</param>
    public BuildPlan ForGear(Difficulty played) => AfterRespec is { } after && !(GearUntilRespec && Respec?.OnlyOn is { } only && played < only) ? after : this;

    /// <summary>
    /// The Strength <see cref="StrengthGoal"/> asks on <paramref name="difficulty"/> at <paramref name="level"/>: its ramp for
    /// that difficulty, the last one on a later difficulty than any listed; null without one, or on a difficulty before them all.
    /// </summary>
    // (Before the first one listed, none: Hell's ramp asked 85 Strength of Kessra at 24 in Normal, after the Trap Assassin's
    // reset moved there, and took 37 points off their life and mana; run3822 23:04, 21 December 2026.)
    public int? StrengthGoalAt(Difficulty difficulty, int level) =>
        (StrengthGoal.FirstOrDefault(r => r.Difficulty == difficulty)
         ?? (StrengthGoal.Count > 0 && difficulty > StrengthGoal.Max(r => r.Difficulty) ? StrengthGoal[^1] : null))?.At(level);
}

/// <summary>The mercenary a build takes on each difficulty, and the town they are hired in.</summary>
/// <param name="Normal">In Normal.</param>
/// <param name="Nightmare">In Nightmare.</param>
/// <param name="Hell">In Hell.</param>
/// <param name="HireIn">The town of their hirer.</param>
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
    // (Stage 42 of the architecture's migration: the spares of ProfileRestockPlan's SpareHealing and SpareMana, the same numbers
    // for every class, as before.)

    /// <summary>How many healing potions to carry in the inventory besides the belt: none, the belt is filled at every town visit.</summary>
    public int SpareHealing { get; init; }

    /// <summary>
    /// How many mana potions to carry in the inventory besides the belt (bought for a build that lives on mana, kept by
    /// every build when selling): none, the belt is filled at every town visit.
    /// </summary>
    public int SpareMana { get; init; }

    /// <summary>The columns' potions, left to right.</summary>
    public IReadOnlyList<PotionType> Columns() =>
    [
        .. Enumerable.Repeat(PotionType.Healing, HealingColumns),
        .. Enumerable.Repeat(PotionType.Mana, ManaColumns),
        .. Enumerable.Repeat(PotionType.Rejuvenation, RejuvenationColumns),
    ];
}

/// <summary>A buff kept up: cast on themselves when its state is missing, from a level on.</summary>
/// <param name="Skill">The skill cast.</param>
/// <param name="State">The state it puts on them.</param>
/// <param name="From">The level from which it is cast.</param>
public sealed record BuffSpec(SkillId Skill, StateId State, int From = 1)
{
    /// <summary>
    /// The stats that hold what a buff that soaks damage has left and what it began with (skills.txt's aurastat columns: Bone Armor's
    /// and Cyclone Armor's <see cref="StatId.BoneArmor"/> and <see cref="StatId.BoneArmorMax"/>); null for one that only lasts.
    /// </summary>
    // (Cast again before all of it is soaked up, not only once the state is gone: Osmund fought Duriel with Bone Armor "on" and nothing left of it, 77 % to
    // 34 % of their life in 2 s, run3909 10:51:18, 23 December 2026.)
    public (StatId Left, StatId Full)? Soaks { get; init; }

    /// <summary>Cast in a fight too when it is not on them: one worth an attack's time (Battle Orders' life, Holy Shield's block, Burst of Speed's faster traps).</summary>
    // (A boss outlives it: Battle Orders lasts one to three minutes, and was put back only once the character walked on.)
    public bool InFight { get; init; }

    /// <summary>The buff that takes this one's place once the character has a point in it, as the two cannot stand together (Fade for Burst of Speed); null: none.</summary>
    public SkillId? Until { get; init; }

    /// <summary>Put on for a run past what stands about, in the place of the one that has taken its own (<see cref="Until"/>), which goes back on for the next fight: speed counts for more there.</summary>
    // (Kessra ran the River of Flame at 85 % of a run's speed, its Pit Lords and Urdars coming 9.4 a second beside them: driven out of it eight times within 300 steps, run4473-4474,
    // 29 and 30 December 2026. "Burst of Speed ... keep it up at all times while farming. Swap to Fade when facing dangerous content": DiabloBytes' Trapsin guide.)
    public bool ForRuns { get; init; }

    /// <summary>True when <paramref name="player"/> has a point in the buff that takes this one's place.</summary>
    internal bool IsReplacedFor(D2Dotnet.Game.MainPlayer player) => Until is { } later && player.Skills.TryGetValue(later, out var points) && points.Learned > 0;

    /// <summary>True when the buff is on <paramref name="player"/>, with more than <paramref name="least"/> (0 to 1) of what it soaks left.</summary>
    /// <param name="player">The character.</param>
    /// <param name="least">The part that must be left, of a buff that soaks damage.</param>
    public bool IsUpOn(D2Dotnet.Game.MainPlayer player, double least = 0)
    {
        ArgumentNullException.ThrowIfNull(player);
        return player.HasState(State) && (Soaks is not { } soaks || (player.GetStat(soaks.Left) ?? 0) > least * (player.GetStat(soaks.Full) ?? 0));
    }
}

/// <summary>A summon kept up: cast again while fewer than <paramref name="Count"/> stand, from a level on.</summary>
/// <param name="Skill">The skill cast.</param>
/// <param name="Count">How many are kept, at most one for each level the skill works at.</param>
/// <param name="From">The level from which it is cast.</param>
public sealed record SummonSpec(SkillId Skill, int Count = 1, int From = 1)
{
    /// <summary>This summon cast with the first of its skills that <paramref name="player"/> has points in; null when there is none.</summary>
    internal SummonSpec? AsLearned(D2Dotnet.Game.MainPlayer player)
    {
        foreach (var skill in AllSkills)
        {
            if (player.Skills.TryGetValue(skill, out var points) && points.Learned > 0)
                return skill == Skill && OrElse.Count == 0 ? this : this with { Skill = skill, OrElse = [] };
        }

        return null;
    }

    /// <summary>
    /// The monsters the skill brings (monstats.txt's classes, as skills.txt's <c>summon</c> column names them: Clay Golem's
    /// <see cref="MonsterId.ClayGolem"/>), by which theirs are told and counted. (Stage 43.)
    /// </summary>
    public IReadOnlyList<MonsterId> Units { get; init; } = [];

    // (Stage 50 of the architecture's migration: the Warlock's demons. Summon Goatman, Summon Tainted and Summon Defiler share
    // skills.txt's pettype "demon", whose petmax is 1 until Demonic Mastery's fifth point: a second demon sends the first
    // away, so the three are one summon kept up with the best the character has, not three.)

    /// <summary>
    /// Skills cast instead of <see cref="Skill"/>, in order, when the character has no points in it (the Warlock's Summon Tainted, then
    /// Summon Goatman, for Summon Defiler): summons the game keeps a shared count of. <see cref="Units"/> holds what each
    /// brings, all counted together. None: the skill alone.
    /// </summary>
    public IReadOnlyList<SkillId> OrElse { get; init; } = [];

    /// <summary>
    /// True for a summon that takes a boss's blows for the character, of which the game keeps one (skills.txt's <c>petmax</c>): it is cast
    /// right beside the boss whenever none stands there (<see cref="Combat.SummonAtTheBoss"/>).
    /// </summary>
    public bool Shields { get; init; }

    /// <summary>True for a summon worth an attack's time in a fight: called again there too once it has died (the Oak Sage's life), not only when nothing is near.</summary>
    // (The Oak Sage dead as eight Dark Archers shot, 779 life instead of 1,091 for the whole of the fight, and the game left at 47 %; run4319 06:32:28-06:32:46,
    // 28 December 2026. Maxroll's Wind Druid calls it again whenever it dies.)
    public bool InFight { get; init; }

    /// <summary>The skill and the ones cast instead of it, in order.</summary>
    public IEnumerable<SkillId> AllSkills => OrElse.Prepend(Skill);
}

/// <summary>
/// What a build does with a monster none of its attacks hurts (section 5.3's order: a secondary skill, a curse that breaks
/// the immunity, the mercenary, skip).
/// </summary>
/// <param name="Secondary">A skill of another element cast at it instead, or none.</param>
/// <param name="Curses">Curses that bring its resistance under 100 (Lower Resist, Amplify Damage), cast on it once a fight.</param>
/// <param name="Mercenary">True when it is left to the mercenary (the character goes on, they kill it); else, with nothing of the above to cast, it is left alone (what every build did before stage 43).</param>
public sealed record ImmunityFallback(SkillId? Secondary = null, IReadOnlyList<SkillId>? Curses = null, bool Mercenary = false)
{
    // (Stage 45 of the architecture's migration: section 5.9's "Corpse Explosion (magic immunes)" for the Bone Necromancer, whose
    // Teeth and Bone Spear are magic. An init property beside the positional ones, so the profiles of before need no change.)

    /// <summary>
    /// A skill cast at a corpse beside it, not at it (the Necromancer's Corpse Explosion: the blast, half physical and half
    /// fire, hurts what their attacks do not), tried after <see cref="Secondary"/> and before the curses; none: no such skill.
    /// </summary>
    public SkillId? AtCorpse { get; init; }

    /// <summary>Every skill this fallback casts (to bind to keys): the secondary skill, the one cast at a corpse, the curses.</summary>
    public IEnumerable<SkillId> Skills =>
        new[] { Secondary, AtCorpse }.OfType<SkillId>().Concat(Curses ?? []);

    /// <summary>Left alone: the fight ends ("immune to every attack"), as before.</summary>
    public static ImmunityFallback Default { get; } = new();
}

/// <summary>
/// A later stage of a build's fighting: from the time the character has points in <paramref name="When"/>, the character stands and attacks
/// as given (the Hammerdin's hammers after their respec, standing where they spiral, instead of Zeal's swings).
/// </summary>
/// <param name="When">The skill whose points start the stage.</param>
/// <param name="Style">How the character stands to fight in it.</param>
/// <param name="Skills">Their attack skills in it.</param>
public sealed record CombatPhase(SkillId When, CombatStyle Style, SkillTable Skills)
{
    /// <summary>The spells a hop leaves the mana for in it (null: the profile's <see cref="CharacterProfile.MobilityManaReserve"/> all the same).</summary>
    public IReadOnlyList<SkillId>? MobilityManaReserve { get; init; }
}

/// <summary>A build as data (.claude/rules/class-profiles.md). The default roles read it; only unusual mechanics need code.</summary>
public sealed record CharacterProfile
{
    /// <summary>The class played.</summary>
    public required CharacterClass Class { get; init; }

    /// <summary>The build's name, as a player says it ("Fire Sorceress").</summary>
    public required string Build { get; init; }

    /// <summary>How the character stands to fight.</summary>
    public required CombatStyle Style { get; init; }

    /// <summary>Their attack skills.</summary>
    public required SkillTable Skills { get; init; }

    /// <summary>Where their points go; null: they are left unspent (a class nobody wrote a build for).</summary>
    public BuildPlan? Plan { get; init; }

    /// <summary>The buffs the character keeps up.</summary>
    public IReadOnlyList<BuffSpec> Buffs { get; init; } = [];

    /// <summary>The curse (or a shout that weakens, as Battle Cry) kept on a named monster or an act boss while it is fought (<see cref="Combat.CurseTheBoss"/>), with the state it puts on it; none: no such curse.</summary>
    public BuffSpec? BossCurse { get; init; }

    /// <summary>The stun cast at a crowd that hems the character in (<see cref="Combat.StunTheCrowd"/>), with the state it puts on them; none: no such stun.</summary>
    public BuffSpec? CrowdStun { get; init; }

    /// <summary>The blinding cast at many monsters that shoot or come from beyond arm's length (<see cref="Combat.BlindTheCrowd"/>), with the state it puts on them; none: no such skill.</summary>
    public BuffSpec? CrowdBlind { get; init; }

    /// <summary>The ring of walls cast round a named monster's pack as it runs up (<see cref="Combat.WallThePack"/>); none: no such skill.</summary>
    public SkillId? PackWall { get; init; }

    /// <summary>The skill that throws back a monster that stands in the way and that nothing of the character's hurts (<see cref="Combat.PushAside"/>); none: no such skill.</summary>
    public SkillId? PushAside { get; init; }

    /// <summary>The summons the character keeps up.</summary>
    public IReadOnlyList<SummonSpec> Summons { get; init; } = [];

    /// <summary>The summon <paramref name="player"/> puts beside a foe to hold it: the first that shields of which the character has the skill; null: none.</summary>
    internal SummonSpec? ShieldOf(D2Dotnet.Game.MainPlayer player) =>
        Summons.Where(s => s.Shields && player.Level >= s.From).Select(s => s.AsLearned(player)).FirstOrDefault(s => s is not null);

    /// <summary>Their mercenary.</summary>
    public required MercenaryPlan Mercenary { get; init; }

    /// <summary>Their belt.</summary>
    public required BeltLayout Belt { get; init; }

    /// <summary>
    /// True for a build that lives on mana (the one caster flag): their gear weighs cast rate and mana, the belt keeps two
    /// mana columns and spares of it are bought, mana is drunk before healing while life holds, and out of it the character waits
    /// or leaves.
    /// </summary>
    public bool UsesMana { get; init; }

    /// <summary>What the class can hold in its two hands besides a weapon and a shield, or one two-handed weapon.</summary>
    public HandRules Hands { get; init; } = HandRules.Usual;

    /// <summary>Life a point of Vitality gives them, as their gear is weighed.</summary>
    public double LifePerVitality { get; init; } = 2;

    /// <summary>Mana a point of Energy gives them, as their gear is weighed.</summary>
    public double ManaPerEnergy { get; init; } = 2;

    /// <summary>
    /// The runewords current guides for the build have their wear (runes.txt names, as "Ancients' Pledge"; the guides named
    /// beside them in their profile): each weighs <see cref="D2Dotnet.Automation.Items.GearEvaluator.GuidePick"/> more than
    /// its stats, so a guide's pick goes before another runeword the scoring alone would like as much. None: the scoring alone.
    /// </summary>
    public IReadOnlyList<string> GuideRunewords { get; init; } = [];

    /// <summary>The skills whose mana a Teleport leaves for the fight after it (unless fleeing).</summary>
    public IReadOnlyList<SkillId> MobilityManaReserve { get; init; } = [];

    /// <summary>
    /// The missiles (missiles.txt names) their own skills leave burning on the ground, which do not hurt them: left out of
    /// the fire the character steps out of.
    /// </summary>
    public IReadOnlyList<string> OwnGroundFire { get; init; } = [];

    /// <summary>What the character does with a monster none of their attacks hurts (left alone by default, as before).</summary>
    public ImmunityFallback Immunity { get; init; } = ImmunityFallback.Default;

    /// <summary>
    /// A skill that takes a share of the life of everything round them (the Sorceress's Static Field), cast at a boss in its
    /// reach and at a pack that resists their attacks (<see cref="D2Dotnet.Automation.Combat.LifeShare"/>); none: no such skill.
    /// </summary>
    public SkillId? LifeShare { get; init; }

    // (Stage 44 of the architecture's migration: the phases, the auras and the preview mark, for the Hammerdin.)

    /// <summary>
    /// The later stages of their fighting, in order (none: <see cref="Style"/> and <see cref="Skills"/> all along). The last
    /// whose skill the character has points in is the one the character plays (<see cref="AsPlayed"/>).
    /// </summary>
    public IReadOnlyList<CombatPhase> Phases { get; init; } = [];

    /// <summary>
    /// The auras the character holds on the right button when it is not casting something else, best first: the first the character has
    /// points in (a Paladin's Might, then Holy Fire, then Concentration).
    /// </summary>
    public IReadOnlyList<SkillId> Auras { get; init; } = [];

    /// <summary>
    /// The aura held instead on the way, with no enemy near (a Paladin's Vigor, which makes them run faster); none: that of
    /// <see cref="Auras"/> all along.
    /// </summary>
    public SkillId? TravelAura { get; init; }

    /// <summary>
    /// The aura held for a few seconds after a fight, standing among the dead, when life or mana is low (a Paladin's Redemption, which takes the
    /// bodies about them for both); none: their potions alone.
    /// </summary>
    public SkillId? RestAura { get; init; }

    // (Stage 45 of the architecture's migration: section 5.9's CorpseExplosionFollowUp, for the Bone Necromancer.)

    /// <summary>
    /// A skill cast at a corpse among living monsters before an attack (the Necromancer's Corpse Explosion: a kill's corpse
    /// blown up in the pack round it), or none.
    /// </summary>
    public SkillId? CorpseFollowUp { get; init; }

    // (Stage 48 of the architecture's migration: the Wind Druid's Hurricane.)

    /// <summary>
    /// Buffs cast on themselves as a fight begins (before an attack) when their state is missing, not on the way: a storm
    /// round them that lasts seconds and costs much mana (the Druid's Hurricane) is worth its mana only where there is
    /// something to hurt. None for the builds before.
    /// </summary>
    public IReadOnlyList<BuffSpec> FightBuffs { get; init; } = [];

    /// <summary>
    /// True for a build not yet proven by a live run (section 6.2's [Preview]): it plays, and the log says it is new.
    /// </summary>
    public bool Preview { get; init; }

    /// <summary>
    /// The profile as <paramref name="player"/> plays it now: the style and attack skills of the last of
    /// <see cref="Phases"/> whose skill the character has points in, else this profile. A build from afar whose character is of
    /// level 1, before the first skill point, with none of its attack skills fights at arm's length (<see cref="CombatStyle.MeleeIsFallback"/>).
    /// </summary>
    public CharacterProfile AsPlayed(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        for (var i = Phases.Count - 1; i >= 0; i--)
        {
            if (HasPoints(player, Phases[i].When))
                return this with { Style = Phases[i].Style, Skills = Phases[i].Skills, MobilityManaReserve = Phases[i].MobilityManaReserve ?? MobilityManaReserve };
        }

        // (Not one out of mana, who has a skill to come back to, nor one whose points were reset, whom the points of a moment later give
        // theirs: only one at level 1, before the game's first skill point, who has none, for whom keeping away and keeping out of packs
        // is keeping from the only blows there are. A Necromancer of level 1 stepped back from the Fallen they had to hit and gave eight in a row up
        // "not walking into them", driven out of the Den of Evil, run3890 and run3891, 23 December 2026. A skill read at level 0
        // counts, as a new Sorceress's Fire Bolt: SkillMana.CanCast.)
        if (Style is { MeleeIsFallback: true, Kind: not CombatKind.Melee } && player.GetStat(StatId.Level) == 1 && Skills.Attacks.Count > 0
            && !Skills.All.Concat(Phases.SelectMany(p => p.Skills.All)).Any(player.Skills.ContainsKey))
            return this with { Style = Style with { Kind = CombatKind.Melee } };

        return this;
    }

    /// <summary>
    /// The attacks their gear is weighed by on <paramref name="played"/>: those of the last of <see cref="Phases"/>, but the build's
    /// own while its gear still waits for a later difficulty's reset (<see cref="BuildPlan.GearUntilRespec"/>).
    /// </summary>
    public IReadOnlyList<SkillId> AttacksForGear(Difficulty played) =>
        Phases.Count == 0 || (Plan is { GearUntilRespec: true } plan && ReferenceEquals(plan.ForGear(played), plan)) ? Skills.Attacks : Phases[^1].Skills.Attacks;

    /// <summary>The aura the character holds now: the first of <see cref="Auras"/> the character has points in, or none.</summary>
    public SkillId? AuraFor(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        foreach (var aura in Auras)
        {
            if (HasPoints(player, aura))
                return aura;
        }

        return null;
    }

    /// <summary>
    /// Whether the build has <paramref name="skill"/> on the left button: the attacks of one that holds an aura, and the plain
    /// attack, since an aura is up only while it is the right skill.
    /// </summary>
    public bool OnLeft(SkillId skill) =>
        Auras.Count > 0 && (skill == SkillId.AttackSkill || Skills.All.Contains(skill) || Phases.Any(p => p.Skills.All.Contains(skill)));

    private static bool HasPoints(MainPlayer player, SkillId skill) => player.Skills.TryGetValue(skill, out var points) && points.Learned > 0;

    // (Stage 69: each phase's profile is made at each ask, no longer cached in a static table: a copy of a record is
    // cheap, and equal to the cached one, as its lists are the same.)

    /// <summary>
    /// Every skill the build casts, to bind to keys: its attacks (of every phase), buffs, fight buffs (stage 48), summons and
    /// auras (with them the plain attack: <see cref="OnLeft"/>), then the one cast at corpses, the curse for a boss, the stun and the blinding for a crowd, the wall for a pack, the one that throws back who stands in the way and those its immunity fallback casts (stage 45: none for the builds before it).
    /// </summary>
    public IEnumerable<SkillId> SkillsToBind() =>
        Skills.All.Concat(Phases.SelectMany(p => p.Skills.All)).Concat(Buffs.Select(b => b.Skill)).Concat(FightBuffs.Select(b => b.Skill))
            .Concat(Summons.SelectMany(s => s.AllSkills))
            .Concat(Auras).Concat(Auras.Count > 0 ? [SkillId.AttackSkill] : []).Concat(TravelAura is { } travel ? [travel] : []).Concat(RestAura is { } rest ? [rest] : []).Concat(CorpseFollowUp is { } corpse ? [corpse] : [])
            .Concat(BossCurse is { } bossCurse ? [bossCurse.Skill] : []).Concat(CrowdStun is { } stun ? [stun.Skill] : []).Concat(CrowdBlind is { } blind ? [blind.Skill] : []).Concat(PackWall is { } wall ? [wall] : []).Concat(Immunity.Skills).Concat(PushAside is { } push ? [push] : [])
            .Concat(LifeShare is { } share ? [share] : []).Distinct();
}
