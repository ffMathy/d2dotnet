using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// No shot at one that those on their way will kill (<see cref="ShotsInFlight"/>): another that needs one is shot at meanwhile,
/// and with none about she waits until they have hit or missed, and sees what is left of it.
/// </summary>
/// <remarks>All that keeps her out of harm's way comes before it, so a wait is never one in danger.</remarks>
public sealed class EnoughOnItsWay : IFightTactic
{
    // Between two looks while nothing else is to be shot at: the game's frames are 40 ms.
    private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(15);

    private readonly ShotsInFlight _shots;
    private readonly MonsterQueries _monsters;
    private readonly TargetBlacklist _blacklist;
    private readonly IGameClock _clock;

    /// <summary>The rule over the shots in flight.</summary>
    /// <param name="shots">What is on its way, and to whom.</param>
    /// <param name="monsters">The others about.</param>
    /// <param name="blacklist">Those given up on.</param>
    /// <param name="clock">The wait.</param>
    public EnoughOnItsWay(ShotsInFlight shots, MonsterQueries monsters, TargetBlacklist blacklist, IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(shots);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(blacklist);
        ArgumentNullException.ThrowIfNull(clock);
        (_shots, _monsters, _blacklist, _clock) = (shots, monsters, blacklist, clock);
    }

    /// <inheritdoc/>
    /// <remarks>Just before the attack (<see cref="AttackTarget"/>).</remarks>
    public int Order => 1690;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (player, monster) = (context.Player, context.Target);
        _shots.Look(player);
        // (Hidden under the water or the ground: no shot reaches it until it comes out.)
        if (_shots.FliesThrough(monster.Id))
            return TacticResult.End("left alone: her shots go through it");
        if (!_shots.Enough(player, monster))
            return TacticResult.Pass;
        // (A boss's fight is his quest's, which takes it up again at once: waited for, not left.)
        var another = monster.Type is not (MonsterType.Unique or MonsterType.SuperUnique)
            && _monsters.Enemies(player.Position, ThreatTracker.FightRange).Any(m => m.Id != monster.Id && !_shots.Enough(player, m) && !_blacklist.GivenUp(m.Id)
                && !_monsters.IsImmune(player, m) && context.Grid.IsLineClear(player.Position, m.Position, RangedPositioning.MissileHalfWidth));
        _shots.LeaveToThem(player, monster, another);
        if (another)
            return TacticResult.End("left for the others: enough is on its way to kill it");
        await _clock.DelayAsync(Look, "EnoughOnItsWay", cancellationToken).ConfigureAwait(false);
        return TacticResult.Handled;
    }
}
