using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// At most one healing or rejuvenation potion left, belt and bag, in a fight that is not over: with no monster near for the moment (a hop has just taken the character clear) more are
/// fetched from town, and the character comes back through the same portal. What was killed stays dead, and a boss keeps its wounds.
/// </summary>
// (The errand of the way (TownErrandInterjection) is asked between two steps of a walk only: a minute into the fight with the High Council, the last of ten potions
// drunk by the mercenary and the character, Ysmira fought on at 71 % life with nothing near, and was dead two seconds after the next pack came;
// run4217 04:15:13-04:15:20, 27 December 2026.)
public sealed class PotionsWhileClear : IFightTactic
{
    /// <summary>How clear of every monster the character is: the seconds of a portal's cast and the step into it.</summary>
    public const int Clear = Navigation.TownErrandInterjection.QuietWithin / 2;

    private readonly MonsterQueries _monsters;
    private readonly Func<bool> _outOfThem;
    private readonly Func<CancellationToken, Task<bool>> _trip;

    /// <summary>Fetches potions by <paramref name="trip"/>.</summary>
    /// <param name="monsters">The enemies about.</param>
    /// <param name="outOfThem">Whether hardly anything is left to drink and a trip for more may be made.</param>
    /// <param name="trip">To town and back; false when none was made.</param>
    public PotionsWhileClear(MonsterQueries monsters, Func<bool> outOfThem, Func<CancellationToken, Task<bool>> trip)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(outOfThem);
        ArgumentNullException.ThrowIfNull(trip);
        (_monsters, _outOfThem, _trip) = (monsters, outOfThem, trip);
    }

    /// <inheritdoc/>
    /// <remarks>After the belt was filled from the bag (<see cref="BeltRunsDry"/>).</remarks>
    public int Order => 455;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return !_monsters.Enemies(context.Player.Position, Clear).Any() && _outOfThem() && await _trip(cancellationToken).ConfigureAwait(false)
            ? TacticResult.Handled : TacticResult.Pass;
    }
}
