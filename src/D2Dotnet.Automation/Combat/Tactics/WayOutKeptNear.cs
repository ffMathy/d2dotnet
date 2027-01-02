using D2Dotnet.Game;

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

    /// <summary>Whether none of the character's traps shoots at a monster yet, though they could lay one: the first ones go before the portal (null: never waited for).</summary>
    // (Half a second and more for the portal while the pack runs up, and nothing of theirs shooting: opened with no trap standing, the character fled 2 to 4 s later each of
    // three times; with traps standing they fought on. run4485 02:54:17 and 02:54:47, run4486 03:05:42, 30 December 2026.)
    public Func<MainPlayer, Monster, bool>? NoTrapYet { get; init; }

    /// <summary>Whether no monster sees the character where they stand: then the way out is opened at any life (null: only while they are well).</summary>
    // (Round a corner from nine Black Souls at 51 % of their life, out again two seconds later with no way out opened, and the game left at 23 %; run4699 17:19:03, 2 January 2027.)
    public Func<bool>? Unseen { get; init; }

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
        // (Only until the fight's first attack: where no trap can be laid, something else is cast.)
        if (context.Session.Attacks == 0 && NoTrapYet?.Invoke(context.Player, context.Target) == true)
            return TacticResult.Pass;
        return (context.Player.LifePercent >= WellFrom || Unseen?.Invoke() == true) && await _open(cancellationToken).ConfigureAwait(false) ? TacticResult.Handled : TacticResult.Pass;
    }
}
