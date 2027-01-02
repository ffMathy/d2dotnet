using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Navigation;

// Stage 69 (step 12) of the architecture's migration: the SampleBot's Bot.ClearAroundAsync (Bot.Travel.cs), which the
// WarpTraveler asked through ILegacyNavigation.ClearAroundAsync before each attempt at a warp, moved verbatim with its
// comment. What changed: the retreat is the IWalkState's (was Bot.Retreating), them the HeartbeatPlayer's (Bot.Player()),
// the drink the IFieldUpkeep's (Bot.DrinkIfNeededAsync's), the enemies the MonsterQueries' (Bot.Enemies) and the fight
// the INearbyFight's (Bot.FightNearbyAsync's: the AreaClearer); the upkeep and the fight are taken late (Lazy), as the
// walk takes them: the upkeep's town trips and the fight both walk, and the walk travels.

/// <summary>Before each attempt at a warp: a potion when needed, and the monsters close by fought (nothing on a retreat).</summary>
public sealed class AroundClearer
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    private readonly IWalkState _walk;
    private readonly HeartbeatPlayer _player;
    private readonly Lazy<IFieldUpkeep> _upkeep;
    private readonly MonsterQueries _monsters;
    private readonly Wolverine.IMessageBus _bus;

    /// <summary>The clear round them, fighting by the ClearAround sent on <paramref name="bus"/>.</summary>
    /// <param name="walk">The retreat (nothing done while retreating).</param>
    /// <param name="player">Them, read afresh at a safe point.</param>
    /// <param name="upkeep">The survival check, taken late.</param>
    /// <param name="monsters">The enemies near them.</param>
    /// <param name="bus">The commands' bus: the fight near them.</param>
    public AroundClearer(IWalkState walk, HeartbeatPlayer player, Lazy<IFieldUpkeep> upkeep, MonsterQueries monsters, Wolverine.IMessageBus bus)
    {
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(upkeep);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(bus);
        (_walk, _player, _upkeep, _monsters, _bus) = (walk, player, upkeep, monsters, bus);
    }

    /// <summary>What the monsters close by are to them (null: any is fought). With it, the way in is taken beside those that are no danger.</summary>
    public Engagement? Engagement { get; init; }

    /// <summary>What guards a way in led off it, where fighting it would be deadly as well (null: fought).</summary>
    public Lazy<Combat.LeadOff>? LeadOff { get; init; }

    // Beside the way in, near enough to click it or for one last step: after its guards were led off it is taken at once, before they are back.
    internal const int BesideIt = 9;

    /// <summary>
    /// What stands round a way into a level (<paramref name="spot"/>) led off it, or fought from where the character is, before the character goes to it, when it would
    /// be deadly to them in the moment the character needs there; what is left of it then (<see cref="ThreatGrade.Deadly"/>: not to be
    /// entered). Nothing on a retreat: the way out is taken whatever stands there.
    /// </summary>
    /// <param name="spot">Where the way in is.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    // (A way in is a landing too. Travincal, Nightmare, 2026-12-14, 19:22:39: the stairs clicked with the council round them, 220%
    // of their life by the assessment's own word, and the character died between the click and the stairs.)
    // (A mark before each fight with what guards the way in.)
    public Task<ThreatReport> ClearWayInAsync(Point spot, CancellationToken cancellationToken = default) => ClearWayInAsync(spot, fight: true, cancellationToken);

    /// <summary>As <see cref="ClearWayInAsync(Point, CancellationToken)"/>; without <paramref name="fight"/> its guards are led off it at most, by one who can, and not fought.</summary>
    internal async Task<ThreatReport> ClearWayInAsync(Point spot, bool fight, CancellationToken cancellationToken) =>
        // (A run of its own: the step shown before it comes back after it.)
        (await Steps.RunForAsync(ct => ClearWayInCoreAsync(spot, fight, ct), cancellationToken: cancellationToken).ConfigureAwait(false)).Value!;

    private async Task<ThreatReport> ClearWayInCoreAsync(Point spot, bool fight, CancellationToken cancellationToken)
    {
        if (Engagement is not { } engagement || _walk.Retreating)
            return ThreatReport.None;
        for (var fights = 0; ; fights++)
        {
            var me = _player.Player();
            var there = engagement.At(me, spot, RoundWayIn, ThreatStay.Passing);
            if (there.Grade < ThreatGrade.Deadly || fights == MostFights || (LeadOff?.Value.JustLedOff(spot) == true && me.Position.DistanceTo(spot) <= BesideIt))
                return there;
            // (Nobody has to be killed to go through a door: Thresh Socket, immune to cold, three quarters of all fire kept off, stands by the Crystalline Passage. 21 casts in 24 s
            // took 13 % of its life, its curse and lightning 47 % of the character's in 2 s, and the game was left; run4248 11:40:06-11:40:30, 27 December 2026.)
            if (fights == 0 && LeadOff is { } lead && engagement.At(me, me.Position, FightsFrom, ThreatStay.Fighting).Grade >= ThreatGrade.Deadly
                // (Beside it after that, it is taken whether they came along or not: a click, not a stay. One step from the way into the Frozen River at full life, "4 still about
                // it", the character turned to fight four champion Infels and was out of the game 10 s later; run4250 12:09:16-12:09:26, 27 December 2026.)
                && (await lead.Value.OffAsync(spot, "way in", atLeast: 1, cancellationToken).ConfigureAwait(false)
                    || lead.Value.JustLedOff(spot) && _player.Player().Position.DistanceTo(spot) <= BesideIt))
                return engagement.At(_player.Player(), spot, RoundWayIn, ThreatStay.Passing);

            // (On foot, on a journey without a fight, the stairs are what the run is for: 39 steps from the Durance's at full life the character stopped to fight the High
            // Council that guards them, and went home at 57 % 12 s later; run4362 17:15:30-42, 28 December 2026.)
            // (Not into a crowd round them: of the ways in taken all the same with five guards or fewer 15 of 21 led in and no game was lost, with nine or ten one of 7, and four games
            // were. Icehawk Riftwing's bats by the stairs of Kurast's sewers, ten of them, run into three times in eleven minutes with the level's others behind: 100 % to 47 % in
            // 2 s; run4575 07:48:16, run4576 07:57:02 and 07:58:55, 31 December 2026.)
            if (!fight && LeadOff?.Value.Can() != true && !IsCrowded(spot))
                return there;
            using (Steps.Task("fighting what guards the way in"))
                await _bus.InvokeAsync(new Combat.ClearAround(Math.Min(FightsFrom, (int)me.Position.DistanceTo(spot) + RoundWayIn)), cancellationToken).ConfigureAwait(false);
        }
    }

    // What is at them within the moment a click, the last steps and the load's start take; how often and from how far it is fought.
    private const int RoundWayIn = 12, MostFights = 4, FightsFrom = 35;

    // So many round a way in fill it: nobody on foot gets between them to it.
    private const int Crowd = 7;

    /// <summary>Whether so many stand round <paramref name="spot"/> that nobody on foot gets between them to it.</summary>
    /// <param name="spot">Where the way in is.</param>
    internal bool IsCrowded(Point spot) => _monsters.Enemies(spot, RoundWayIn).Count() >= Crowd;

    /// <summary>A potion when needed, and the monsters within 8 fought within 10 (nothing on a retreat).</summary>
    /// <param name="cancellationToken">Ends the waits early.</param>
    // While searching the screen for a warp (seconds of cursor moves): a potion when needed (and out of the game when it
    // is too much), and the monsters close by fought.
    // (A safe point before the potion, a mark before the fight.)
    public async Task ClearAroundAsync(CancellationToken cancellationToken = default) =>
        // (A run of its own: the step shown before it comes back after it.)
        await Steps.RunAsync(ct => ClearAroundCoreAsync(ct), cancellationToken: cancellationToken).ConfigureAwait(false);

    private async Task ClearAroundCoreAsync(CancellationToken cancellationToken)
    {
        if (_walk.Retreating)
            return;
        var me = _player.Player();
        // (The potion tells the panel itself, if one is drunk.)
        await Steps.MarkAsync("", cancellationToken).ConfigureAwait(false);
        await _upkeep.Value.DrinkIfNeededAsync(me, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (Engagement is { Purpose: not FieldPurpose.Monsters } passing ? passing.At(me, me.Position, 12, ThreatStay.Working).IsDanger : _monsters.Enemies(me.Position, 8).Any())
        {
            using (Steps.Task("fighting what is close by"))
                await _bus.InvokeAsync(new Combat.ClearAround(10), cancellationToken).ConfigureAwait(false);
        }
    }
}
