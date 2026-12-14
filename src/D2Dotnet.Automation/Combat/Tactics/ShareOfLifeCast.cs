using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// The profile's skill that takes a share of the life round her (Static Field), after every step back from a danger and
/// before her attack: a boss in its reach, or a pack that resists her. She never walks up to one for it.
/// </summary>
public sealed class ShareOfLifeCast : IFightTactic
{
    private readonly LifeShare _share;
    private readonly TimeProvider _time;

    /// <summary>Casts <paramref name="share"/>.</summary>
    /// <param name="share">When it is worth it, and the cast.</param>
    /// <param name="clock">The time of the first cast.</param>
    public ShareOfLifeCast(LifeShare share, IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(share);
        ArgumentNullException.ThrowIfNull(clock);
        (_share, _time) = (share, clock.Time);
    }

    /// <inheritdoc/>
    public int Order => 1325;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;
        if (!await _share.CastAsync(context.Player, cancellationToken).ConfigureAwait(false))
            return TacticResult.Pass;
        session.FirstCast ??= (_time.GetUtcNow().UtcDateTime - session.Started).TotalMilliseconds;
        session.Attacks++;
        session.MovesWithoutAttack = 0;
        return TacticResult.Handled;
    }
}
