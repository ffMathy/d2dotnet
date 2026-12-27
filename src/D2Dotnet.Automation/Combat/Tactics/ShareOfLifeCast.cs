using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// The profile's skill that takes a share of the life round them (Static Field), after every step back from a danger and
/// before their attack: a boss in its reach, or a pack that resists them. The character never walks up to one for it.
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

    /// <summary>Which monsters raise the others and heal fast: with one of them the target, only a cast that takes its share off that one is made (null: none is known).</summary>
    // (With a mummy of Baal's 18 off, the character cast at the mages round them over and over, 74 to 40 % of their life, the mummy whole again meanwhile and the mages
    // back at 100 %; run4286 00:18:59-00:19:17, 28 December 2026.)
    public MonsterQueries? Monsters { get; init; }

    /// <inheritdoc/>
    public int Order => 1325;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;
        if (Monsters?.FoughtToItsEnd(context.Target) == true && _share.Worth(context.Player).All(m => m.Id != context.Target.Id))
            return TacticResult.Pass;
        if (!await _share.CastAsync(context.Player, cancellationToken).ConfigureAwait(false))
            return TacticResult.Pass;
        session.FirstCast ??= (_time.GetUtcNow().UtcDateTime - session.Started).TotalMilliseconds;
        session.Attacks++;
        session.MovesWithoutAttack = 0;
        return TacticResult.Handled;
    }
}
