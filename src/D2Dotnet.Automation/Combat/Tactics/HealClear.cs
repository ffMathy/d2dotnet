using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Teleported clear for their life, a healing potion at work: the character stays out of reach until it has done something, rather than go straight
/// back for a shot. What is in reach from there is shot at all the same, and what comes up ends it.
/// </summary>
// (Cursed and at 41 % life in Tristram, the character hopped clear of Griswold, and in the same second back for a shot at Griswold, 14 from five skeleton archers
// with multiple shot: dead 3 s later, Griswold at 11 %; run4190 22:37:05-22:37:08, 26 December 2026.)
public sealed class HealClear : IFightTactic
{
    // How near one is that has come up: nothing is healed beside it.
    private const int Beside = 12;

    // The life with which the character goes back; and a cap on the stay, for a potion that heals no faster than the blows still falling.
    private const int Healed = 70;

    private static readonly TimeSpan StaysAtMost = TimeSpan.FromSeconds(4);

    private readonly MonsterQueries _monsters;
    private readonly IGameClock _clock;
    private readonly IActivityReporter _reporter;
    private readonly Func<DateTime> _hoppedAway;
    private StepScope? _steps;

    /// <summary>Stays clear after the last hop for life.</summary>
    /// <param name="monsters">The enemies near them.</param>
    /// <param name="hoppedAway">When the character last hopped clear for their life.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="clock">The time, and the wait of a frame.</param>
    public HealClear(MonsterQueries monsters, Func<DateTime> hoppedAway, IActivityReporter reporter, IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(hoppedAway);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_monsters, _hoppedAway, _reporter, _clock) = (monsters, hoppedAway, reporter, clock);
    }

    /// <summary>Its checkpoints: the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    /// <inheritdoc/>
    public int Order => 925;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (player, target) = (context.Player, context.Target);
        if (player.LifePercent >= Healed || _clock.Time.GetUtcNow().UtcDateTime - _hoppedAway() > StaysAtMost || !player.HasState(StateId.HealthPotion)
            || (player.Position.DistanceTo(target.Position) <= context.Reach && context.Grid.IsLineClear(player.Position, target.Position, RangedPositioning.MissileHalfWidth))
            || _monsters.Enemies(player.Position, Beside).Any())
            return TacticResult.Pass;
        await Steps.MarkAsync("staying clear of them while a potion heals the character", cancellationToken).ConfigureAwait(false);
        await _clock.DelayAsync(GameFrames.One, "HealClear", cancellationToken).ConfigureAwait(false);
        return TacticResult.Handled;
    }
}
