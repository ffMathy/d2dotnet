using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// A boss none of the character's attacks hurts, killed with the blasts of the dead (the profile's <see cref="ImmunityFallback.AtCorpse"/>: the Assassin's Death Sentry, the
/// Necromancer's Corpse Explosion): half of a blast is plain force. The guards fall first, the boss is led to where the dead lie, and they are blown up beside it.
/// </summary>
// (Lord De Seis with the modifier magic resistant is immune to lightning and to fire, and 33 % resistant to plain force in Hell's monstats.txt; six games were left for it, the last with 33 minutes of
// the Chaos Sanctuary cleared; run4510 10:17:16, 30 December 2026. A blast takes 40 to 80 % of the dead one's life.)
public sealed class BlastBossFight
{
    // Less than this share of a blast, in percent, takes too little off a boss.
    private const int LeastShare = 20;

    // How far past the dead the character stands, so that the boss comes over them.
    private const int PastTheDead = 8;

    // How near the character what can be hurt is fought first, as beside a boss left to the mercenary.
    private const int Guards = MercenaryBossFight.Guards;

    // Caps, none of which the game tells: no life off the boss for so long, the boss does not come to the dead led to for so long, and a trap's five blasts are over.
    private static readonly TimeSpan NoProgress = TimeSpan.FromSeconds(40), ComesWithin = TimeSpan.FromSeconds(4), BlastsOver = TimeSpan.FromSeconds(6), LogEvery = TimeSpan.FromSeconds(5);

    private readonly GameReader _reader;
    private readonly MonsterQueries _monsters;
    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly Wolverine.IMessageBus _bus;
    private readonly ICharacterProfileProvider _profiles;
    private readonly DeathTraps _traps;
    private readonly CorpseExplosionFollowUp _spell;
    private readonly SkillMana _mana;
    private readonly SkillCast _cast;
    private readonly StepScope _steps;
    private readonly IGameClock _clock;
    private readonly SummonersFirstSelector _selector;
    private readonly ILogger _logger;

    /// <summary>The boss fought with the dead.</summary>
    /// <param name="reader">The boss's reads.</param>
    /// <param name="monsters">The boss's resistances, and which guards the character can hurt.</param>
    /// <param name="player">The character, read afresh at a safe point.</param>
    /// <param name="grid">The walkable grid of the level the character stands in.</param>
    /// <param name="bus">The commands' bus: the fight of the guards (FightMonster) and the walks (WalkTo).</param>
    /// <param name="profiles">The skill that blows up the dead.</param>
    /// <param name="traps">The trap that does.</param>
    /// <param name="spell">The spell that does.</param>
    /// <param name="mana">Whether the character has the spell's mana.</param>
    /// <param name="cast">The spell's cast.</param>
    /// <param name="steps">The step on the panel.</param>
    /// <param name="clock">The times of the fight.</param>
    /// <param name="logger">The log lines.</param>
    public BlastBossFight(GameReader reader, MonsterQueries monsters, HeartbeatPlayer player, IPlayerGrid grid, Wolverine.IMessageBus bus, ICharacterProfileProvider profiles,
        DeathTraps traps, CorpseExplosionFollowUp spell, SkillMana mana, SkillCast cast, StepScope steps, IGameClock clock, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(traps);
        ArgumentNullException.ThrowIfNull(spell);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(cast);
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(clock);
        (_reader, _monsters, _player, _grid, _bus, _profiles) = (reader, monsters, player, grid, bus, profiles);
        (_traps, _spell, _mana, _cast, _steps, _clock) = (traps, spell, mana, cast, steps, clock);
        _selector = new SummonersFirstSelector(monsters);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>The curse that makes the half of a blast that is plain force count for more; null: none is laid.</summary>
    public WeakenTheImmune? Curse { get; init; }

    /// <summary>The monsters the fights gave up on: none of them is fought as a guard while given up (null: none known).</summary>
    public TargetBlacklist? Blacklist { get; init; }

    /// <summary>How much of a blast a monster with these resistances takes, in percent: half of it is fire, half plain force.</summary>
    /// <param name="fire">Its fire resistance.</param>
    /// <param name="force">Its resistance to plain force.</param>
    public static int Share(int fire, int force) => (Math.Clamp(100 - fire, 0, 200) + Math.Clamp(100 - force, 0, 200)) / 2;

    /// <summary>Whether the character has a skill that blows up the dead, and its blasts take enough off <paramref name="boss"/>.</summary>
    /// <param name="player">The character.</param>
    /// <param name="boss">The boss.</param>
    public bool CanFight(MainPlayer player, Monster boss)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(boss);
        return Skill(player) is not null && Share(_monsters.Resistance(player, boss, StatId.FireResist), _monsters.Resistance(player, boss, StatId.DamageReduced)) >= LeastShare;
    }

    /// <summary>Whether there is anything to blow up beside <paramref name="boss"/>: dead about it or the character, or living guards the character can hurt.</summary>
    internal bool HasDead(MainPlayer player, Monster boss) =>
        Skill(player) is { } skill
        && ((TrapPlacement.IsTrap(skill) ? _traps.Unused(player) : _spell.Ready(player)).Any(d => About(player, boss, d)) || Living(player, boss, _reader.ReadMonsters()).Any());

    private static bool About(MainPlayer player, Monster boss, Point at) => at.DistanceTo(player.Position) <= Guards || at.DistanceTo(boss.Position) <= Guards;

    // The guards the character can hurt, about the character or the boss: each is one more of the dead.
    private IEnumerable<Monster> Living(MainPlayer player, Monster boss, IReadOnlyList<Monster> about) =>
        about.Where(m => m.IsEnemy && m.LifePercent > 0 && m.Id != boss.Id && About(player, boss, m.Position) && !_monsters.IsImmune(player, m) && Blacklist?.GivenUp(m.Id) != true);

    private SkillId? Skill(MainPlayer player) =>
        _profiles.For(player).Immunity.AtCorpse is { } skill && player.Skills.TryGetValue(skill, out var points) && points.Learned > 0 ? skill : null;

    /// <summary>
    /// The boss <paramref name="isBoss"/> picks fought until it is dead or out of sight (true), or until no dead are left to blow up beside it or nothing is taken off it (false).
    /// </summary>
    /// <param name="isBoss">Which it is.</param>
    /// <param name="name">Its name, for the log and the panel.</param>
    /// <param name="cancellationToken">Ends it early.</param>
    public async Task<bool> FightAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken = default) =>
        // (A run of its own: the step shown before it comes back after it.)
        (await _steps.RunForAsync(ct => FightCoreAsync(isBoss, name, ct), cancellationToken: cancellationToken).ConfigureAwait(false)).Value!;

    private DateTimeOffset Now() => _clock.Time.GetUtcNow();

    private void Log(string line) => CombatLog.Line(_logger, line);

    private async Task<bool> FightCoreAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(isBoss);
        ArgumentNullException.ThrowIfNull(name);
        try
        {
            return await RoundsAsync(isBoss, name, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _traps.KeptFor = _spell.KeptFor = null;
        }
    }

    private async Task<bool> RoundsAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken)
    {
        var fought = new Dictionary<UnitId, int>();
        // The dead the boss did not come to.
        var passed = new HashSet<Point>();
        var (least, lessAt, loggedAt, laidAt) = (int.MaxValue, Now(), DateTimeOffset.MinValue, DateTimeOffset.MinValue);
        (Point Dead, DateTimeOffset Since)? leading = null;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var me = _player.Player();
            var about = _reader.ReadMonsters();
            if (about.FirstOrDefault(isBoss) is not { } boss || boss.LifePercent is null or 0)
                return true;
            if (Skill(me) is not { } skill)
                return false;
            // (Not one corpse is spent on the guards alone while it lives: ten of the Grand Vizier's died about, and their blasts took 40 % of the boss's life, most of them far
            // from it; run4512 11:41-11:55, 30 December 2026.)
            _traps.KeptFor = _spell.KeptFor = boss.Id;
            var now = Now();
            if (boss.GetStat(StatId.Life) is { } life && life < least)
                (least, lessAt) = (life, now);
            var (dead, radius) = TrapPlacement.IsTrap(skill)
                ? (_traps.Unused(me), DeathTraps.Radius(_mana.LevelOf(me, skill)))
                : (_spell.Ready(me), CorpseExplosionFollowUp.Radius(_mana.LevelOf(me, skill)));
            if (now - loggedAt >= LogEvery)
            {
                loggedAt = now;
                Log($"{name}: {boss.LifePercent}% life left, nothing but the blasts of the dead hurts it: {dead.Count} dead about, {dead.Count(d => d.DistanceTo(boss.Position) <= radius)} of them beside it, "
                    + $"the character {me.Position.DistanceTo(boss.Position):F0} from it at {me.LifePercent}% life.");
            }

            // (Only with something to blow up beside it: the curse alone takes nothing.)
            if (Curse is { } curse && dead.Any(d => d.DistanceTo(boss.Position) <= radius) && await curse.CastAsync(me, [boss], cancellationToken).ConfigureAwait(false))
                continue;

            if (now - lessAt > NoProgress)
            {
                Log($"{name}: the blasts took nothing off it for {NoProgress.TotalSeconds:F0} s, {boss.LifePercent}% left.");
                return false;
            }

            await _steps.MarkAsync($"blowing up the dead beside {name}, whom nothing else hurts ({boss.LifePercent}% life left)", cancellationToken).ConfigureAwait(false);
            if (dead.Any(d => d.DistanceTo(boss.Position) <= radius) && await BlowUpAsync(me, boss, skill, cancellationToken).ConfigureAwait(false))
            {
                laidAt = Now();
                continue;
            }

            // What the character can hurt about them falls first, those beside the boss before the others: each is one more of the dead.
            var guards = Living(me, boss, about).Where(m => fought.GetValueOrDefault(m.Id) < 8).ToList();
            if (guards.Exists(g => g.Position.DistanceTo(boss.Position) <= radius))
                guards.RemoveAll(g => g.Position.DistanceTo(boss.Position) > radius);
            if (guards.Count > 0 && _selector.Next(me, _grid.GridHere(), guards) is { } guard)
            {
                fought[guard.Id] = fought.GetValueOrDefault(guard.Id) + 1;
                await _bus.InvokeAsync(new FightMonster(guard.Id, Seconds: 12), cancellationToken).ConfigureAwait(false);
                lessAt = Now();
                continue;
            }

            // The boss to the dead: the character goes past them, and it comes after.
            if (leading is { } led && now - led.Since > ComesWithin)
            {
                passed.Add(led.Dead);
                leading = null;
            }

            var blowing = now - laidAt < BlastsOver;
            if (!blowing && PastTheNearest(_grid.GridHere(), me.Position, boss.Position, [.. dead.Where(d => !passed.Contains(d))], radius) is { } way)
            {
                if (leading?.Dead != way.Dead)
                {
                    leading = (way.Dead, now);
                    Log($"{name}: led to the dead, {way.Dead.DistanceTo(boss.Position):F0} from it.");
                }

                if (me.Position.DistanceTo(way.Stand) > 3)
                {
                    await _bus.InvokeAsync(new Navigation.WalkTo(_grid.GridHere(), way.Stand, ArriveWithin: 3, Fight: false,
                        Until: () => _reader.ReadMonsters().FirstOrDefault(isBoss) is not { } b || b.Position.DistanceTo(way.Dead) <= radius, What: $"past the dead, for {name} to come over them"), cancellationToken).ConfigureAwait(false);
                    // (The time the boss has to come begins where the character stands past them.)
                    leading = (way.Dead, Now());
                    continue;
                }
            }
            else if (!blowing)
            {
                Log($"{name}: no dead left to blow up beside it, {boss.LifePercent}% left.");
                return false;
            }

            await _clock.DelayAsync(TimeSpan.FromMilliseconds(100), "BlastBossFight.ItComes", cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<bool> BlowUpAsync(MainPlayer me, Monster boss, SkillId skill, CancellationToken cancellationToken)
    {
        if (TrapPlacement.IsTrap(skill))
            return await _traps.LayBesideAsync(me, boss.Id, cancellationToken).ConfigureAwait(false);
        return _mana.CanCast(me, skill, false) && _cast.CanSelect(me, skill) && _spell.TakeCorpseNear(me, boss) is { } corpse
            && await _cast.AtUnitAsync(me, corpse, skill, "BlastBossFight", cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The nearest of <paramref name="dead"/> with room to stand past them as seen from the <paramref name="boss"/>, and where; null when there is none.
    /// </summary>
    /// <param name="grid">The level's grid.</param>
    /// <param name="character">Where the character stands.</param>
    /// <param name="boss">Where the boss stands.</param>
    /// <param name="dead">Where the dead lie that are not blown up yet.</param>
    /// <param name="radius">The blast's radius: the boss is not led to those it stands beside.</param>
    internal static (Point Dead, Point Stand)? PastTheNearest(MapGrid grid, Point character, Point boss, IReadOnlyList<Point> dead, double radius)
    {
        foreach (var corpse in dead.Where(d => d.DistanceTo(boss) > radius).OrderBy(d => d.DistanceTo(character) + d.DistanceTo(boss)))
        {
            var length = corpse.DistanceTo(boss);
            for (var past = PastTheDead; past >= 2; past -= 2)
            {
                var stand = new Point((int)Math.Round(corpse.X + (corpse.X - boss.X) * past / length), (int)Math.Round(corpse.Y + (corpse.Y - boss.Y) * past / length));
                if (grid.HasRoomToStand(stand) && grid.IsLineClear(stand, corpse))
                    return (corpse, stand);
            }
        }

        return null;
    }
}
