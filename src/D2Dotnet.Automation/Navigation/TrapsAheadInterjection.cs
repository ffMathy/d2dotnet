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

    // The rounds thrown at the packs ahead before the walk goes on, and the looks without a loss of life before one is taken for nothing.
    private const int Rounds = 4;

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
        for (var round = 0; round < Rounds; round++)
        {
            var me = _player.Player();
            var style = _profiles.For(me).Style;
            if (TrapPlacement.SkillFrom(_profiles.For(me).Skills.Attacks, s => me.Skills.TryGetValue(s, out var p) && p.Learned > 0 && _mana.CanCast(me, s, false) && _cast.CanSelect(me, s)) is not { } trap)
                return;
            var (reach, grid) = (Reach(trap), _grid.GridHere());
            var about = _monsters.Enemies(me.Position, style.CastRange + reach).ToList();
            if (FirstOf(about, m => !_monsters.IsImmune(me, m) && !TrapPlacement.DoesNothingTo(_monsters, me, m, trap), me.Position, context.Session.LastPath ?? []) is not { } target
                || TrapPlacement.Spot(me.Position, target.Position, grid, style.CastRange, reach) is not { } spot)
                return;
            await Steps.MarkAsync("throwing traps ahead at the pack on the way", cancellationToken).ConfigureAwait(false);
            var laid = 0;
            while (laid < Math.Clamp(style.Traps, 1, TrapPlacement.MaxTraps) && !Met() && _mana.CanCast(_player.Player(), trap, false)
                && await _cast.AtSpotAsync(_player.Player(), spot, trap, "TrapsAhead", cancellationToken).ConfigureAwait(false))
                laid++;
            if (laid == 0)
                return;

            // While they lose life to the traps they stay where they are, or come: then the fight on the way has them.
            var (left, began, since) = (LifeOf(target), Now(), Now());
            var taken = false;
            while (!Met() && Now() - began < Longest && Now() - since < LayTraps.Wait * TrapPlacement.Unhurt)
            {
                await _clock.DelayAsync(LayTraps.Wait, "TrapsAhead", cancellationToken: cancellationToken).ConfigureAwait(false);
                if (LifeOf(target) is var now && now >= left)
                    continue;
                (left, since, taken) = (now, Now(), true);
            }

            NavigationLog.Line(_logger, $"{laid} traps thrown ahead at {target.Class} {target.Id.Value}, {me.Position.DistanceTo(target.Position):F0} off: {(taken ? "they lose life to them" : "nothing taken yet")}{(Met() ? ", and come" : "")}.");
            if (Met())
                return;
            if (!taken)
            {
                _forNothing = (me.Area, me.Position);
                return;
            }
        }
    }

    private DateTimeOffset Now() => _clock.Time.GetUtcNow();

    // Those near enough for the fight on the way.
    private bool Met() => _monsters.Enemies(_player.Player().Position, ThreatTracker.FightRange).Any();

    // The life of all those round the one the traps are for, in percent.
    private long LifeOf(Monster target) => _monsters.Enemies(target.Position, Together).Sum(m => (long)(m.LifePercent ?? 100));

    /// <summary>
    /// The one of a pack ahead the traps are thrown for: the nearest beside the next steps of the way with others about it, or a leader; null when none stands there, or
    /// when somebody is near enough to be fought.
    /// </summary>
    internal static Monster? FirstOf(IReadOnlyList<Monster> about, Func<Monster, bool> hurt, Point character, IReadOnlyList<Point> path)
    {
        if (path.Count == 0 || about.Any(m => m.Position.DistanceTo(character) <= ThreatTracker.FightRange))
            return null;
        var from = Enumerable.Range(0, path.Count).MinBy(i => path[i].DistanceTo(character));
        var ahead = path.Skip(from).Take(Ahead).ToList();
        return about.Where(m => hurt(m) && ahead.Any(p => p.DistanceTo(m.Position) <= Beside)
                && (m.Type is MonsterType.Unique or MonsterType.SuperUnique or MonsterType.Champion || about.Count(o => o.Position.DistanceTo(m.Position) <= Together) >= Pack))
            .MinBy(m => m.Position.DistanceTo(character));
    }
}
