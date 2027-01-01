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
// mods 5 and 9, monstats.txt's fingermage3): immune to fire in every game, and Diablo does not come while they live. They were
// "left for another game", as a boss whose modifiers are rolled anew may be; a Fire Sorceress never got past them.)

/// <summary>
/// A boss none of their attacks hurts, killed by their mercenary: the character fights what the character can about them, stays near enough for the
/// mercenary to fight them (they follow them) and out of the boss's reach, until they are dead.
/// </summary>
public sealed class MercenaryBossFight
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    /// <summary>What the character takes a share of its life with from where the character stands (Static Field: no fire immune is immune to it), or none.</summary>
    public LifeShare? Share { get; init; }

    /// <summary>The curse that makes the mercenary's blows count for more; null: none is laid.</summary>
    public WeakenTheImmune? Curse { get; init; }

    /// <summary>Leads the boss's guards that nothing of the character's hurts off it, for one who can hop; null: they are only kept clear of.</summary>
    public LeadOff? Lead { get; init; }

    /// <summary>Whether they died before this level, as kept since: nobody is seen of them there, and no body (null: not kept).</summary>
    public Town.MercenaryState? Kept { get; init; }

    /// <summary>The monsters the fights gave up on: none of them is fought as a guard while given up (null: none known).</summary>
    public TargetBlacklist? Blacklist { get; init; }

    /// <summary>How far from the boss the character stays: nearer than <see cref="Close"/> the character steps off, beyond <see cref="Far"/> the character comes up.</summary>
    public const int Close = 9, Far = 18;

    // How near the character comes to guards that nothing of theirs hurts: they are not at them before the character has seen them come.
    private const int KeptOff = Close + 4;

    /// <summary>How near them what the character can hurt is fought first.</summary>
    public const int Guards = 20;

    // Out of sight for less than Following, the mercenary is on their way: they come after them a moment later than their hop.
    // (One read without them was their death, and cost one of the two trips to town for them.)
    // No life off the boss for this long: the mercenary does not get them down (their life comes back as fast).
    private static readonly TimeSpan NoProgress = TimeSpan.FromSeconds(60), Following = TimeSpan.FromSeconds(3), LogEvery = TimeSpan.FromSeconds(5),
        OffAgain = TimeSpan.FromSeconds(1), LeadAgain = TimeSpan.FromSeconds(5);

    private readonly GameReader _reader;
    private readonly MonsterQueries _monsters;
    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly Wolverine.IMessageBus _bus;
    private readonly ICharacterProfileProvider _profiles;
    private readonly IActivityReporter _reporter;
    private readonly IGameClock _clock;
    private readonly SummonersFirstSelector _selector;
    private readonly ILogger _logger;

    /// <summary>The boss left to their mercenary.</summary>
    /// <param name="reader">The boss's and the mercenary's reads.</param>
    /// <param name="monsters">Which monsters the character cannot hurt.</param>
    /// <param name="player">Them, read afresh at a safe point (their potions and the mercenary's).</param>
    /// <param name="grid">The walkable grid of the level the character stands in.</param>
    /// <param name="bus">The commands' bus: the fight of the boss's guards (FightMonster) and the walks up to them and off them (WalkTo).</param>
    /// <param name="profiles">Their profile: whether what the character cannot hurt is left to the mercenary.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="clock">The times of the fight.</param>
    /// <param name="logger">The log lines.</param>
    public MercenaryBossFight(GameReader reader, MonsterQueries monsters, HeartbeatPlayer player, IPlayerGrid grid, Wolverine.IMessageBus bus,
        ICharacterProfileProvider profiles, IActivityReporter reporter, IGameClock clock, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_reader, _monsters, _player, _grid, _bus) = (reader, monsters, player, grid, bus);
        (_profiles, _reporter, _clock) = (profiles, reporter, clock);
        _selector = new SummonersFirstSelector(monsters);
        _logger = logger ?? NullLogger.Instance;
    }

    private Monster? Mercenary() => _reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.LifePercent > 0);

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    private void Log(string line) => CombatLog.Line(_logger, line);

    // Their body, their life read as none, or dead since another level.
    // (Dead at Baal, and the Countess, half their life gone, left to them twice, "their mercenary fights it"; run4305 04:00:16, 04:05:05 and 04:07:37, 28 December 2026.)
    private bool MercenaryDead() => Mercenary() is null && (Kept?.MercenaryDead == true || _reader.ReadCorpses().Any(m => m.IsMercenary) || _reader.ReadMonsters().Any(m => m.IsMercenary && m.LifePercent == 0));

    /// <summary>True when their profile leaves what the character cannot hurt to the mercenary, and they are not seen dead (they may be a moment behind them).</summary>
    public bool CanFight(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return LeftToThem(player) && !MercenaryDead();
    }

    /// <summary>Whether the character's build leaves what it cannot hurt to the mercenary, alive now or not.</summary>
    internal bool LeftToThem(MainPlayer player) => _profiles.For(player).Immunity.Mercenary;

    /// <summary>
    /// The boss <paramref name="isBoss"/> picks fought by the mercenary until it is dead or out of sight (true), or until they
    /// is dead themselves or takes nothing off it (false).
    /// </summary>
    public async Task<bool> FightAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken = default) =>
        // (A run of its own: the step shown before it comes back after it.)
        (await Steps.RunForAsync(ct => FightCoreAsync(isBoss, name, ct), cancellationToken: cancellationToken).ConfigureAwait(false)).Value!;

    private async Task<bool> FightCoreAsync(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(isBoss);
        ArgumentNullException.ThrowIfNull(name);
        return await FightCore(isBoss, name, cancellationToken).ConfigureAwait(false);
    }

    // (Them walks and their fights with the guards nested, a mark at each look; true when the boss died.)
    private async Task<bool> FightCore(Func<Monster, bool> isBoss, string name, CancellationToken cancellationToken)
    {
        var fought = new Dictionary<UnitId, int>();
        var (least, lessAt, loggedAt, started, stepped, besideAt) = (int.MaxValue, Now(), Now(), Now(), DateTime.MinValue, Now());
        var (led, filled, straight, met) = (DateTime.MinValue, DateTime.MinValue, DateTime.MinValue, DateTime.MinValue);
        Log($"{name} resists every skill the character has: their mercenary fights it, the character stays near.");
        {
            // The belt out of healing potions with more in the bag: filled while the guards are on their way, for the mercenary to be given them. (Four to six in the bag
            // and none in the belt from 42 % of their life to their death, the Grand Vizier at 16 %, the character standing 5 s at a time for its guards;
            // run4061 05:22:21-05:22:51, 25 December 2026.)
            async Task FillBeltAsync(CancellationToken token)
            {
                if (Now() - filled < BeltRunsDry.Every || !BeltRunsDry.NeedsRefill(_reader.ReadInventory()))
                    return;
                filled = Now();
                await _bus.InvokeAsync<int>(new Survival.RefillBelt { Most = 3 }, token).ConfigureAwait(false);
            }

            async Task<bool> ShareAsync(MainPlayer me, Monster boss, IReadOnlyList<Monster> about)
            {
                // (Asked of where the character would stand, not only of where they are: 24 off there is nobody, and the character hopped off nine Doom
                // Knights and back in among them four times in 7 s, 90 % to 19 %; run4035 22:49:01-22:49:08, 24 December 2026.)
                // Up to them for a share of their life, while it takes one (in Hell down to half of it): the guides' way with a Countess
                // none of a fire and cold Sorceress's skills hurts, their mercenary's work halved. Its reach at a point or two is
                // well inside where the character keeps from them, so the character steps in for the cast, and off again below. (16 December 2026: six
                // Countess fights of 38 s and more without one cast.)
                if (Share?.ReachFor(me, boss) is { } reach && reach > 1 && me.Position.DistanceTo(boss.Position) > reach - 1 && !OnCharacter(me, about, KeptOff)
                    && !CrowdAt(boss.Position, me, [.. about.Where(m => !isBoss(m))], Close))
                {
                    await Steps.MarkAsync($"up to {name} for a share of its life ({boss.LifePercent}% left), their mercenary at it", cancellationToken).ConfigureAwait(false);
                    await _bus.InvokeAsync(new Navigation.WalkTo(_grid.GridHere(), boss.Position, ArriveWithin: Math.Max(1, reach - 1), Fight: false, Until: () => _reader.ReadMonsters().FirstOrDefault(isBoss) is not { } b || _player.Player().Position.DistanceTo(b.Position) <= reach - 1 || OnCharacter(_player.Player(), _reader.ReadMonsters(), KeptOff), What: name), cancellationToken).ConfigureAwait(false);
                    stepped = Now();
                    return true;
                }

                return Share is not null && await Share.CastAsync(me, cancellationToken).ConfigureAwait(false);
            }

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var me = _player.Player();
                var about = _reader.ReadMonsters();
                if (about.FirstOrDefault(isBoss) is not { } boss || boss.LifePercent is null or 0)
                    return true;
                await Steps.MarkAsync($"their mercenary fights {name}, whom nothing of theirs hurts ({boss.LifePercent}% life left)", cancellationToken).ConfigureAwait(false);
                var now = Now();
                if (boss.GetStat(StatId.Life) is { } life && life < least)
                    (least, lessAt) = (life, now);
                var mercenary = Mercenary();
                if (mercenary is not null)
                    besideAt = now;
                else if (MercenaryDead() || now - besideAt >= Following)
                {
                    Log($"{name}: their mercenary is {(MercenaryDead() ? "dead" : "gone")} after {(now - started).TotalSeconds:0} s, {boss.LifePercent}% of the boss left.");
                    return false;
                }

                if (mercenary is not null && now - loggedAt >= LogEvery)
                {
                    loggedAt = now;
                    Log($"{name}: {boss.LifePercent}% life left after {(now - started).TotalSeconds:0} s; the mercenary at {mercenary.LifePercent}%, {mercenary.Position.DistanceTo(boss.Position):0} from it, the character {me.Position.DistanceTo(boss.Position):0}.");
                }

                // The mercenary at the boss, and it losing life: the character stays beside them for as long as both of them bear what is really taken, whoever stands
                // about. (Off the Doom Knights a second after each landing beside the Grand Vizier, at 94 to 98 % life, the mercenary along each time: 10 % to 5 % of its
                // life in 63 s, where it had lost 11 to 25 % in 5 to 11 s with the mercenary at it; run4061 05:28:30-05:29:34, 25 December 2026.)
                if (mercenary is null || mercenary.Position.DistanceTo(boss.Position) > AtTheBoss)
                    met = DateTime.MinValue;
                else if (met == DateTime.MinValue)
                    met = now;
                // (One who can hop off again, and is there with them.)
                var round = about.Count(m => m.IsEnemy && !isBoss(m) && m.LifePercent > 0 && m.Position.DistanceTo(boss.Position) <= Close);
                // (With nobody about it and no share of its life left to take, there is nothing to stand at its arm for: out of its reach the mercenary stays at it as well.)
                var beside = Lead is not null && me.Position.DistanceTo(boss.Position) <= AtTheBoss && met != DateTime.MinValue && (round > 0 || Share?.ReachFor(me, boss) is not null);
                if (beside && me.LifePercent < WellAgain && round > 0)
                    _tooMany = (boss.Id, round);
                // (Below what the character stays for: off at once, however lately those about were led off. 71 % to 44 % of their life in 2 s with Static Field cast on and on among
                // twelve, the last lead-off 4 s ago; run4064 05:58:48-05:58:52, 25 December 2026.)
                if (beside && me.LifePercent < CharacterStands)
                    led = DateTime.MinValue;
                if (mercenary is not null && Curse is { } curse && !OnCharacter(me, about, Close) && await curse.CastAsync(me, [boss], cancellationToken).ConfigureAwait(false))
                    continue;
                if (beside && mercenary?.LifePercent >= MercenaryStands && me.LifePercent >= CharacterStands && now - (lessAt > met ? lessAt : met) < Strikes)
                {
                    if (!await ShareAsync(me, boss, about).ConfigureAwait(false))
                        await _clock.DelayAsync(TimeSpan.FromMilliseconds(100), "MercenaryBossFight.StayBeside", cancellationToken).ConfigureAwait(false);
                    continue;
                }

                // Off it, both of them well: straight back to it among its guards, not led off first. (Six to 13 s of leading each time, 16 of 16 still about it after most,
                // and the mercenary fighting them 16 to 26 off it until dead: run4061 05:22:41-05:22:51 and 05:27:10-05:27:18, 25 December 2026.)
                if (Lead is not null && met == DateTime.MinValue && mercenary?.LifePercent >= WellAgain && me.LifePercent >= WellAgain && now - straight > StraightAgain
                    // (Not in among as many as took the character's life last time: 100 % to 49 % in 5 s among eleven, and 97 % to 46 % in 2 s among nine of them two minutes
                    // later; run4064 05:58:47 and 06:00:54, 25 December 2026.)
                    && !AsManyAs(_tooMany, boss.Id, round)
                    // (Nor among those that strike half as hard again, as Lord De Seis's own do: 100 % to 48 % within a second of landing among seven of them, the boss at full
                    // life; run4066 06:32:04, 25 December 2026. Led off first, those.)
                    && !StrikesHard(about.Where(m => !isBoss(m) && m.Position.DistanceTo(boss.Position) <= Close))
                    && CrowdAt(boss.Position, me, [.. about.Where(m => !isBoss(m))], Close) && Lead.Can())
                {
                    straight = now;
                    if (await Lead.StraightToAsync(() => _reader.ReadMonsters().FirstOrDefault(isBoss)?.Position, Beside, isBoss, cancellationToken).ConfigureAwait(false))
                    {
                        Log($"{name}: straight back to it among its guards (life {me.LifePercent}%, the mercenary {mercenary.LifePercent}%): {_player.Player().Position.DistanceTo(boss.Position):0} from it now.");
                        // (And a moment for the mercenary to come out beside them.)
                        lessAt = stepped = besideAt = Now();
                        continue;
                    }
                }

                // Such a crowd round the boss or on the character is led off, and the character is back over it at the boss: the mercenary, who comes along, has the boss to
                // themselves, and the character their share of its life. (Ten Doom Knights kept the mercenary 16 to 32 off the Grand Vizier of Chaos for 27 s
                // until they were dead, 85 % to 84 % of its life gone, Static Field not cast at it once; run4049 01:48:39-01:49:05, 25 December 2026.)
                if (Lead is not null && now - led > LeadAgain && (CrowdAt(boss.Position, me, [.. about.Where(m => !isBoss(m))], Close) || OnCharacter(me, about, Close)) && Lead.Can())
                {
                    var gone = await Lead.OffAsync(boss.Position, $"spot where {name} stands", OutOfThePack.PackByBoss, cancellationToken,
                        // (To where the boss is by then, as soon as it stands without them: it came along each time, and the character was back where it had stood, 28 and 29
                        // off it, 93 % to 71 % of its life gone in 66 s and Static Field cast at the Doom Knights alone; run4053 02:54:53-02:55:43, 25 December 2026.)
                        ready: () => _reader.ReadMonsters() is var seen && (seen.FirstOrDefault(isBoss) is not { } b || !CrowdAt(b.Position, _player.Player(), [.. seen.Where(m => !isBoss(m))], WellOff)),
                        there: Beside, now: () => _reader.ReadMonsters().FirstOrDefault(isBoss)?.Position, beside: isBoss,
                        // (Led on for 8 s after the mercenary was dead: run4060 05:11:02-05:11:10, 25 December 2026.)
                        over: MercenaryDead, meanwhile: FillBeltAsync).ConfigureAwait(false);
                    led = besideAt = stepped = Now(); // (nor aside from the boss at once)
                    // (Looked at anew as well when as many are still about it: the character is somewhere else by now, beside the boss mostly, and was walked off again by where
                    // they had stood before.)
                    if (gone || _player.Player().Position != me.Position)
                        continue;
                }

                // On them are those the character cannot hurt, the boss's own guard among them: nothing thins them out, so off at once to
                // the ground farthest from them all. (The Infector of Souls's Venom Lords, Nightmare, 2026-12-14, 14:08:55: the character
                // stood among ten of them for the second it took, dead from 75%; only how near the boss was had been looked at.)
                if (OnCharacter(me, about, Close)
                    && now - stepped > OffAgain
                    && OutOfThePack.LandingAhead(_grid.GridHere(), me, [.. about.Where(m => m.IsEnemy && m.LifePercent > 0)], _monsters) is { } clear)
                {
                    stepped = now;
                    Log($"{name}: those about them are on them (life {me.LifePercent}%): off them, {clear.DistanceTo(me.Position):0} away.");
                    await _bus.InvokeAsync(new Navigation.WalkTo(_grid.GridHere(), clear, ArriveWithin: 3, Fight: false, What: $"off those about {name}"), cancellationToken).ConfigureAwait(false);
                    continue;
                }

                // Its guards just led off it: a share of its life first, before they are back; anything else can wait for that.
                if (now - led < LeadAgain && await ShareAsync(me, boss, about).ConfigureAwait(false))
                    continue;

                // What the character can hurt about them: theirs to fight, so that they are left to the boss.
                var guards = about.Where(m => m.IsEnemy && !isBoss(m) && m.Position.DistanceTo(me.Position) <= Guards
                                              && fought.GetValueOrDefault(m.Id) < 8 && !_monsters.IsImmune(me, m) && Blacklist?.GivenUp(m.Id) != true).ToList();
                if (guards.Count > 0 && _selector.Next(me, _grid.GridHere(), guards) is { } guard)
                {
                    fought[guard.Id] = fought.GetValueOrDefault(guard.Id) + 1;
                    await _bus.InvokeAsync(new Combat.FightMonster(guard.Id, Seconds: 12), cancellationToken).ConfigureAwait(false);
                    // (Nor was they looked for meanwhile: the moment they have to come up begins anew.)
                    lessAt = besideAt = Now();
                    continue;
                }

                if (await ShareAsync(me, boss, about).ConfigureAwait(false))
                    continue;

                if (now - lessAt > NoProgress)
                {
                    Log($"{name}: the mercenary took nothing off it for {NoProgress.TotalSeconds:0} s, {boss.LifePercent}% left.");
                    return false;
                }

                // (Back near them only as far as their guards let them: straight in among them again the character was off once more a second later.)
                var off = me.Position.DistanceTo(boss.Position);
                if (off > Far && CrowdAt(boss.Position, me, about, Close))
                {
                    // (With their guards round them, to a spot from which none of those is near; none such: from where the character is.)
                    if (ClearOfCrowd(me, boss.Position, about) is { } spot)
                        await _bus.InvokeAsync(new Navigation.WalkTo(_grid.GridHere(), spot, ArriveWithin: 2, Fight: false, Until: () => OnCharacter(_player.Player(), _reader.ReadMonsters(), KeptOff), What: $"near {name}, clear of those about"), cancellationToken).ConfigureAwait(false);
                }
                else if (off > Far && !OnCharacter(me, about, KeptOff))
                {
                    await _bus.InvokeAsync(new Navigation.WalkTo(_grid.GridHere(), boss.Position, ArriveWithin: Far - 4, Fight: true, Until: () => _reader.ReadMonsters().FirstOrDefault(isBoss) is not { } b || _player.Player().Position.DistanceTo(b.Position) <= Far - 2 || OnCharacter(_player.Player(), _reader.ReadMonsters(), KeptOff), What: name), cancellationToken).ConfigureAwait(false);
                }
                else if (off < Close && now - stepped > TimeSpan.FromSeconds(2) && Aside(_grid.GridHere(), me.Position, boss.Position) is { } aside)
                {
                    stepped = now;
                    await _bus.InvokeAsync(new Navigation.WalkTo(_grid.GridHere(), aside, ArriveWithin: 2, Fight: false, What: $"aside from {name}"), cancellationToken).ConfigureAwait(false);
                }

                // (Kept: the pace of their looks while they fight; what ends the wait, the boss dead, is the loop's own test.)
                await _clock.DelayAsync(TimeSpan.FromMilliseconds(100), "MercenaryBossFight.StayNear", cancellationToken).ConfigureAwait(false);
            }
        }
    }

    // How far its guards are led from the boss before the character goes back to it: over two seconds of a Doom Knight's run. (Back after one hop, with them just out of
    // Close, they were on the mercenary again a second later: 25 s for 96 % to 69 % of the Grand Vizier's life, and the mercenary dead; run4057 03:40:23-03:40:48,
    // 25 December 2026.)
    private const int WellOff = 20;

    // How near the boss the character comes back: the mercenary comes out beside them and goes for the nearest, so the boss, not its guards. (With the character 2 or 3 off
    // it, the Grand Vizier of Chaos lost 25 % in 7 s, 11 % in 5 s and 11 % in 11 s; from 12 off and more 0 to 2 % in as long, the mercenary at the Doom Knights between,
    // dead at 2 % of its life left; run4055 to run4060, 25 December 2026.)
    private const int Beside = 4;

    // The boss beside which the character last lost their life, and how many were round it then.
    private (UnitId Boss, int Round)? _tooMany;

    /// <summary>Whether about as many (more than two thirds) are <paramref name="round"/> this <paramref name="boss"/> as were when it <paramref name="cost"/> the character their life.</summary>
    internal static bool AsManyAs((UnitId Boss, int Round)? cost, UnitId boss, int round) => cost is { } many && many.Boss == boss && round * 3 > many.Round * 2;

    /// <summary>Whether so many of <paramref name="about"/> are extra strong that nobody lands among them for a boss.</summary>
    internal static bool StrikesHard(IEnumerable<Monster> about) => about.Count(m => m.IsEnemy && m.LifePercent > 0 && m.HasMod(MonsterMod.ExtraStrong)) >= 3;

    // How near it the mercenary strikes it, and the life, in percent, down to which the mercenary and the character stay there, and from which they go straight back.
    private const int AtTheBoss = 6, MercenaryStands = 40, CharacterStands = 65, WellAgain = 80;

    // So long at it without any life off it: the mercenary fights something else there. And how long until the next way straight back.
    private static readonly TimeSpan Strikes = TimeSpan.FromSeconds(4), StraightAgain = TimeSpan.FromSeconds(3);

    // So many within this of them that nothing the character has hurts.
    private bool OnCharacter(MainPlayer me, IReadOnlyList<Monster> about, int within) => CrowdAt(me.Position, me, about, within);

    private bool CrowdAt(Point at, MainPlayer me, IReadOnlyList<Monster> about, int within) =>
        about.Count(m => m.IsEnemy && m.LifePercent > 0 && m.Position.DistanceTo(at) <= within && _monsters.IsImmune(me, m)) >= OutOfThePack.PackByBoss;

    // The nearest spot at the far end of "near the boss" with no such crowd near it, in sight of the boss.
    private Point? ClearOfCrowd(MainPlayer me, Point boss, IReadOnlyList<Monster> about)
    {
        var grid = _grid.GridHere();
        const int ring = Far - 1;
        return Enumerable.Range(0, 24).Select(i => 2 * Math.PI * i / 24)
            .Select(a => new Point(boss.X + (int)Math.Round(ring * Math.Cos(a)), boss.Y + (int)Math.Round(ring * Math.Sin(a))))
            .Where(p => grid.IsWalkable(p) && grid.IsLineClear(p, boss) && !CrowdAt(p, me, about, KeptOff))
            .OrderBy(p => p.DistanceTo(me.Position)).Select(p => (Point?)p).FirstOrDefault();
    }

    /// <summary>The open ground nearest them and soon walked to, out of the boss's reach and in their sight (the mercenary keeps by them); null when none.</summary>
    /// <param name="grid">The level's grid.</param>
    /// <param name="at">Where the character stands.</param>
    /// <param name="boss">Where they stand.</param>
    public static Point? Aside(MapGrid grid, Point at, Point boss)
    {
        ArgumentNullException.ThrowIfNull(grid);
        const int ring = (Close + Far) / 2;
        return Enumerable.Range(0, 24).Select(i => 2 * Math.PI * i / 24)
            .Select(a => new Point(boss.X + (int)Math.Round(ring * Math.Cos(a)), boss.Y + (int)Math.Round(ring * Math.Sin(a))))
            .Where(p => grid.IsWalkable(p) && grid.IsLineClear(p, boss))
            .OrderBy(p => p.DistanceTo(at)).Where(p => Movement.ShortWalk.To(grid, at, p) is not null).Select(p => (Point?)p).FirstOrDefault();
    }
}
