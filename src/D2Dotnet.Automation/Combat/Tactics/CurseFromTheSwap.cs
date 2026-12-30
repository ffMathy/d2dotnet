using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// The curse of the wand on their weapon swap (<see cref="ImmunityFallback.Curses"/>: Lower Resist) laid on a target that takes long to kill, a boss above all, or in the middle of a pack that does, and again
/// each time it has run out: their attacks do that much more to it. One that is immune to everything has it from <see cref="ImmuneTarget"/>.
/// </summary>
// (Maxroll's Lightning Sentry Assassin: before Infinity, a Wand of Lower Resistance; maxroll.gg/d2/guides/lightning-sentry-assassin. An Ancient of Hell, 121,600 life at 50 lightning resistance, was reckoned at 143 s
// and held out against the character 36 s at the longest; 30 December 2026.)
public sealed class CurseFromTheSwap : IFightTactic
{
    private readonly CurseMarks _marks;
    private readonly ICharacterProfileProvider _profiles;
    private readonly TimeProvider _time;
    private readonly StepScope _steps;
    private readonly ILogger _logger;
    // How often the hands are looked at: a read of all their items.
    private static readonly TimeSpan LookAgain = TimeSpan.FromSeconds(2);
    private DateTimeOffset _looked;
    private readonly List<(UnitId Id, DateTimeOffset At)> _last = [];

    /// <summary>The seconds a champion, a unique or a boss is to take from which the curse is worth the two swaps and the cast, about a second and a half of the fight.</summary>
    public const double LongFight = 10;

    /// <summary>How far round its target the curse falls (skills.txt, "aurarangecalc" of Lower Resist: 7 at its first level, one more a level).</summary>
    public const int Round = 7;

    /// <summary>
    /// The seconds of a pack, added up, from which it is worth cursing, once in <see cref="CurseTheBoss.Every"/>; each counts as <see cref="LongFight"/> at the most.
    /// </summary>
    // (A trap's bolt goes through several: added up they say more than the fight lasts. Two packs of Blood Lords with their leaders, ten and more at once, ended four runs to the
    // Arreat Summit at the same bend; run4539 19:57:03-19:59:23, 30 December 2026.)
    public const double LongForAPack = 25;

    /// <summary>With one of them this near, a pack is not cursed: the two swaps and the cast are a second and a half of standing among them.</summary>
    public const int ArmsLength = 5;

    /// <summary>Lays the curse.</summary>
    /// <param name="marks">Where the curse is noted, so that the resistances count lower.</param>
    /// <param name="profiles">Which curses their build wants.</param>
    /// <param name="clock">The time of the last cast.</param>
    /// <param name="steps">The step told.</param>
    /// <param name="logger">The log lines.</param>
    public CurseFromTheSwap(CurseMarks marks, ICharacterProfileProvider profiles, IGameClock clock, StepScope steps, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(marks);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(steps);
        (_marks, _profiles, _time, _steps) = (marks, profiles, clock.Time, steps);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>Whether their weapon swap holds charges of a curse (<see cref="WeaponSwapCast.OnSwap(SkillId)"/>).</summary>
    public required Func<SkillId, bool> OnSwap { get; init; }

    /// <summary>The cast from those charges, the hands changed for it and back: the curse's level, null when it did not go (<see cref="WeaponSwapCast.AtUnitAsync"/>).</summary>
    public required Func<Monster, SkillId, CancellationToken, Task<int?>> Cast { get; init; }

    /// <summary>Their own weapon taken in hand when the one with a curse's charges is still there (<see cref="WeaponSwapCast.OwnHandsAsync"/>); null: not looked at.</summary>
    public Func<SkillId, CancellationToken, Task<bool>>? OwnHands { get; init; }

    /// <summary>How long the character needs to kill one, in seconds (<see cref="ThreatAssessment.SecondsToKill"/>).</summary>
    public required Func<MainPlayer, Monster, double> SecondsToKill { get; init; }

    /// <summary>The monsters about a point that fight the character, within so many steps (<see cref="MonsterQueries.Enemies"/>).</summary>
    public required Func<Point, int, IEnumerable<Monster>> Near { get; init; }

    /// <inheritdoc/>
    // (Before the traps, whose shots it is for; after what is done against blows on the way.)
    public int Order => 595;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (player, target) = (context.Player, context.Target);
        if (OwnHands is { } own && _time.GetUtcNow() - _looked >= LookAgain)
        {
            _looked = _time.GetUtcNow();
            foreach (var wanted in SwapCurses.Wanted(_profiles.For(player), player, SwapCurses.FromDifficulty))
            {
                if (await own(wanted, cancellationToken).ConfigureAwait(false))
                    return TacticResult.Handled;
            }
        }

        _last.RemoveAll(l => _time.GetUtcNow() - l.At >= CurseTheBoss.Every);
        if (_last.Exists(l => l.Id == target.Id) || target.States.Contains(StateId.LowerResist) || player.Position.DistanceTo(target.Position) > context.Reach
            || SwapCurses.Wanted(_profiles.For(player), player, SwapCurses.FromDifficulty).Where(OnSwap).Select(c => (SkillId?)c).FirstOrDefault() is not { } curse
            || !IsLong(player, target))
            return TacticResult.Pass;
        var name = SkillWords.Of(curse);
        await _steps.MarkAsync($"cursing {context.Session.Said} with {name} from the wand", cancellationToken).ConfigureAwait(false);
        // (Noted also when it did not go: not tried again at every look.)
        _last.Add((target.Id, _time.GetUtcNow()));
        if (await Cast(target, curse, cancellationToken).ConfigureAwait(false) is not { } level)
            return TacticResult.Pass;
        _marks.Note(target.Id, curse, level);
        CombatLog.Line(_logger, $"{name} of level {level} cast on {target.Class} from the wand on their weapon swap, at {target.LifePercent}% of its life.");
        return TacticResult.Handled;
    }

    private bool IsLong(MainPlayer player, Monster target) =>
        // (One ordinary monster is no such fight, however long it takes: four Dark Lancers, immune to lightning, were cursed one after another from 3 off, each left for the next,
        // five curses in ten seconds with no trap laid, and out of the game at 49 % life; run4544 20:59:25-20:59:42, 30 December 2026.)
        (Engagement.IsPrize(target) && SecondsToKill(player, target) >= LongFight)
        || (_last.Count == 0 && !Near(player.Position, ArmsLength).Any()
            && Near(target.Position, Round).Where(m => !m.States.Contains(StateId.LowerResist)).Sum(m => Math.Min(SecondsToKill(player, m), LongFight)) >= LongForAPack);
}
