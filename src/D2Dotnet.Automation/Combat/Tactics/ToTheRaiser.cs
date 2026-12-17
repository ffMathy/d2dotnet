using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// One that raises the others, with its pack or a wall between or too far off: a hop to where it can be shot, clear of the
/// pack. Only a walk was thought of before, and a walk into a pack is not taken: in Tal Rasha's Tomb six fights with an
/// Unraveler ended with no shot at it, and it raised its Burning Dead meanwhile.
/// </summary>
public sealed class ToTheRaiser : IFightTacticSteps
{
    private RoutineRunner? _runner;

    /// <summary>Runs <see cref="Try"/> when the tactic is tried on its own: the one runner from dependency injection; left unset, one with the reporter.</summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(_reporter); init => _runner = value; }

    private readonly MonsterQueries _monsters;
    private readonly RaiserReach _reach;
    private readonly IAttackStrategy _attack;
    private readonly IMovement _movement;
    private readonly IActivityReporter _reporter;
    private readonly ILogger _logger;

    // The hops one fight with it takes at most (it moves on, or another steps between again).
    private const int MostHops = 3;

    /// <summary>Hops through <paramref name="movement"/> to the landings of <paramref name="reach"/>.</summary>
    /// <param name="monsters">Which monsters raise others.</param>
    /// <param name="reach">Where it can be shot from.</param>
    /// <param name="attack">Whether her attack stops at the first it meets (a Meteor needs no free line).</param>
    /// <param name="movement">The hop.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="logger">The log lines.</param>
    public ToTheRaiser(MonsterQueries monsters, RaiserReach reach, IAttackStrategy attack, IMovement movement, IActivityReporter reporter, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(reach);
        ArgumentNullException.ThrowIfNull(attack);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(reporter);
        (_monsters, _reach, _attack, _movement, _reporter) = (monsters, reach, attack, movement, reporter);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 950;

    /// <inheritdoc/>
    public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) =>
        TacticTries.RunAsync(this, context, Runner, cancellationToken);

    /// <inheritdoc/>
    public Routine Try(FightContext context, StrongBox<TacticResult> result) => cancellationToken => TryCore(context, result, cancellationToken);

    private async IAsyncEnumerable<RoutineMark> TryCore(FightContext context, StrongBox<TacticResult> result, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (player, raiser, grid, session) = (context.Player, context.Target, context.Grid, context.Session);
        if (session.RaiserHops >= MostHops || !_monsters.IsSummoner(raiser) || _reach.ShotFrom(player, raiser, grid))
            { result.Value = TacticResult.Pass; yield break; }
        var inRange = player.Position.DistanceTo(raiser.Position) <= RangedPositioning.CastRange && grid.IsLineClear(player.Position, raiser.Position, RangedPositioning.MissileHalfWidth);
        if (inRange && !_attack.StopsAtFirstHit(player, raiser) || _reach.Landing(player, raiser, grid) is not { } to)
            { result.Value = TacticResult.Pass; yield break; }
        session.RaiserHops++;
        yield return new RoutineMark($"hopping to where she can shoot the {session.Name}, which raises the others");
        if (await _movement.MoveAsync(new MoveRequest(to) { CastTo = to, Quick = true, Only = MobilityKind.Blink }, cancellationToken).ConfigureAwait(false) != MobilityKind.Blink)
            { result.Value = TacticResult.Pass; yield break; }
        CombatLog.Line(_logger, $"Hopped to {to} for a shot at {session.Name} {session.Id.Value}, which raises the others ({(inRange ? "one of them stood between" : "it was out of reach")}, {player.Position.DistanceTo(raiser.Position):0} away): {to.DistanceTo(raiser.Position):0} from it now.");
        { result.Value = TacticResult.Handled; yield break; }
    }
}
