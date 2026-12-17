using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 35 of docs/architecture.md: the curse's rule of Bot.Fight's loop (Bot.Fight.cs); whether she hopped for the curse is this tactic's (section 8.3), kept across fights. The
// curses are the survival policy's (DefaultSurvivalPolicy.DangerousCurses, as Bot.DangerousCurses was), the town the
// act's (as the Traveler's Town reads it), the time the clock's. Stage 41: the hops away are blinks of the movement's
// (IMovement.Can(Blink) fleeing, then Move with only a blink, no walk after it as before), not a Teleport by name.

// (Until 2026-12-14 she hopped off any monster within 14, up to eight times a fight for 12 s from the curse's start, and stood
// waiting with none near. Runs 2659 to 2663: 71 hops at 24 mana, 1,700 in all, some seven full pools, not a shot fired
// meanwhile; in 40 of them a single monster was near, and 22 casts were at the spot she stood on or short of any clear one.)

/// <summary>
/// Cursed with one that multiplies what she takes, three or more monsters on their way to her: one hop right out of them, to
/// a landing clear of them all. Once a curse; but for that the fight goes on: what cursed her dies by her attacks, not by
/// waiting.
/// </summary>
public sealed class CurseEvasion : IFightTacticSteps
{
    private RoutineRunner? _runner;

    /// <summary>Runs <see cref="Try"/> when the tactic is tried on its own: the one runner from dependency injection; left unset, one with the reporter.</summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(_reporter); init => _runner = value; }

    /// <summary>How many monsters, and how near, she hops away from while cursed.</summary>
    public const int Crowd = 3, Near = 14;

    // Not seen cursed for this long (no fight meanwhile), the next time she is it is another curse.
    private static readonly TimeSpan AnotherCurse = TimeSpan.FromSeconds(15);

    private readonly MonsterQueries _monsters;
    private readonly HazardService _hazards;
    private readonly IActMap _acts;
    private readonly IMovement _movement;
    private readonly IActivityReporter _reporter;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly TeleportPlanner? _casts;
    private readonly WalkedGround? _walked;

    // When she was last seen cursed, and whether she hopped for that curse.
    private DateTime _seen = DateTime.MinValue;
    private bool _hopped;

    /// <summary>Teleports once away from a crowd while a dangerous curse is on her.</summary>
    /// <param name="monsters">The enemies near her.</param>
    /// <param name="hazards">The fire on the ground (not hopped into).</param>
    /// <param name="acts">The act's generated map.</param>
    /// <param name="movement">The blink away (a teleport) and whether she can.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="clock">The curse's time.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="casts">Where a cast reaches in the window, if known: only landings it does reach.</param>
    /// <param name="walked">Where she has been, if noted: a landing there before any other.</param>
    public CurseEvasion(MonsterQueries monsters, HazardService hazards, IActMap acts, IMovement movement, IActivityReporter reporter,
        IGameClock clock, ILogger? logger = null, TeleportPlanner? casts = null, WalkedGround? walked = null)
    {
        _walked = walked;
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(hazards);
        ArgumentNullException.ThrowIfNull(acts);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_monsters, _hazards, _acts, _movement, _reporter, _time, _casts) = (monsters, hazards, acts, movement, reporter, clock.Time, casts);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 400;

    private DateTime Now() => _time.GetUtcNow().UtcDateTime;

    private AreaId Town => _acts.Act.Levels.First(l => l.Id.IsTown()).Id;

    /// <inheritdoc/>
    public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) =>
        TacticTries.RunAsync(this, context, Runner, cancellationToken);

    /// <inheritdoc/>
    public Routine Try(FightContext context, StrongBox<TacticResult> result) => cancellationToken => TryCore(context, result, cancellationToken);

    private async IAsyncEnumerable<RoutineMark> TryCore(FightContext context, StrongBox<TacticResult> result, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (session, player) = (context.Session, context.Player);
        var curses = player.States.Where(DefaultSurvivalPolicy.DangerousCurses.Contains).ToList();
        if (curses.Count == 0 || player.Area == Town)
        {
            _hopped = false;
            { result.Value = TacticResult.Pass; yield break; }
        }

        var now = Now();
        if (now - _seen > AnotherCurse)
            _hopped = false;
        _seen = now;
        if (_hopped || _monsters.Enemies(player.Position, Near).Count() is var close && close < Crowd
            || !_movement.Can(MobilityKind.Blink, new MoveContext(player, Fleeing: true)))
            { result.Value = TacticResult.Pass; yield break; }
        var fire = _hazards.GroundFire();
        var ring = _monsters.Enemies(player.Position, OutOfThePack.Reach + 45).Select(m => m.Position).ToList();
        if (OutOfThePack.Landing(context.Grid, player.Position, ring, p => _casts?.Reaches(player.Position, p) != false && !HazardService.InFire(p, fire),
                _walked is null ? null : p => _walked.Since(player.Area, p), reach: RangedPositioning.CastRange) is not { } to)
            { result.Value = TacticResult.Pass; yield break; }
        _hopped = true;
        session.CurseHops++;
        yield return new RoutineMark($"teleporting out of {close} monsters round her while cursed");
        if (await _movement.MoveAsync(new MoveRequest(to) { CastTo = to, Only = MobilityKind.Blink, Quick = true, Fleeing = true }, cancellationToken).ConfigureAwait(false) != MobilityKind.Blink)
            { result.Value = TacticResult.Pass; yield break; }
        CombatLog.Line(_logger, $"Cursed ({string.Join(", ", curses)}) with {close} monsters within {Near}: hopped out of them once, to {to}, {ring.Min(m => m.DistanceTo(to)):0} from the nearest.");
        { result.Value = TacticResult.Handled; yield break; }
    }
}
