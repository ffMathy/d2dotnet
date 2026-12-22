using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// No shot at one that those on their way will kill (<see cref="ShotsInFlight"/>): another that needs one is shot at meanwhile,
/// and with none about the character waits until they have hit or missed, and sees what is left of it. With mana to spare that wait is
/// no longer than a cast: what takes longer (a fire that burns on the ground for seconds) is helped along by the next one.
/// </summary>
/// <remarks>All that keeps them out of harm's way comes before it, so a wait is never one in danger.</remarks>
public sealed class EnoughOnItsWay : IFightTactic
{
    // Between two looks while nothing else is to be shot at: the game's frames are 40 ms.
    private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(15);

    // The percentage of their mana above which a cast too many costs nothing: it comes back on the way to the next fight.
    private const int ManaToSpare = 50;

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
            return TacticResult.End("left alone: their shots go through it");
        if (!_shots.Enough(player, monster))
            return TacticResult.Pass;
        // (A boss's fight is their quest's, which takes it up again at once: waited for, not left.)
        var another = monster.Type is not (MonsterType.Unique or MonsterType.SuperUnique)
            && AnotherTarget.Find(_monsters, _blacklist, player, monster, context.Grid, ThreatTracker.FightRange, m => !_shots.Enough(player, m)) is not null;
        _shots.LeaveToThem(player, monster, another);
        if (another)
            return TacticResult.End("left for the others: enough is on its way to kill it");
        // (32 such waits took 39 s of one evening, 3.5 s beside one harlot over a Fissure's fire, their mana at 97 of 127: run3883-3884.)
        var (session, now) = (context.Session, _clock.Time.GetUtcNow().UtcDateTime);
        if (session.WaitingForShots is not { } waiting || waiting.Attacks != session.Attacks)
            session.WaitingForShots = waiting = (now, session.Attacks);
        if (player.ManaPercent >= ManaToSpare && now - waiting.Since >= TimeSpan.FromSeconds(player.CastingFrames / 25.0))
            return TacticResult.Pass;
        await _clock.DelayAsync(Look, "EnoughOnItsWay", cancellationToken).ConfigureAwait(false);
        return TacticResult.Handled;
    }
}
