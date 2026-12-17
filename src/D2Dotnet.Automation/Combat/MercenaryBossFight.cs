using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// (2026-12-14: the Grand Vizier of Chaos is fire enchanted on a class of 75 fire resistance in Nightmare (superuniques.txt's
// mods 5 and 9, monstats.txt's fingermage3): immune to fire in every game, and Diablo does not come while he lives. He was
// "left for another game", as a boss whose modifiers are rolled anew may be; a Fire Sorceress never got past him.)

/// <summary>
/// A boss none of her attacks hurts, killed by her mercenary: she fights what she can about him, stays near enough for the
/// mercenary to fight him (he follows her) and out of the boss's reach, until he is dead.
/// </summary>
public sealed class MercenaryBossFight
{
    private RoutineRunner? _runner;

    /// <summary>Runs the fight when it is not nested in another routine: the one runner from dependency injection; left unset, one with the reporter.</summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(_reporter); init => _runner = value; }

    /// <summary>What she takes a share of its life with from where she stands (Static Field: no fire immune is immune to it), or none.</summary>
    public LifeShare? Share { get; init; }

    /// <summary>How far from the boss she stays: nearer than <see cref="Close"/> she steps off, beyond <see cref="Far"/> she comes up.</summary>
    public const int Close = 9, Far = 18;

    // How near she comes to guards that nothing of hers hurts: they are not at her before she has seen them come.
    private const int KeptOff = Close + 4;

    /// <summary>How near her what she can hurt is fought first.</summary>
    public const int Guards = 20;

    // Out of sight for less than Following, the mercenary is on his way: he comes after her a moment later than her hop.
    // (One read without him was his death, and cost one of the two trips to town for him.)
    // No life off the boss for this long: the mercenary does not get him down (his life comes back as fast).
    private static readonly TimeSpan NoProgress = TimeSpan.FromSeconds(60), Following = TimeSpan.FromSeconds(3), LogEvery = TimeSpan.FromSeconds(5),
        OffAgain = TimeSpan.FromSeconds(1);

    private readonly GameReader _reader;
    private readonly MonsterQueries _monsters;
    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly IMonsterFight _monsterFight;
    private readonly IWalker _walker;
    private readonly ICharacterProfileProvider _profiles;
    private readonly IActivityReporter _reporter;
    private readonly IGameClock _clock;
    private readonly SummonersFirstSelector _selector;
    private readonly ILogger _logger;

    /// <summary>The boss left to her mercenary.</summary>
    /// <param name="reader">The boss's and the mercenary's reads.</param>
    /// <param name="monsters">Which monsters she cannot hurt.</param>
    /// <param name="player">Her, read afresh at a safe point (her potions and the mercenary's).</param>
    /// <param name="grid">The walkable grid of the level she stands in.</param>
    /// <param name="monsterFight">The fight of one monster (the boss's guards).</param>
    /// <param name="walker">The walk up to the boss, and off him.</param>
    /// <param name="profiles">Her profile: whether what she cannot hurt is left to the mercenary.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="clock">The times of the fight.</param>
    /// <param name="logger">The log lines.</param>
    public MercenaryBossFight(GameReader reader, MonsterQueries monsters, HeartbeatPlayer player, IPlayerGrid grid, IMonsterFight monsterFight,
        IWalker walker, ICharacterProfileProvider profiles, IActivityReporter reporter, IGameClock clock, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(monsterFight);
        ArgumentNullException.ThrowIfNull(walker);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_reader, _monsters, _player, _grid, _monsterFight, _walker) = (reader, monsters, player, grid, monsterFight, walker);
        (_profiles, _reporter, _clock) = (profiles, reporter, clock);
        _selector = new SummonersFirstSelector(monsters);
        _logger = logger ?? NullLogger.Instance;
    }

    private Monster? Mercenary() => _reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.LifePercent > 0);

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    private void Log(string line) => CombatLog.Line(_logger, line);

    // His body, or his life read as none.
    private bool MercenaryDead() => Mercenary() is null && _reader.ReadMonsters().Any(m => m.IsMercenary && m.LifePercent == 0);

    /// <summary>True when her profile leaves what she cannot hurt to the mercenary, and he is not seen dead (he may be a moment behind her).</summary>
    public bool CanFight(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return _profiles.For(player).Immunity.Mercenary && !MercenaryDead();
    }

    /// <summary>
    /// The boss <paramref name="isBoss"/> picks fought by the mercenary until it is dead or out of sight (true), or until he
    /// is dead himself or takes nothing off it (false).
    /// </summary>
    public async Task<bool> FightAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken = default)
    {
        var won = new StrongBox<bool>();
        await Runner.RunAsync(Fight(isBoss, name, won), cancellationToken: cancellationToken).ConfigureAwait(false);
        return won.Value;
    }

    /// <summary>
    /// <see cref="FightAsync"/> as a routine (docs/architecture/supervisor.md 7.4): her walks and her fights with the guards
    /// nested, a mark at each look; whether the boss died put in <paramref name="won"/>.
    /// </summary>
    /// <param name="isBoss">Tells the boss.</param>
    /// <param name="name">The boss's name, for the panel.</param>
    /// <param name="won">True when the boss died.</param>
    public Routine Fight(Func<Monster, bool> isBoss, string name, StrongBox<bool> won)
    {
        ArgumentNullException.ThrowIfNull(isBoss);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(won);
        return cancellationToken => FightCore(isBoss, name, won, cancellationToken);
    }

    private async IAsyncEnumerable<RoutineMark> FightCore(Func<Monster, bool> isBoss, string name, StrongBox<bool> won, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var fought = new Dictionary<UnitId, int>();
        var (least, lessAt, loggedAt, started, stepped, besideAt) = (int.MaxValue, Now(), Now(), Now(), DateTime.MinValue, Now());
        Log($"{name} resists every skill she has: her mercenary fights it, she stays near.");
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var me = _player.Player();
                var about = _reader.ReadMonsters();
                if (about.FirstOrDefault(isBoss) is not { } boss || boss.LifePercent is null or 0)
                    { won.Value = true; yield break; }
                yield return new RoutineMark($"her mercenary fights {name}, whom nothing of hers hurts ({boss.LifePercent}% life left)");
                var now = Now();
                if (boss.GetStat(StatId.Life) is { } life && life < least)
                    (least, lessAt) = (life, now);
                var mercenary = Mercenary();
                if (mercenary is not null)
                    besideAt = now;
                else if (MercenaryDead() || now - besideAt >= Following)
                {
                    Log($"{name}: her mercenary is {(MercenaryDead() ? "dead" : "gone")} after {(now - started).TotalSeconds:0} s, {boss.LifePercent}% of the boss left.");
                    { won.Value = false; yield break; }
                }

                if (mercenary is not null && now - loggedAt >= LogEvery)
                {
                    loggedAt = now;
                    Log($"{name}: {boss.LifePercent}% life left after {(now - started).TotalSeconds:0} s; the mercenary at {mercenary.LifePercent}%, {mercenary.Position.DistanceTo(boss.Position):0} from it, she {me.Position.DistanceTo(boss.Position):0}.");
                }

                // On her are those she cannot hurt, the boss's own guard among them: nothing thins them out, so off at once to
                // the ground farthest from them all. (The Infector of Souls's Venom Lords, Nightmare, 2026-12-14, 14:08:55: she
                // stood among ten of them for the second it took, dead from 75%; only how near the boss was had been looked at.)
                if (OnHer(me, about, Close)
                    && now - stepped > OffAgain
                    && OutOfThePack.Landing(_grid.GridHere(), me.Position, [.. about.Where(m => m.IsEnemy && m.LifePercent > 0).Select(m => m.Position)]) is { } clear)
                {
                    stepped = now;
                    Log($"{name}: those about him are on her (life {me.LifePercent}%): off them, {clear.DistanceTo(me.Position):0} away.");
                    await foreach (var mark in Walks.To(_walker, _grid.GridHere(), clear, arriveWithin: 3, fight: false, what: $"off those about {name}")(cancellationToken)
                                       .WithCancellation(cancellationToken).ConfigureAwait(false))
                        yield return mark;
                    continue;
                }

                // What she can hurt about her: hers to fight, so that he is left to the boss.
                var guards = about.Where(m => m.IsEnemy && !isBoss(m) && m.Position.DistanceTo(me.Position) <= Guards
                                              && fought.GetValueOrDefault(m.Id) < 8 && !_monsters.IsImmune(me, m)).ToList();
                if (guards.Count > 0 && _selector.Next(me, _grid.GridHere(), guards) is { } guard)
                {
                    fought[guard.Id] = fought.GetValueOrDefault(guard.Id) + 1;
                    await foreach (var mark in Fights.With(_monsterFight, guard.Id, seconds: 12)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                        yield return mark;
                    // (Nor was he looked for meanwhile: the moment he has to come up begins anew.)
                    lessAt = besideAt = Now();
                    continue;
                }

                // Up to him for a share of his life, while it takes one (in Hell down to half of it): the guides' way with a Countess
                // none of a fire and cold Sorceress's skills hurts, her mercenary's work halved. Its reach at a point or two is
                // well inside where she keeps from him, so she steps in for the cast, and off again below. (16 December 2026: six
                // Countess fights of 38 s and more without one cast.)
                if (Share?.ReachFor(me, boss) is { } reach && reach > 1 && me.Position.DistanceTo(boss.Position) > reach - 1 && !OnHer(me, about, KeptOff))
                {
                    yield return new RoutineMark($"up to {name} for a share of its life ({boss.LifePercent}% left), her mercenary at it");
                    await foreach (var mark in Walks.To(_walker, _grid.GridHere(), boss.Position, arriveWithin: Math.Max(1, reach - 1), fight: false,
                                       until: () => _reader.ReadMonsters().FirstOrDefault(isBoss) is not { } b || _player.Player().Position.DistanceTo(b.Position) <= reach - 1
                                           || OnHer(_player.Player(), _reader.ReadMonsters(), KeptOff), what: name)(cancellationToken)
                                       .WithCancellation(cancellationToken).ConfigureAwait(false))
                        yield return mark;
                    stepped = Now();
                    continue;
                }

                if (Share is not null && await Share.CastAsync(me, cancellationToken).ConfigureAwait(false))
                    continue;

                if (now - lessAt > NoProgress)
                {
                    Log($"{name}: the mercenary took nothing off it for {NoProgress.TotalSeconds:0} s, {boss.LifePercent}% left.");
                    { won.Value = false; yield break; }
                }

                // (Back near him only as far as his guards let her: straight in among them again she was off once more a second later.)
                var off = me.Position.DistanceTo(boss.Position);
                if (off > Far && !OnHer(me, about, KeptOff))
                {
                    await foreach (var mark in Walks.To(_walker, _grid.GridHere(), boss.Position, arriveWithin: Far - 4, fight: true,
                                       until: () => _reader.ReadMonsters().FirstOrDefault(isBoss) is not { } b || _player.Player().Position.DistanceTo(b.Position) <= Far - 2
                                           || OnHer(_player.Player(), _reader.ReadMonsters(), KeptOff), what: name)(cancellationToken)
                                       .WithCancellation(cancellationToken).ConfigureAwait(false))
                        yield return mark;
                }
                else if (off < Close && now - stepped > TimeSpan.FromSeconds(2) && Aside(_grid.GridHere(), me.Position, boss.Position) is { } aside)
                {
                    stepped = now;
                    await foreach (var mark in Walks.To(_walker, _grid.GridHere(), aside, arriveWithin: 2, fight: false, what: $"aside from {name}")(cancellationToken)
                                       .WithCancellation(cancellationToken).ConfigureAwait(false))
                        yield return mark;
                }

                // (Kept: the pace of her looks while he fights; what ends the wait, the boss dead, is the loop's own test.)
                await _clock.DelayAsync(TimeSpan.FromMilliseconds(100), "MercenaryBossFight.StayNear", cancellationToken).ConfigureAwait(false);
            }
        }
    }

    // So many within this of her that nothing she has hurts.
    private bool OnHer(MainPlayer me, IReadOnlyList<Monster> about, int within) =>
        about.Count(m => m.IsEnemy && m.LifePercent > 0 && m.Position.DistanceTo(me.Position) <= within && _monsters.IsImmune(me, m)) >= OutOfThePack.PackByBoss;

    /// <summary>The open ground nearest her, out of the boss's reach and in his sight (the mercenary keeps by her); null when none.</summary>
    /// <param name="grid">The level's grid.</param>
    /// <param name="at">Where she stands.</param>
    /// <param name="boss">Where he stands.</param>
    public static Point? Aside(MapGrid grid, Point at, Point boss)
    {
        ArgumentNullException.ThrowIfNull(grid);
        const int ring = (Close + Far) / 2;
        return Enumerable.Range(0, 24).Select(i => 2 * Math.PI * i / 24)
            .Select(a => new Point(boss.X + (int)Math.Round(ring * Math.Cos(a)), boss.Y + (int)Math.Round(ring * Math.Sin(a))))
            .Where(p => grid.IsWalkable(p) && grid.IsLineClear(p, boss))
            .OrderBy(p => p.DistanceTo(at)).Select(p => (Point?)p).FirstOrDefault();
    }
}
