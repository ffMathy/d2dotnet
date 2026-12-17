using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Navigation;

// Stage 69 (step 12) of docs/architecture.md: the SampleBot's Bot.ClearAroundAsync (Bot.Travel.cs), which the
// WarpTraveler asked through ILegacyNavigation.ClearAroundAsync before each attempt at a warp, moved verbatim with its
// comment. What changed: the retreat is the IWalkState's (was Bot.Retreating), her the HeartbeatPlayer's (Bot.Player()),
// the drink the IFieldUpkeep's (Bot.DrinkIfNeededAsync's), the enemies the MonsterQueries' (Bot.Enemies) and the fight
// the INearbyFight's (Bot.FightNearbyAsync's: the AreaClearer); the upkeep and the fight are taken late (Lazy), as the
// walk takes them: the upkeep's town trips and the fight both walk, and the walk travels.

/// <summary>Before each attempt at a warp: a potion when needed, and the monsters close by fought (nothing on a retreat).</summary>
public sealed class AroundClearer
{
    private RoutineRunner? _runner;

    /// <summary>
    /// Runs this one's routines when they are not nested in another's: the one runner from dependency injection, which
    /// tells the panel what she does from the routines' marks (docs/architecture/supervisor.md 7.4). Left unset, one of
    /// its own.
    /// </summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(); init => _runner = value; }

    private readonly IWalkState _walk;
    private readonly HeartbeatPlayer _player;
    private readonly Lazy<IFieldUpkeep> _upkeep;
    private readonly MonsterQueries _monsters;
    private readonly Lazy<INearbyFight> _fight;

    /// <summary>The clear round her, fighting through <paramref name="fight"/>.</summary>
    /// <param name="walk">The retreat (nothing done while retreating).</param>
    /// <param name="player">Her, read afresh at a safe point.</param>
    /// <param name="upkeep">The survival check, taken late.</param>
    /// <param name="monsters">The enemies near her.</param>
    /// <param name="fight">The fight near her, taken late.</param>
    public AroundClearer(IWalkState walk, HeartbeatPlayer player, Lazy<IFieldUpkeep> upkeep, MonsterQueries monsters, Lazy<INearbyFight> fight)
    {
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(upkeep);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(fight);
        (_walk, _player, _upkeep, _monsters, _fight) = (walk, player, upkeep, monsters, fight);
    }

    /// <summary>What the monsters close by are to her (null: any is fought). With it, the way in is taken beside those that are no danger.</summary>
    public Engagement? Engagement { get; init; }

    /// <summary>
    /// What stands round a way into a level (<paramref name="spot"/>) fought from where she is before she goes to it, when it would
    /// be deadly to her in the moment she needs there; what is left of it then (<see cref="ThreatGrade.Deadly"/>: not to be
    /// entered). Nothing on a retreat: the way out is taken whatever stands there.
    /// </summary>
    /// <param name="spot">Where the way in is.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    // (A way in is a landing too. Travincal, Nightmare, 2026-12-14, 19:22:39: the stairs clicked with the council round them, 220%
    // of her life by the assessment's own word, and she died between the click and the stairs.)
    public async Task<ThreatReport> ClearWayInAsync(Point spot, CancellationToken cancellationToken = default)
    {
        var left = new StrongBox<ThreatReport>(ThreatReport.None);
        await Runner.RunAsync(ClearWayIn(spot, left), cancellationToken: cancellationToken).ConfigureAwait(false);
        return left.Value ?? ThreatReport.None;
    }

    /// <summary>
    /// <see cref="ClearWayInAsync"/> as a routine (docs/architecture/supervisor.md 7.4): a mark before each fight with what
    /// guards the way in; <paramref name="left"/> says at its end what is left of it.
    /// </summary>
    /// <param name="spot">Where the way in is.</param>
    /// <param name="left">Set at the end: what is left round it.</param>
    public Routine ClearWayIn(Point spot, StrongBox<ThreatReport> left)
    {
        ArgumentNullException.ThrowIfNull(left);
        return cancellationToken => ClearWayInCore(spot, left, cancellationToken);
    }

    private async IAsyncEnumerable<RoutineMark> ClearWayInCore(Point spot, StrongBox<ThreatReport> left, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        left.Value = ThreatReport.None;
        if (Engagement is not { } engagement || _walk.Retreating)
            yield break;
        for (var fights = 0; ; fights++)
        {
            var me = _player.Player();
            var there = engagement.At(me, spot, RoundWayIn, ThreatStay.Passing);
            left.Value = there;
            if (there.Grade < ThreatGrade.Deadly || fights == MostFights)
                yield break;
            await foreach (var mark in Routines.Under("fighting what guards the way in", NearbyFights.Within(_fight.Value, Math.Min(FightsFrom, (int)me.Position.DistanceTo(spot) + RoundWayIn)))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }
    }

    // What is at her within the moment a click, the last steps and the load's start take; how often and from how far it is fought.
    private const int RoundWayIn = 12, MostFights = 4, FightsFrom = 35;

    /// <summary>A potion when needed, and the monsters within 8 fought within 10 (nothing on a retreat).</summary>
    /// <param name="cancellationToken">Ends the waits early.</param>
    // While searching the screen for a warp (seconds of cursor moves): a potion when needed (and out of the game when it
    // is too much), and the monsters close by fought.
    public Task ClearAroundAsync(CancellationToken cancellationToken = default) =>
        Runner.RunAsync(ClearAround(), cancellationToken: cancellationToken);

    /// <summary><see cref="ClearAroundAsync"/> as a routine: a safe point before the potion, a mark before the fight.</summary>
    public Routine ClearAround() => ClearAroundCore;

    private async IAsyncEnumerable<RoutineMark> ClearAroundCore([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (_walk.Retreating)
            yield break;
        var me = _player.Player();
        // (The potion tells the panel itself, if one is drunk.)
        yield return new RoutineMark("");
        await _upkeep.Value.DrinkIfNeededAsync(me, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (Engagement is { Purpose: not FieldPurpose.Monsters } passing ? passing.At(me, me.Position, 12, ThreatStay.Working).IsDanger : _monsters.Enemies(me.Position, 8).Any())
        {
            await foreach (var mark in Routines.Under("fighting what is close by", NearbyFights.Within(_fight.Value, 10))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }
    }
}
