using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Combat;

// Stage 35 of the architecture's migration (.claude/rules/roles-and-registration.md): the rules of the SampleBot's fight loop (Bot.Fight) are tactics, run by
// the FightEngine in Order each tick; the first that handles the tick ends it. Synchronous then like every step round
// them (stage 28's departure). AppliesTo(CharacterProfile) is the ForCombatKinds wrapper's (stage 43), not a member here.
// Stage 62: TryAsync, as section 5.3 has it (a ValueTask: most ticks pass without a wait); the tactics that wait await
// their moves, casts and waits, the others answer at once with their verbatim bodies.

/// <summary>One rule of the fight loop.</summary>
/// <remarks>
/// Defaults, in Bot.Fight's order: <c>BreakOut</c> (50), <c>LightningDodge</c> (100), <c>ArmourFirst</c> (155), <c>CorpsesFirst</c> (160), <c>FirstCorpse</c> (165), <c>FireStep</c> (200), <c>ImmuneTarget</c> (300),
/// <c>CurseEvasion</c> (400), <c>BeltRunsDry</c> (450), <c>PotionsWhileClear</c> (455), <c>SummonerPriority</c> (500), <c>DiabloBeamDodge</c> (540), <c>LureUnderTheBlast</c> (590), <c>CurseFromTheSwap</c> (595), <c>ShareOfABossFirst</c> (545), <c>OutOfThePack</c> (550), <c>BlindTheCrowd</c> (552), <c>StunTheCrowd</c> (555), <c>ThrowTheStrongBack</c> (556), <c>MercenaryRescue</c> (560), <c>WayOutKeptNear</c> (570), <c>WallThePack</c> (575), <c>BossKite</c> (600),
/// <c>AvoidRetaliation</c> (800); <c>AwayFromTheCorpseBlower</c> (885); <c>OutOfTheCorner</c> (890); stage 36's split of the rest of the old loop: <c>PressingAttacker</c> (900),
/// <c>DoorOnLine</c> (1000), <c>LineOfSight</c> (1100), <c>Approach</c> (1200), <c>BackToTheWall</c> (1290), <c>Kite</c> (1300), <c>ShareOfLifeCast</c> (1325),
/// <c>ArmsLengthAttacker</c> (1350), <c>ClearLine</c> (1400), <c>NoDamageReposition</c> (1500), <c>CasterMeleeGiveUp</c>
/// (1600), and last the attack on the target, <c>AttackTarget</c> (1700).
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/CombatRoles.cs" region="IFightTactic"/></example>
public interface IFightTactic
{
    /// <summary>Lower runs first.</summary>
    int Order { get; }

    /// <summary>Handles the tick (it acted: the next tick follows), ends the fight with an outcome, or passes.</summary>
    ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default);
}

/// <summary>What a tactic made of a tick.</summary>
public enum TacticVerdict
{
    /// <summary>Not this tactic's tick: the next one is asked.</summary>
    Pass,

    /// <summary>It acted: the tick is over, the next one begins (the old loop's <c>continue</c>).</summary>
    Handled,

    /// <summary>The fight is over, with <see cref="TacticResult.Outcome"/> (the old loop's <c>break</c>).</summary>
    End,
}

/// <summary>What a tactic made of a tick, and the fight's outcome when it ended it.</summary>
/// <param name="Verdict">Passed, handled, or ended.</param>
/// <param name="Outcome">The outcome when <paramref name="Verdict"/> is <see cref="TacticVerdict.End"/> ("gave up", "no shot"...).</param>
public readonly record struct TacticResult(TacticVerdict Verdict, string? Outcome = null)
{
    /// <summary>Not this tactic's tick.</summary>
    public static TacticResult Pass => new(TacticVerdict.Pass);

    /// <summary>It acted: the next tick.</summary>
    public static TacticResult Handled => new(TacticVerdict.Handled);

    /// <summary>The fight is over with <paramref name="outcome"/>.</summary>
    public static TacticResult End(string outcome) => new(TacticVerdict.End, outcome);
}

/// <summary>
/// One fight of one monster: what the old loop kept in its locals (the counts of each kind of move, the times), made by
/// the call (section 7.3: per-call state, not a scope), so a fight inside a fight would get its own.
/// </summary>
public sealed class FightSession
{
    /// <summary>A fight of <paramref name="id"/>, started at <paramref name="started"/>, given up at <paramref name="deadline"/>.</summary>
    public FightSession(UnitId id, Monster? first, string name, DateTime started, DateTime deadline)
    {
        ArgumentNullException.ThrowIfNull(name);
        (Id, First, Name, Started, Deadline, LastAttackAt) = (id, first, name, started, deadline, started);
    }

    /// <summary>The monster fought.</summary>
    public UnitId Id { get; }

    /// <summary>The monster as first read (null when it was not found).</summary>
    public Monster? First { get; }

    /// <summary>Its kind, as the log names it.</summary>
    public string Name { get; }

    // Its name in the game, where it has one: "Blood Maggot" for the World Killer.
    internal string? Shown { get; init; }

    /// <summary>
    /// It as a player names it on the panel: "the Blood Clan", but a unique or a boss by its name alone ("Andariel"; the panel
    /// said "attacking the Andariel", 20 December 2026).
    /// </summary>
    public string Said => First is { } it && (it.Type is MonsterType.Unique or MonsterType.SuperUnique || Survival.DefaultSurvivalPolicy.ActBosses.Contains(it.Class)) ? Spaced(Shown ?? Name) : $"the {Spaced(Shown ?? Name)}";

    // "BloodClan" as "Blood Clan"; a digit (BoneMage3) dropped, but not one of the game's own name ("Baal Subject 1").
    private static string Spaced(string name) => name.Contains(' ', StringComparison.Ordinal) ? name :
        System.Text.RegularExpressions.Regex.Replace(name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9'), "(?<=[a-z])(?=[A-Z])", " ");

    /// <summary>True for a boss, unique, champion or summoner: pictured at the start, every 5 seconds and the end.</summary>
    public bool Notable { get; init; }

    /// <summary>
    /// How soon the target is to be killed before the rest (<see cref="World.MonsterQueries.KillFirstRank"/>: a raiser, a
    /// curser), asked of <see cref="KillFirstOf"/> once, when first wanted; 0 for most, and with none to ask.
    /// </summary>
    public int KillFirst => _killFirst ??= KillFirstOf?.Invoke() ?? 0;

    /// <summary>The one in range a tactic ends the fight for ("another in range"), for the fight to turn to; null: none told.</summary>
    internal Monster? Another { get; set; }

    /// <summary>Its life (percent) as the fight started; null when it was not found.</summary>
    internal int? StartLife { get; init; }

    /// <summary>Whether the target has to fall however long it takes: a boss of its own class, or one with a name.</summary>
    internal bool HasToFall { get; init; }

    // At the pace of the fight so far more than this to go, it is not worth going on.
    private static readonly TimeSpan TooLong = TimeSpan.FromSeconds(150);

    /// <summary>
    /// Whether what the fight has taken off the target shows that it goes nowhere: at that pace over two and a half minutes more. Never of one that
    /// has to fall, nor in the first ten seconds.
    /// </summary>
    // (A Fallen Shaman enchanted with fire, immune to all a fire Druid has but two points of Arctic Blast: 100 % to 62 % in 87 s, each percent putting the
    // end off and each tenth taking it up again, the mercenary dead meanwhile among the Fallen it raised; run4074 08:34:44-08:36:10, 25 December 2026.)
    internal bool GoesNowhere(int life, DateTime now) =>
        !HasToFall && StartLife is { } start && (now - Started).TotalSeconds is >= 10 and var seconds
        && seconds * life > TooLong.TotalSeconds * Math.Max(0, start - life);

    /// <summary>Whether the fight is with a boss.</summary>
    internal bool OfABoss { get; init; }

    /// <summary>Whether this is a fight with one in range while a boss, whose fight it is part of, is not.</summary>
    internal bool AsideFromABoss { get; init; }

    /// <summary>Whether this is a fight with one in range while the one it is part of has a target out of reach.</summary>
    internal bool Aside { get; init; }

    /// <summary>Those beside them the fight was handed over to from this one (PressingAttacker): each once, for the hammers again after an attack at it.</summary>
    internal HashSet<UnitId> HandedOverTo { get; } = [];

    /// <summary>Hammers thrown in this fight at a pack round them or on its way, none of it on their first turn yet (PressingAttacker).</summary>
    internal int ThrownAhead { get; set; }

    /// <summary>The steps taken in this fight from beside a wall into the open (OutOfTheCorner).</summary>
    internal int StepsOutOfTheCorner { get; set; }

    /// <summary>Whether it is written already why no hammer was thrown with a pack about (PressingAttacker).</summary>
    internal bool SaidNoHammer { get; set; }

    /// <summary>Where <see cref="KillFirst"/> is asked (the fight's monster queries); null: 0.</summary>
    public Func<int>? KillFirstOf { get; init; }

    private int? _killFirst;

    /// <summary>When the fight started (moved on while the character waits out a curse before the first attack).</summary>
    public DateTime Started { get; set; }

    // Time spent away from the fight, in town, not counted as fought: all its clocks go on as from where they stood.
    internal void LeaveOut(TimeSpan away) => (Started, Deadline, LastAttackAt) = (Started + away, Deadline + away, LastAttackAt + away);

    /// <summary>When it is given up (put off while the character hurts it).</summary>
    public DateTime Deadline { get; set; }

    /// <summary>Ms from the fight's start to its first cast (reaction time).</summary>
    public double? FirstCast { get; set; }

    /// <summary>The attacks made.</summary>
    public int Attacks { get; set; }

    /// <summary>The attacks counted when <see cref="LastAttackAt"/> was set.</summary>
    public int AttacksSeen { get; set; }

    /// <summary>The attacks counted when the log last told how the fight goes (every twelfth).</summary>
    public int AttacksTold { get; set; }

    /// <summary>
    /// Since when, and after how many attacks, the character waits for what is on its way to a target alone; null when they do not.
    /// </summary>
    public (DateTime Since, int Attacks)? WaitingForShots { get; set; }

    /// <summary>When the last attack was seen (or a curse's hop put it off).</summary>
    public DateTime LastAttackAt { get; set; }

    /// <summary>Moves for a clear shot past one in the way.</summary>
    public int Repositions { get; set; }

    /// <summary>Attacks since its life last fell.</summary>
    public int CastsWithoutDamage { get; set; }

    /// <summary>The target's life at the last look beside standing traps, and the looks since it last fell (<c>LayTraps</c>).</summary>
    internal (int Life, int Looks) TrapsUnhurt { get; set; }

    /// <summary>The target's life when it last fell beside traps that see it, since when it has not, and whether that is too long: their shots do not get to it.</summary>
    internal (int Life, DateTime Since, bool TooLong)? TrapsInVain { get; set; }

    /// <summary>Whether a round of traps thrown past what cannot be walked on brought none: they are laid on the character's own side of it from then on.</summary>
    internal bool TrapsBarred { get; set; }

    /// <summary>How many rounds of traps brought none though nothing the map knows was in between: the game takes none from there.</summary>
    internal int TrapsRefused { get; set; }

    /// <summary>How often traps were laid for others about, the target being one they do nothing to.</summary>
    internal int TrapsForOthers { get; set; }

    /// <summary>Moves for a shot since the last attack.</summary>
    public int MovesWithoutAttack { get; set; }

    /// <summary>Shots at one nearly dead for the sake of its corpse (<see cref="FirstCorpse"/>).</summary>
    public int ShotsForACorpse { get; set; }

    /// <summary>Steps off a monster that throws lightning when hit.</summary>
    public int ShockSteps { get; set; }

    /// <summary>Where the last step back started.</summary>
    public Point? KiteFrom { get; set; }

    /// <summary>How far off that its end lay.</summary>
    internal double KiteLength { get; set; }

    /// <summary>Where the last step off a lightning thrower started.</summary>
    public Point? ShockFrom { get; set; }

    /// <summary>Steps out of fire.</summary>
    public int FireSteps { get; set; }

    /// <summary>Lightning dodged.</summary>
    public int LightningDodges { get; set; }

    /// <summary>The steps out of a dying cold enchanted monster's death nova this fight (<c>DeathNovaDodge</c>).</summary>
    public int DeathNovaSteps { get; set; }

    /// <summary>The attacks counted when the character last stepped out of a death nova (<see cref="Attacks"/> then).</summary>
    internal int AttacksAtDeathNovaStep { get; set; } = -1;

    /// <summary>Steps back from a danger.</summary>
    public int Kites { get; set; }

    /// <summary>Steps back from a mana drainer.</summary>
    public int DrainerKites { get; set; }

    /// <summary>When the character last stepped back.</summary>
    public DateTime LastKite { get; set; } = DateTime.MinValue;

    /// <summary>The attacks counted when the character last stepped back (<see cref="Attacks"/> then).</summary>
    public int AttacksAtKite { get; set; } = -1;

    /// <summary>Hops out of a pack round them.</summary>
    public int PackHops { get; set; }

    /// <summary>The hops to where one that raises the others can be shot, so far.</summary>
    public int RaiserHops { get; set; }

    /// <summary>Moves away from a boss within 7.</summary>
    public int BossKites { get; set; }

    // The attacks counted at the last walk away from a boss, and how often it was beside them again before two more (BossKite).
    internal int AttacksAtBossWalk { get; set; } = -1;

    internal int BossWalksFollowed { get; set; }

    // The attacks counted when it was last said why no walk was made from a boss beside them (BossKite).
    internal int StoodBesideAt { get; set; } = -1;

    /// <summary>Teleports off Diablo's lightning.</summary>
    public int BeamDodges { get; set; }

    // The lightning Diablo casts now is dodged already.
    internal bool BeamDodged { get; set; }

    /// <summary>When the character last teleported off Diablo's lightning.</summary>
    public DateTime LastBeamDodge { get; set; } = DateTime.MinValue;

    /// <summary>Its life when it last fell.</summary>
    public int LastLife { get; set; } = int.MaxValue;

    /// <summary>Hops away from a dangerous curse.</summary>
    public int CurseHops { get; set; }

    /// <summary>Walks closer that did not move them.</summary>
    public int ApproachFailures { get; set; }

    /// <summary>The spots to attack it from that a walk to was blocked: another is looked for.</summary>
    public HashSet<Point> BlockedSpots { get; } = [];

    // Where the hammers were thrown from again and again and took nothing off it.
    internal HashSet<Point> VainSpots { get; } = [];

    /// <summary>How many of the game's frames the target was let come into range, in this fight.</summary>
    public int LetComeFrames { get; set; }

    // When it was last let come: the frames since then count, however few looks were taken in them.
    internal DateTimeOffset? LastLetCome { get; set; }

    /// <summary>Whether the character has gone once to a spot clear of a crowd to shoot it from (<c>Approach</c>).</summary>
    public bool SpotTried { get; set; }

    // The time each tactic, and the upkeep between the rounds, took of the fight: said when it ends with no shot.
    internal Dictionary<string, (int Rounds, TimeSpan Took)> Spent { get; } = [];

    internal void Spend(string on, TimeSpan took)
    {
        var so = Spent.GetValueOrDefault(on);
        Spent[on] = (so.Rounds + 1, so.Took + took);
    }

    // "Approach 3100 ms in 9, the upkeep 1370 ms in 11": what took a tenth of a second or more, the longest first.
    internal string SpentSaid => string.Join(", ", Spent.Where(s => s.Value.Took >= TimeSpan.FromMilliseconds(100)).OrderByDescending(s => s.Value.Took)
        .Select(s => $"{s.Key} {s.Value.Took.TotalMilliseconds:F0} ms in {s.Value.Rounds}"));

    /// <summary>The target's animation modes seen, in order (a river stalker's, to tell when it hides under water).</summary>
    public List<uint> ModesSeen { get; } = [];

    /// <summary>The curses cast on the target for its immunity, each once a fight (stage 43, <c>ImmuneTarget</c>).</summary>
    public HashSet<SkillId> ImmunityCurses { get; } = [];
}

/// <summary>One tick of a fight: the fight, them and the target as read at it, and the grid here.</summary>
public sealed class FightContext
{
    private readonly Func<MapGrid> _gridHere;
    private MapGrid? _grid;

    /// <summary>A tick of <paramref name="session"/>, with them and the target read.</summary>
    /// <param name="session">The fight.</param>
    /// <param name="player">Them, read at the tick.</param>
    /// <param name="target">The monster fought, read at the tick.</param>
    /// <param name="gridHere">The grid here, made when first asked.</param>
    public FightContext(FightSession session, MainPlayer player, Monster target, Func<MapGrid> gridHere)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(gridHere);
        (Session, Player, Target, _gridHere) = (session, player, target, gridHere);
    }

    /// <summary>The fight.</summary>
    public FightSession Session { get; }

    /// <summary>Them, as read at the tick.</summary>
    public MainPlayer Player { get; }

    /// <summary>The monster fought, as read at the tick.</summary>
    public Monster Target { get; }

    /// <summary>
    /// The walkable grid here, made at the first ask of the tick (the old loop made it after the immunity check, before
    /// the curse; the tactics before that do not ask it).
    /// </summary>
    public MapGrid Grid => _grid ??= _gridHere();

    /// <summary>
    /// The closed door <c>DoorOnLine</c> found this tick on the line to the target (or beside them while their moves get no
    /// shot), null when none: one it could not try blocks the line for <c>LineOfSight</c> (stage 36: the old loop's local).
    /// </summary>
    public GameObject? ClosedDoor { get; set; }

    /// <summary>
    /// How far the character casts at the target this tick: the reach of the skill the character would use on it (<see cref="CastReach"/>, a Frozen
    /// Orb's 14 subtiles), at most their build's range. <see cref="RangedPositioning.CastRange"/> when no reach was given.
    /// </summary>
    public int Reach { get; init; } = RangedPositioning.CastRange;
}
