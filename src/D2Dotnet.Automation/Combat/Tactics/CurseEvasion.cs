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

// Stage 35 of the architecture's migration: the curse's rule of Bot.Fight's loop (Bot.Fight.cs); whether the character hopped for the curse is this tactic's (section 8.3), kept across fights. The
// curses are the survival policy's (DefaultSurvivalPolicy.DangerousCurses, as Bot.DangerousCurses was), the town the
// act's (as the Traveler's Town reads it), the time the clock's. Stage 41: the hops away are blinks of the movement's
// (IMovement.Can(Blink) fleeing, then Move with only a blink, no walk after it as before), not a Teleport by name.

// (Until 2026-12-14 the character hopped off any monster within 14, up to eight times a fight for 12 s from the curse's start, and stood
// waiting with none near. Runs 2659 to 2663: 71 hops at 24 mana, 1,700 in all, some seven full pools, not a shot fired
// meanwhile; in 40 of them a single monster was near, and 22 casts were at the spot the character stood on or short of any clear one.)

/// <summary>
/// Cursed with one that multiplies what the character takes, three or more monsters on their way to them: one hop right out of them, to
/// a landing clear of them all. Once a curse, and again only when two or more have come right up to them, <see cref="Most"/> hops a curse in all; but for that
/// the fight goes on: what cursed them dies by their attacks, not by waiting.
/// </summary>
public sealed class CurseEvasion : IFightTactic
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    /// <summary>How many monsters, and how near, the character hops away from while cursed.</summary>
    public const int Crowd = 3, Near = 14;

    // (Hopped clear of four Doom Knights by Lord De Seis, 20 from the nearest, and two seconds later three of them were beside the character, the curse still on and its hop
    // spent: 85 % to 22 % of their life in 2 s, and out of the game; run4064 05:54:29-05:54:32, 25 December 2026.)
    /// <summary>How many hops one curse is worth; those after the first only with <see cref="Caught"/> monsters within <see cref="Beside"/>.</summary>
    public const int Most = 3;

    /// <summary>How many monsters, and how near, have caught up with the character after a hop.</summary>
    public const int Caught = 2, Beside = 8;

    // Not seen cursed for this long (no fight meanwhile), the next time the character is it is another curse.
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

    // When the character was last seen cursed, and how often the character hopped for that curse.
    private DateTime _seen = DateTime.MinValue;
    private int _hops;

    /// <summary>Teleports once away from a crowd while a dangerous curse is on them.</summary>
    /// <param name="monsters">The enemies near them.</param>
    /// <param name="hazards">The fire on the ground (not hopped into).</param>
    /// <param name="acts">The act's generated map.</param>
    /// <param name="movement">The blink away (a teleport) and whether the character can.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="clock">The curse's time.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="casts">Where a cast reaches in the window, if known: only landings it does reach.</param>
    /// <param name="walked">Where the character has been, if noted: a landing there before any other.</param>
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
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (session, player) = (context.Session, context.Player);
        var curses = player.States.Where(DefaultSurvivalPolicy.DangerousCurses.Contains).ToList();
        if (curses.Count == 0 || player.Area == Town)
        {
            _hops = 0;
            return TacticResult.Pass;
        }

        var now = Now();
        if (now - _seen > AnotherCurse)
            _hops = 0;
        _seen = now;
        var (many, within) = _hops == 0 ? (Crowd, Near) : (Caught, Beside);
        if (_hops >= Most || _monsters.Enemies(player.Position, within).Count() is var close && close < many
            || !_movement.Can(MobilityKind.Blink, new MoveContext(player, Fleeing: true)))
            return TacticResult.Pass;
        var fire = _hazards.GroundFire();
        var ring = _monsters.Enemies(player.Position, OutOfThePack.Reach + 45).ToList();
        if (OutOfThePack.LandingAhead(context.Grid, player, ring, _monsters, p => _casts?.Reaches(player.Position, p) != false && !HazardService.InFire(p, fire),
                _walked is null ? null : p => _walked.Since(player.Area, p), reach: context.Reach) is not { } to)
            return TacticResult.Pass;
        _hops++;
        session.CurseHops++;
        await Steps.MarkAsync($"teleporting out of {close} monsters round them while cursed", cancellationToken).ConfigureAwait(false);
        if (await _movement.MoveAsync(new MoveRequest(to) { CastTo = to, Only = MobilityKind.Blink, Quick = true, Fleeing = true }, cancellationToken).ConfigureAwait(false) != MobilityKind.Blink)
            return TacticResult.Pass;
        CombatLog.Line(_logger, $"Cursed ({string.Join(", ", curses)}) with {close} monsters within {within}: hopped out of them, {_hops} of {Most} times this curse, to {to}, {ring.Min(m => m.Position.DistanceTo(to)):0} from the nearest.");
        return TacticResult.Handled;
    }
}
