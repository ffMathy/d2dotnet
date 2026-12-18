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
/// Defaults, in Bot.Fight's order: <c>LightningDodge</c> (100), <c>FireStep</c> (200), <c>ImmuneTarget</c> (300),
/// <c>CurseEvasion</c> (400), <c>SummonerPriority</c> (500), <c>OutOfThePack</c> (550), <c>MercenaryRescue</c> (560), <c>BossKite</c> (600), <c>DiabloBeamDodge</c> (700),
/// <c>AvoidRetaliation</c> (800); stage 36's split of the rest of the old loop: <c>PressingAttacker</c> (900),
/// <c>DoorOnLine</c> (1000), <c>LineOfSight</c> (1100), <c>Approach</c> (1200), <c>Kite</c> (1300), <c>ShareOfLifeCast</c> (1325),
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

    /// <summary>True for a boss, unique, champion or summoner: pictured at the start, every 5 seconds and the end.</summary>
    public bool Notable { get; init; }

    /// <summary>When the fight started (moved on while she waits out a curse before the first attack).</summary>
    public DateTime Started { get; set; }

    /// <summary>When it is given up (put off while she hurts it).</summary>
    public DateTime Deadline { get; set; }

    /// <summary>Ms from the fight's start to its first cast (reaction time).</summary>
    public double? FirstCast { get; set; }

    /// <summary>The attacks made.</summary>
    public int Attacks { get; set; }

    /// <summary>The attacks counted when <see cref="LastAttackAt"/> was set.</summary>
    public int AttacksSeen { get; set; }

    /// <summary>When the last attack was seen (or a curse's hop put it off).</summary>
    public DateTime LastAttackAt { get; set; }

    /// <summary>Moves for a clear shot past one in the way.</summary>
    public int Repositions { get; set; }

    /// <summary>Attacks since its life last fell.</summary>
    public int CastsWithoutDamage { get; set; }

    /// <summary>Moves for a shot since the last attack.</summary>
    public int MovesWithoutAttack { get; set; }

    /// <summary>Steps off a monster that throws lightning when hit.</summary>
    public int ShockSteps { get; set; }

    /// <summary>Where the last step back started.</summary>
    public Point? KiteFrom { get; set; }

    /// <summary>Where the last step off a lightning thrower started.</summary>
    public Point? ShockFrom { get; set; }

    /// <summary>Steps out of fire.</summary>
    public int FireSteps { get; set; }

    /// <summary>Lightning dodged.</summary>
    public int LightningDodges { get; set; }

    /// <summary>The steps out of a dying cold enchanted monster's death nova this fight (<c>DeathNovaDodge</c>).</summary>
    public int DeathNovaSteps { get; set; }

    /// <summary>Steps back from a danger.</summary>
    public int Kites { get; set; }

    /// <summary>Steps back from a mana drainer.</summary>
    public int DrainerKites { get; set; }

    /// <summary>When she last stepped back.</summary>
    public DateTime LastKite { get; set; } = DateTime.MinValue;

    /// <summary>Hops out of a pack round her.</summary>
    public int PackHops { get; set; }

    /// <summary>The hops to where one that raises the others can be shot, so far.</summary>
    public int RaiserHops { get; set; }

    /// <summary>Moves away from a boss within 7.</summary>
    public int BossKites { get; set; }

    /// <summary>Teleports off Diablo's lightning.</summary>
    public int BeamDodges { get; set; }

    /// <summary>When she last teleported off Diablo's lightning.</summary>
    public DateTime LastBeamDodge { get; set; } = DateTime.MinValue;

    /// <summary>Its life when it last fell.</summary>
    public int LastLife { get; set; } = int.MaxValue;

    /// <summary>Hops away from a dangerous curse.</summary>
    public int CurseHops { get; set; }

    /// <summary>Walks closer that did not move her.</summary>
    public int ApproachFailures { get; set; }

    /// <summary>Whether she has gone once to a spot clear of a crowd to shoot it from (<c>Approach</c>).</summary>
    public bool SpotTried { get; set; }

    /// <summary>The target's animation modes seen, in order (a river stalker's, to tell when it hides under water).</summary>
    public List<uint> ModesSeen { get; } = [];

    /// <summary>The curses cast on the target for its immunity, each once a fight (stage 43, <c>ImmuneTarget</c>).</summary>
    public HashSet<SkillId> ImmunityCurses { get; } = [];
}

/// <summary>One tick of a fight: the fight, her and the target as read at it, and the grid here.</summary>
public sealed class FightContext
{
    private readonly Func<MapGrid> _gridHere;
    private MapGrid? _grid;

    /// <summary>A tick of <paramref name="session"/>, with her and the target read.</summary>
    /// <param name="session">The fight.</param>
    /// <param name="player">Her, read at the tick.</param>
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

    /// <summary>Her, as read at the tick.</summary>
    public MainPlayer Player { get; }

    /// <summary>The monster fought, as read at the tick.</summary>
    public Monster Target { get; }

    /// <summary>
    /// The walkable grid here, made at the first ask of the tick (the old loop made it after the immunity check, before
    /// the curse; the tactics before that do not ask it).
    /// </summary>
    public MapGrid Grid => _grid ??= _gridHere();

    /// <summary>
    /// The closed door <c>DoorOnLine</c> found this tick on the line to the target (or beside her while her moves get no
    /// shot), null when none: one it could not try blocks the line for <c>LineOfSight</c> (stage 36: the old loop's local).
    /// </summary>
    public GameObject? ClosedDoor { get; set; }

    /// <summary>
    /// How far she casts at the target this tick: the reach of the skill she would use on it (<see cref="CastReach"/>, a Frozen
    /// Orb's 14 subtiles), at most her build's range. <see cref="RangedPositioning.CastRange"/> when no reach was given.
    /// </summary>
    public int Reach { get; init; } = RangedPositioning.CastRange;
}

/// <summary>An <see cref="IFightTactic"/> whose try is a routine: a tactic of more than one step (.claude/rules/flow-and-interrupts.md).</summary>
/// <remarks>
/// <see cref="IFightTactic"/> shipped, so the routine is this interface's. The <see cref="FightEngine"/> nests it in the
/// fight's round, so what the tactic does ("stepping back from the Flayer", "opening the door to it") shows under the fight
/// and the fight can be ended between its steps. A tactic of one action stays an <see cref="IFightTactic"/>.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/CombatRoles.cs" region="IFightTacticSteps"/></example>
public interface IFightTacticSteps : IFightTactic
{
    /// <summary>The tactic's try as a routine; what it came to is put in <paramref name="result"/> (left a pass when it does nothing).</summary>
    /// <param name="context">The fight's moment.</param>
    /// <param name="result">Where what it came to goes.</param>
    Routine Try(FightContext context, StrongBox<TacticResult> result);
}

/// <summary>Tactics' tries as routines, of any <see cref="IFightTactic"/>.</summary>
public static class TacticTries
{
    /// <summary>
    /// The try of <paramref name="tactic"/> as a routine: its own when it is an <see cref="IFightTacticSteps"/>, else one
    /// step that awaits <see cref="IFightTactic.TryAsync"/>.
    /// </summary>
    /// <param name="tactic">The tactic.</param>
    /// <param name="context">The fight's moment.</param>
    /// <param name="result">Where what it came to goes.</param>
    public static Routine Tried(IFightTactic tactic, FightContext context, StrongBox<TacticResult> result)
    {
        ArgumentNullException.ThrowIfNull(tactic);
        ArgumentNullException.ThrowIfNull(result);
        return tactic is IFightTacticSteps steps
            ? steps.Try(context, result)
            : Routines.Do("", async cancellationToken => result.Value = await tactic.TryAsync(context, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Runs <paramref name="tactic"/>'s routine on its own (its <see cref="IFightTactic.TryAsync"/>).</summary>
    /// <param name="tactic">The tactic.</param>
    /// <param name="context">The fight's moment.</param>
    /// <param name="runner">The runner (the one from dependency injection, which tells the panel).</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static async ValueTask<TacticResult> RunAsync(IFightTacticSteps tactic, FightContext context, RoutineRunner runner, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tactic);
        ArgumentNullException.ThrowIfNull(runner);
        var result = new StrongBox<TacticResult>(TacticResult.Pass);
        await runner.RunAsync(tactic.Try(context, result), cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.Value;
    }
}
