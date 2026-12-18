using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Combat;

// Stage 36 of the architecture's migration: the last of what stage 35 left as the SampleBot's LegacyFightTail (Bot.Fight.cs), moved
// verbatim: the attack on the target, the IAttackStrategy's (the plan's "the chain ends with IAttackStrategy"); the time
// the clock's.

/// <summary>Nothing else to do first: the target attacked. It always handles the tick.</summary>
public sealed class AttackTarget : IFightTacticSteps
{
    private RoutineRunner? _runner;

    /// <summary>Runs <see cref="Try"/> when the tactic is tried on its own: the one runner from dependency injection; left unset, one with the reporter.</summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(_reporter); init => _runner = value; }

    private readonly IAttackStrategy _attack;
    private readonly IActivityReporter _reporter;
    private readonly TimeProvider _time;

    /// <summary>Attacks the target with <paramref name="attack"/>.</summary>
    /// <param name="attack">The class's attack.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="clock">The time of the first cast.</param>
    public AttackTarget(IAttackStrategy attack, IActivityReporter reporter, IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(attack);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_attack, _reporter, _time) = (attack, reporter, clock.Time);
    }

    /// <inheritdoc/>
    public int Order => 1700;

    /// <inheritdoc/>
    public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) =>
        TacticTries.RunAsync(this, context, Runner, cancellationToken);

    /// <inheritdoc/>
    public Routine Try(FightContext context, StrongBox<TacticResult> result) => Routines.Do("", cancellationToken => TryCore(context, result, cancellationToken));

    private async Task TryCore(FightContext context, StrongBox<TacticResult> result, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;
        session.FirstCast ??= (_time.GetUtcNow().UtcDateTime - session.Started).TotalMilliseconds;
        await Runner.Scope.MarkAsync($"attacking the {session.Name}", cancellationToken).ConfigureAwait(false);
        await _attack.AttackAsync(context.Player, context.Target, cancellationToken: cancellationToken).ConfigureAwait(false);
        session.Attacks++;
        session.CastsWithoutDamage++;
        session.MovesWithoutAttack = 0;
        { result.Value = TacticResult.Handled; return; }
    }
}
