using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Combat;

/// <summary>A trap that blows up the dead laid by them (<see cref="DeathTraps"/>) as soon as monsters lie dead among the living, whoever the target is and however near they stand.</summary>
// (Ahead of the shots at the ones beside the character: laid only with the other traps, after them, its turn never came in a ring of Soul Killers nothing but Fire Blast hurt,
// 9 s of 12 spent on whoever stood nearest and three of them dead in two minutes; run4453 19:27:24-19:29:11, 29 December 2026.)
public sealed class BlowUpTheDead : IFightTactic
{
    private readonly DeathTraps _traps;
    private readonly TimeProvider _time;

    /// <summary>Lays them through <paramref name="traps"/>.</summary>
    /// <param name="traps">Where and whether one is laid.</param>
    /// <param name="clock">The time of the first cast.</param>
    public BlowUpTheDead(DeathTraps traps, IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(traps);
        ArgumentNullException.ThrowIfNull(clock);
        (_traps, _time) = (traps, clock.Time);
    }

    /// <inheritdoc/>
    // (Once the crowd is blinded and stunned, 552 and 555.)
    public int Order => 557;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!await _traps.LayAsync(context.Player, cancellationToken).ConfigureAwait(false))
            return TacticResult.Pass;
        var session = context.Session;
        session.FirstCast ??= (_time.GetUtcNow().UtcDateTime - session.Started).TotalMilliseconds;
        session.Attacks++;
        session.MovesWithoutAttack = 0;
        return TacticResult.Handled;
    }
}
