using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Stepped back by a hop from one that runs up, to a landing it is out of reach of for now: the character stays there until it has come into a shot, rather than hop
/// straight back in. What is in a shot already is shot at, and a blow, or nothing on its way any more, ends the stay.
/// </summary>
// (The landing is as far off as the runner comes meanwhile (OutOfThePack.LandingAhead), 28 to 38 with a reach of 20; and within the second the character had hopped back in, 75 times of
// 261 in forty runs: whether one comes was asked of the target alone, and by where it had run to before the hop. Among the High Council of Hell ten hops and one Blizzard in ten
// seconds, two fights without an attack; run4308 04:45:53-04:46:03, 28 December 2026.)
public sealed class LetRunnersCome : IFightTactic
{
    // The longest stay: the hop and the cast the landing was chosen by. One round a wall may never come into a shot, which the walls between do not tell.
    private static readonly TimeSpan StaysAtMost = OutOfThePack.HopOutTakes;

    // From so near the landing the character is on it.
    private const int OnTheSpot = 3;

    // How far round them one on its way still counts: a hop's reach and a shot's.
    private const int About = 45;

    private readonly MonsterQueries _monsters;
    private readonly IGameClock _clock;
    private readonly IActivityReporter _reporter;
    private StepScope? _steps;
    private (Point At, DateTime Until, int Life)? _stay;

    /// <summary>Stays where the last step back landed.</summary>
    /// <param name="monsters">The enemies near them, and how fast each comes.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="clock">The time, and the wait of a frame.</param>
    public LetRunnersCome(MonsterQueries monsters, IActivityReporter reporter, IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_monsters, _reporter, _clock) = (monsters, reporter, clock);
    }

    /// <summary>Its checkpoints: the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    /// <inheritdoc/>
    public int Order => 940;

    /// <summary>The character hopped to <paramref name="landing"/> from <paramref name="runners"/>: they are due within <paramref name="reach"/> of it when the first has run there.</summary>
    /// <param name="player">Them, before the hop.</param>
    /// <param name="landing">Where the hop landed.</param>
    /// <param name="runners">Those on their way to them.</param>
    /// <param name="reach">How far the character's attack reaches.</param>
    public void SteppedBack(MainPlayer player, Point landing, IReadOnlyCollection<Monster> runners, int reach)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(runners);
        var due = runners.Select(m => (Way: m.Position.DistanceTo(landing) - reach, Pace: _monsters.Comes(m, 1))).Where(r => r.Pace > 0)
            .Select(r => r.Way / r.Pace).DefaultIfEmpty(0).Min();
        _stay = due <= 0 ? null : (landing, Now + TimeSpan.FromSeconds(Math.Min(due, StaysAtMost.TotalSeconds)), player.LifePercent ?? 0);
    }

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_stay is not { } stay)
            return TacticResult.Pass;
        var (player, grid) = (context.Player, context.Grid);
        var about = _monsters.Enemies(player.Position, About).ToList();
        if (Now >= stay.Until || player.Position.DistanceTo(stay.At) > OnTheSpot || player.LifePercent < stay.Life || !about.Any(MonsterQueries.OnTheMove)
            || about.Any(m => m.Position.DistanceTo(player.Position) <= context.Reach && grid.IsLineClear(player.Position, m.Position, RangedPositioning.MissileHalfWidth)))
        {
            _stay = null;
            return TacticResult.Pass;
        }

        await Steps.MarkAsync("letting those running up come into a shot", cancellationToken).ConfigureAwait(false);
        await _clock.DelayAsync(GameFrames.One, "LetRunnersCome", cancellationToken).ConfigureAwait(false);
        return TacticResult.Handled;
    }

    private DateTime Now => _clock.Time.GetUtcNow().UtcDateTime;
}
