using System.Collections.Frozen;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

/// <summary>
/// A trapper's traps thrown at a pack on the way before it is met, in a level they were driven out of before: as far ahead as they throw, from where the traps see it,
/// round after round while it loses life to them. Whoever comes for the character then runs into traps that stand already.
/// </summary>
public sealed class TrapsAheadInterjection : IInterjection
{
    // (Fifteen of 24 flights from the River of Flame in one night came before one monster was dead: Pit Lords and Maw Fiends 18 off at a run are at arm's length in a second and
    // a half, five traps take two; run4494 04:45:49-04:48:50, 30 December 2026. Trapper guides throw the traps ahead at the screen's edge and stay behind them: Maxroll's
    // Lightning Sentry Assassin, DiabloBytes' Lightning Trapsin.)

    // How far along the way ahead a pack counts, how far beside it, how many make a pack and how near each other they stand.
    private const int Ahead = 45, Beside = 12, Pack = 3, Together = 10;

    // One this near is fought, whoever comes behind; one farther off is no reason to let a pack behind it come unhurt.
    // (A Pit Lord alone 17 off kept the traps from being thrown, and its leader's pack of five was upon the character 2 s later: 87 % of their life to 56 % in
    // half a second, and the game given up; run4499 07:15:33-07:15:36, 30 December 2026.)
    private const int UponThem = 10;

    // The rounds thrown at the packs ahead before the walk goes on: a cap only, as they end with the pack, or once one takes nothing.
    // (Four killed 26 in the Halls of Pain from 33 off without a scratch; with those done, the walk went on at 8 % mana to the pack that was left, five of the traps still
    // shooting at it: nine round the character, not one trap standing, 100 % of their life to 46 % in 4 s; run4526 17:15:46-17:16:12, 30 December 2026.)
    private const int Rounds = 12;

    // How far on another round is tried after one that took nothing from anyone.
    private const int GoneOn = 12;

    // (A cap: a sentry has fired all its shots by then.)
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(5);

    private readonly HeartbeatPlayer _player;
    private readonly MonsterQueries _monsters;
    private readonly SkillMana _mana;
    private readonly SkillCast _cast;
    private readonly ICharacterProfileProvider _profiles;
    private readonly IPlayerGrid _grid;
    private readonly IGameClock _clock;
    private readonly Func<AreaId, bool> _drivenOutOf;
    private readonly ILogger _logger;
    private (AreaId Area, Point At)? _forNothing;

    /// <summary>Throws the traps through <paramref name="cast"/> in the levels <paramref name="drivenOutOf"/> names.</summary>
    /// <param name="player">The character.</param>
    /// <param name="monsters">The monsters ahead.</param>
    /// <param name="mana">Whether the character has a trap's mana.</param>
    /// <param name="cast">The casts at the spot.</param>
    /// <param name="profiles">Their style and table.</param>
    /// <param name="grid">What the traps see past.</param>
    /// <param name="clock">The wait while the traps shoot.</param>
    /// <param name="drivenOutOf">Whether the character was driven out of a level (<see cref="Town.PortalTracker.ComesAlong"/>).</param>
    /// <param name="logger">The log lines.</param>
    public TrapsAheadInterjection(HeartbeatPlayer player, MonsterQueries monsters, SkillMana mana, SkillCast cast, ICharacterProfileProvider profiles, IPlayerGrid grid,
        IGameClock clock, Func<AreaId, bool> drivenOutOf, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(cast);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(drivenOutOf);
        (_player, _monsters, _mana, _cast, _profiles, _grid, _clock, _drivenOutOf) = (player, monsters, mana, cast, profiles, grid, clock, drivenOutOf);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>Its checkpoints, which tell the panel.</summary>
    public required StepScope Steps { get; init; }

    /// <summary>How far a trap of a skill looks for a target (<see cref="TrapPlacement.Reach"/>).</summary>
    public required Func<SkillId, int> Reach { get; init; }

    /// <summary>Opens a way out where the character stands, when the last one is some way behind (<see cref="Town.TownPortalService.BringPortalIntoFightAsync"/>): once the traps are thrown, before the pack is there; null: never.</summary>
    // (Four champion Infidels thrown at from 20 off with the portal some twenty steps back, 2 s later among them with no room to open one, and the game left at 46 % life with it 30 off;
    // run4525 16:49:52-16:49:57, 30 December 2026.)
    public Func<CancellationToken, Task>? WayOut { get; init; }

    /// <inheritdoc/>
    /// <remarks>After the portal brought along (50), before the fight on the way (100).</remarks>
    public int Priority => 90;

    /// <inheritdoc/>
    public bool Wants(InterjectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var me = _player.Player();
        return context.Session.LastPath is not null && _profiles.For(me).Style.Kind == CombatKind.Trapper && _drivenOutOf(me.Area)
            && !(_forNothing is { } last && last.Area == me.Area && last.At.DistanceTo(me.Position) < GoneOn);
    }

    /// <inheritdoc/>
    public async Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        IReadOnlySet<UnitId> losing = FrozenSet<UnitId>.Empty;
        for (var round = 0; round < Rounds; round++)
        {
            var me = _player.Player();
            var style = _profiles.For(me).Style;
            if (TrapPlacement.SkillFrom(_profiles.For(me).Skills.Attacks, s => me.Skills.TryGetValue(s, out var p) && p.Learned > 0 && _mana.CanCast(me, s, false) && _cast.CanSelect(me, s)) is not { } trap)
                return;
            var (reach, grid) = (Reach(trap), _grid.GridHere());
            var about = _monsters.Enemies(me.Position, style.CastRange + reach).ToList();
            // (The nearest of them with a spot that sees it: one behind a corner does not end it for the others.)
            var (target, spot) = AllOf(about, m => !_monsters.IsImmune(me, m) && !TrapPlacement.DoesNothingTo(_monsters, me, m, trap), me.Position, context.Session.LastPath ?? [], losing)
                .Select(m => (Target: (Monster?)m, Spot: TrapPlacement.Spot(me.Position, m.Position, grid, style.CastRange, reach))).FirstOrDefault(s => s.Spot is not null);
            if (target is null || spot is not { } at)
            {
                if (round > 0)
                    NavigationLog.Line(_logger, $"No more traps thrown ahead after {round}: {about.Count} within {style.CastRange + reach}, the nearest {about.Select(m => m.Position.DistanceTo(me.Position)).DefaultIfEmpty(-1).Min():F0} off, {about.Count(m => losing.Contains(m.Id))} of those who lost life to them.");
                return;
            }

            await Steps.MarkAsync("throwing traps ahead at the pack on the way", cancellationToken).ConfigureAwait(false);
            var laid = 0;
            while (laid < Math.Clamp(style.Traps, 1, TrapPlacement.MaxTraps) && !Met() && _mana.CanCast(_player.Player(), trap, false)
                && await _cast.AtSpotAsync(_player.Player(), at, trap, "TrapsAhead", cancellationToken).ConfigureAwait(false))
                laid++;
            if (laid == 0)
                return;
            if (WayOut is { } wayOut)
                await wayOut(cancellationToken).ConfigureAwait(false);

            // While they lose life to the traps they stay where they are, or come: then the fight on the way has them.
            var before = _monsters.Enemies(target.Position, Together).ToDictionary(m => m.Id, m => m.LifePercent ?? 100);
            var (left, began, since) = (LifeOf(target), Now(), Now());
            var taken = false;
            while (!Met() && Now() - began < Longest && Now() - since < LayTraps.Wait * TrapPlacement.Unhurt)
            {
                await _clock.DelayAsync(LayTraps.Wait, "TrapsAhead", cancellationToken: cancellationToken).ConfigureAwait(false);
                if (LifeOf(target) is var now && now >= left)
                    continue;
                (left, since, taken) = (now, Now(), true);
                // (Nobody left there, dead or gone: nothing to wait for. A lone archer 33 off, and 1.5 s more stood after it; run4519 15:13:40-15:13:45, 30 December 2026.)
                if (now == 0 && !_monsters.Enemies(target.Position, Together).Any())
                    break;
            }

            NavigationLog.Line(_logger, $"{laid} traps thrown ahead at {target.Class} {target.Id.Value}, {me.Position.DistanceTo(target.Position):F0} off: {(taken ? "they lose life to them" : "nothing taken yet")}{(Met() ? ", and come" : "")}.");
            if (Met())
                return;
            if (!taken)
            {
                _forNothing = (me.Area, me.Position);
                return;
            }

            await ManaForARoundAsync(trap, style.Traps, cancellationToken).ConfigureAwait(false);
            losing = _monsters.Enemies(me.Position, style.CastRange + reach).Where(m => before.TryGetValue(m.Id, out var had) && m.LifePercent < had).Select(m => m.Id).ToFrozenSet();
        }
    }

    // Mana for the next round, before the walk goes on to what is left of the pack with none: a potion's, drunk at these waits, or what comes back by itself.
    private async Task ManaForARoundAsync(SkillId trap, int traps, CancellationToken cancellationToken)
    {
        for (var began = Now(); Short(_player.Player()) && !Met() && Now() - began < Longest;)
            await _clock.DelayAsync(LayTraps.Wait, "TrapsAhead.Mana", cancellationToken: cancellationToken).ConfigureAwait(false);

        bool Short(MainPlayer me) => IsShort(me.GetStat(StatId.Mana) ?? 0, me.GetStat(StatId.MaxMana) ?? 0, _mana.ManaCostOf(me, trap), traps);
    }

    /// <summary>Whether <paramref name="mana"/> does not pay for a round of <paramref name="traps"/>, though the character can have as much.</summary>
    internal static bool IsShort(double mana, double most, double cost, int traps) => Math.Min(cost * Math.Clamp(traps, 1, TrapPlacement.MaxTraps), most) > mana;

    private DateTimeOffset Now() => _clock.Time.GetUtcNow();

    // Those near enough for the fight on the way.
    private bool Met()
    {
        var me = _player.Player().Position;
        return AreMet([.. _monsters.Enemies(me, ThreatTracker.FightRange + Together)], me);
    }

    private static bool AreMet(IReadOnlyList<Monster> about, Point character) =>
        about.Any(m => m.Position.DistanceTo(character) is var off && (off <= UponThem
            || off <= ThreatTracker.FightRange && about.Count(o => o.Position.DistanceTo(m.Position) <= Together) >= Pack));

    // The life of all those round the one the traps are for, in percent.
    private long LifeOf(Monster target) => _monsters.Enemies(target.Position, Together).Sum(m => (long)(m.LifePercent ?? 100));

    /// <summary>
    /// The one of a pack ahead the traps are thrown for: the nearest beside the next steps of the way with others about it, or a leader; null when none stands there, or
    /// when somebody is near enough to be fought.
    /// </summary>
    internal static Monster? FirstOf(IReadOnlyList<Monster> about, Func<Monster, bool> hurt, Point character, IReadOnlyList<Point> path) =>
        AllOf(about, hurt, character, path, FrozenSet<UnitId>.Empty).FirstOrDefault();

    /// <summary>All of them, the nearest first; whoever is <paramref name="losing"/> life to the last round is one of them wherever they stand.</summary>
    // (Four champion Urdars lost a third of their life to one round from 37 off; no second was thrown, the character walked on to them, and lost 56 % of theirs in 2 s;
    // run4499 07:17:52-07:18:04, 30 December 2026. Their resistance said 95 %, for which nothing is thrown: what was seen counts before what is reckoned.)
    internal static IReadOnlyList<Monster> AllOf(IReadOnlyList<Monster> about, Func<Monster, bool> hurt, Point character, IReadOnlyList<Point> path, IReadOnlySet<UnitId> losing)
    {
        if (path.Count == 0 || AreMet(about, character))
            return [];
        var from = Enumerable.Range(0, path.Count).MinBy(i => path[i].DistanceTo(character));
        var ahead = path.Skip(from).Take(Ahead).ToList();
        return [.. about.Where(m => losing.Contains(m.Id) || (hurt(m) && (ahead.Any(p => p.DistanceTo(m.Position) <= Beside)
                && (m.Type is MonsterType.Unique or MonsterType.SuperUnique or MonsterType.Champion || about.Count(o => o.Position.DistanceTo(m.Position) <= Together) >= Pack))))
            .OrderBy(m => m.Position.DistanceTo(character))];
    }
}
