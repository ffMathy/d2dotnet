namespace D2Dotnet.Automation.Combat;

/// <summary>
/// A fight that has led the character away from the portal they flee by: another opened where they fight, while they are still well. The next flight is then a few steps, and what
/// was killed stays dead.
/// </summary>
// (The walk brings it along between two fights only (PortalAlongInterjection). In the Crystalline Passage a dozen fell in 45 s of one fight, a unique archer's pack and the next, the character
// at 88 % of their life for 20 s of it; then one volley took a quarter, their portal 27 steps off, and the game was left; run4407 06:11:31-06:11:57, 29 December 2026.)
public sealed class WayOutKeptNear : IFightTactic
{
    /// <summary>The share of their life (percent) from which a portal's cast is time the character has.</summary>
    public const int WellFrom = 70;

    private readonly Func<CancellationToken, Task<bool>> _open;

    /// <summary>Opens the portal by <paramref name="open"/>.</summary>
    /// <param name="open">Opens another where the last is too far to flee to (<see cref="Town.TownPortalService.BringPortalIntoFightAsync"/>); false when none was opened.</param>
    public WayOutKeptNear(Func<CancellationToken, Task<bool>> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        _open = open;
    }

    /// <inheritdoc/>
    /// <remarks>After the steps out of a blow, a beam or a pack (550), before the summons (580) and the attack.</remarks>
    public int Order => 570;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Player.LifePercent >= WellFrom && await _open(cancellationToken).ConfigureAwait(false) ? TacticResult.Handled : TacticResult.Pass;
    }
}
