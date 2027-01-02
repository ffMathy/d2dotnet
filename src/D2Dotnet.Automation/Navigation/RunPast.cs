using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

/// <summary>
/// The way through a level run past its monsters instead of fought through: where a boss that a new game brings back stands before it, or the character had to leave the game in
/// it for their life, the way on counts for more than what stands in it. Only while the character is well, and under a curse that doubles what strikes them only while monsters are about; their town portal is brought along.
/// </summary>
// (On the way to the waypoint of the Durance's second level two champion Maulers were fought for 6 s some 45 steps from it, slower than the character by a third, and the game
// was left at 45 % life with the way past the High Council to go again; run4365 18:06:14-18:06:20, and the same at 18:17:38, 28 December 2026.)
public sealed class RunPast
{
    // Under this much of their life (percent) the run is over, and the rest of the way is fought for.
    private const int Above = 60;

    // How far the character runs before the portal is brought along again.
    private const int Stretch = 40;

    // So far on from where the armour that soaks blows was last cast, it is cast anew in the middle of a stretch: what breaks it within a step or two is run from.
    // (Among eleven in the Frozen River five casts in four seconds on one spot, each broken as it stood, 94 % life to 59 %; run4605 17:14:55-17:14:59, 31 December 2026.)
    private const int Armoured = 15;

    // How far along the way ahead, and how far to its sides, a pack that fills it is looked for, and how many make one: they are fought from there, a portal beside the character.
    private const int Ahead = 25;
    private const int Beside = 5;
    private const int Pack = 3;

    // Within this of one that blows up as it dies the run goes on however hurt the character is.
    private const int AmongThem = 8;

    private readonly HeartbeatPlayer _player;
    private readonly Wolverine.IMessageBus _bus;
    private readonly Func<MainPlayer, bool> _where;
    private readonly Func<CancellationToken, Task> _bringPortal;
    private readonly ILogger _logger;

    /// <summary>Runs where <paramref name="where"/> holds.</summary>
    /// <param name="player">Them, read afresh at a safe point.</param>
    /// <param name="bus">The walks, as commands.</param>
    /// <param name="where">Whether the level the character is in is run through.</param>
    /// <param name="bringPortal">Opens another portal once the last is some way behind and nothing is near (<see cref="Town.TownPortalService.BringPortalAlongAsync"/>).</param>
    /// <param name="logger">The log lines.</param>
    public RunPast(HeartbeatPlayer player, Wolverine.IMessageBus bus, Func<MainPlayer, bool> where, Func<CancellationToken, Task> bringPortal, ILogger<RunPast>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(where);
        ArgumentNullException.ThrowIfNull(bringPortal);
        (_player, _bus, _where, _bringPortal) = (player, bus, where, bringPortal);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The enemies near; null: nothing stands in the way of a run.</summary>
    public MonsterQueries? Monsters { get; init; }

    /// <summary>The way the character walks now, from them on (<see cref="Movement.WalkMobility.Route"/>); null: nothing stands in the way of a run.</summary>
    public Func<IReadOnlyList<Point>>? Way { get; init; }

    /// <summary>
    /// Whether a monster blows up as it dies, at what stands beside it: never stopped for, and with one near the run goes on however hurt the character is; null: none does.
    /// </summary>
    // (Undead Stygian Dolls run twice as fast as the character, so one shot dies beside them: 410 of 1078 life at once, 584 and 700 under a curse, and the game left or the
    // character dead each time the run ended in a fight with them; run past, some thirty monsters with dolls among them took nothing in a minute; run4367 18:38:35, 18:41:43,
    // run4368 18:44:01, 18:45:37-18:46:40, 18:47:45, 28 December 2026.)
    public Func<Monster, bool>? BlowsUp { get; init; }

    /// <summary>What a pack in the way is to them; null: nothing stands in the way of a run.</summary>
    public IThreatAssessment? Threats { get; init; }

    /// <summary>
    /// Puts back on what protects the character, their buffs and what they summon, where it is missing: before the run and at each of its stretches, as no walk without a
    /// fight does it; null: nothing is.
    /// </summary>
    // (Twice across the Arreat Plateau in Hell without Oak Sage and Cyclone Armor, 1,113 life instead of 1,963, out of the game both times, 42 % and 33 % in one blow;
    // run4405 05:28:49-05:29:45 and 05:30:27-05:31:31, 29 December 2026.)
    public Func<CancellationToken, Task>? Protect { get; init; }

    /// <summary>Drinks a healing potion on the way when one is due, at each stretch of a run (<see cref="DrinkAlongInterjection.DrinkIfDue"/>); null: never.</summary>
    // (The walks that fight did, the runs never: of 587 lost to blows in 379 logs the character ran on hurt for 6 s or more in 117 with no potion at work, which gives a third
    // of a life meanwhile; run4677 13:01:33-13:01:43 among them, 92 steps from the Ancients' Way waypoint, 2 January 2027.)
    public Func<bool>? DrinkAlong { get; init; }

    /// <summary>Goes to town and back, with nobody near, when the run has used up what only the town has: its scrolls of town portal; null: never.</summary>
    // (The walks that fight did, the runs never: 29 portals opened up to the end of the Frozen Tundra, three scrolls left, and none opened in the next level: out of the game there at
    // 51 % life with no way out in sight; run4675 12:50:09, 2 January 2027. Of 516 games left in 376 runs, 31 had three scrolls or fewer.)
    public Func<CancellationToken, Task>? ToTownFor { get; init; }

    /// <summary>Holds the aura of the way again right before each stretch of a run: the portal's cast took the right button from it; null: nothing is held.</summary>
    // (No aura at all on Aldren at 59 % and 43 % life, 5 s after a portal brought along; run4674 12:25:41-12:25:46, 2 January 2027.)
    public Func<CancellationToken, Task>? HoldAura { get; init; }

    /// <summary>Whether little or nothing is left of the buff that soaks damage, and the character can cast it anew (<see cref="Combat.FightBuffs.IsArmourDue"/>); null: never.</summary>
    // (Put back on only at the end of each stretch of 40 steps: of twelve heavy blows on Osmund's runs seven found the character without it, 100 % life to 49 % in one second of the last; run4604 16:53:01
    // and 16:59:54, 31 December 2026.)
    public Func<MainPlayer, bool>? ArmourDue { get; init; }

    /// <summary>Casts that buff in the middle of a stretch, with anyone near (<see cref="Combat.FightBuffs.RenewArmourAsync"/>), and the run goes on; null: never.</summary>
    public Func<CancellationToken, Task<bool>>? RenewArmour { get; init; }

    /// <summary>
    /// Puts back on the buffs of a fight, those the run took off for its own among them: before those who fill the way are fought; null: nothing is.
    /// </summary>
    // (Burst of Speed for the run to the Arreat Plateau's waypoint, and two unique Death Maulers, one with a Conviction aura, "fought from here" without Fade, twice: 98 % to 31 % of Kessra's
    // life in 4 s, and the game left at 29 %; run4516 14:38:30-14:38:34 and 14:38:54-14:38:57, 30 December 2026.)
    public Func<CancellationToken, Task>? ReadyToFight { get; init; }

    // How long (seconds) those on the move beside the way have to come up to it while the character runs by: some five steps' time.
    private const double RunningIn = 0.5;

    // Within this of the character a pack strikes before a buff is on.
    private const int AtHand = 8;

    /// <summary>Whether enough of those about see the character for blinding them (<see cref="Combat.BlindTheCrowd.IsWanted"/>); null: they never do.</summary>
    // (Across the Spider Forest at a run with Fetishes, Jungle Hunters and Cloud Stalkers behind, none of whom lightning hurts: 21 round them after a minute, 100 % of their life to 52 % in
    // 2 s and out of the game, with Cloak of Shadows, under which most stand still, never cast; run4441 16:14:59-16:15:44, 29 December 2026.)
    public Func<bool>? SeenByACrowd { get; init; }

    /// <summary>Blinds those about, so that they do not come after the character; false when it could not be cast.</summary>
    public Func<CancellationToken, Task<bool>>? Blind { get; init; }

    /// <summary>Opens a town portal among those about, when the last one is some way behind (<see cref="Town.TownPortalService.BringPortalIntoFightAsync"/>): done once they are blinded, and before a pack in the way is fought.</summary>
    // (With a crowd coming along behind, none was ever clear enough for one to be brought along: 16 s and two Cloaks of Shadows on from the last, 94 % of their life to 46 % in 2 s, "no portal of
    // theirs in sight" and out of the game; run4442 16:26:50-16:27:07, 29 December 2026.)
    public Func<CancellationToken, Task>? PortalAmongThem { get; init; }

    /// <summary>Whether that portal waits until those that strike hard are behind the character (<see cref="Town.TownPortalService.WaitsForRoom"/>): run on until then; null: it never does.</summary>
    public Func<bool>? PortalWaits { get; init; }

    /// <summary>
    /// Drinks a potion of stamina where the character is tiring and carries one: at each stretch of a run with nobody near, and once those about are blinded and none is beside them. All of
    /// it is back then, and none lost for half a minute; false when none was drunk. Null: never.
    /// </summary>
    // (The bites of the Suckers of the Spider Forest take it all: 1, 13, 19 and 45 left of 502 in the steps back of two runs, walked at that, with a potion of it in the bag, as there
    // was never nothing within 25; out of the game with 12 round them; run4443 16:38:19-16:41:03, 29 December 2026.)
    public Func<CancellationToken, Task<bool>>? Refresh { get; init; }

    // Under this much of it (percent) the character is tiring: half of it lasts some ten seconds of running.
    private const int Tiring = 50;

    /// <summary>Whether a potion of stamina does the character good on a run: under half of it left, and none at work.</summary>
    /// <param name="player">The character.</param>
    public static bool IsTiring(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return player.GetStat(StatId.MaxStamina) is > 0 and var most && 100 * (player.GetStat(StatId.Stamina) ?? 0) < Tiring * most && !player.States.Contains(StateId.StaminaPotion);
    }

    // The bag is opened for it, for about a second: with nobody this near, some two seconds' run off.
    private const int Unhurried = 15;

    private async Task RefreshAsync(int clearOf, CancellationToken cancellationToken)
    {
        if (Refresh is { } refresh && Monsters?.Enemies(_player.Player().Position, clearOf).Any() != true && await refresh(cancellationToken).ConfigureAwait(false))
            NavigationLog.Line(_logger, "Tiring on the run: a stamina potion drunk.");
    }

    /// <summary>Keeps the character running towards a place while it is looked about them (<see cref="Movement.WalkMobility.RunOn"/>); null: they come to a stand between two stretches.</summary>
    public Action<Point>? RunOn { get; init; }

    /// <summary>Told of each level a run is begun in.</summary>
    public Action<AreaId>? Begun { get; init; }

    /// <summary>Whether a living mercenary is with the character, who kills what the character's own skills do not hurt; null: taken for so.</summary>
    public Func<bool>? MercenaryLives { get; init; }

    /// <summary>Whether a monster takes next to nothing from the character, only what an attack kept in reserve does; null: who is not immune is hurt.</summary>
    // (Bremm Sparkfist's guard before Mephisto, immune to the traps, a Fire Blast taking 1 % of them and their life back between: seven visits to them in six minutes, and no way on;
    // run4461 21:24:36-21:30:44, 29 December 2026.)
    public Func<MainPlayer, Monster, bool>? LittleHurt { get; init; }

    /// <summary>Whether a monster is blinded: it stands until somebody is close, and is run past while it does; null: none is.</summary>
    // (Four Pit Lords blinded on the way to the Chaos Sanctuary, and a second later "fought from here" beside them, 91 % life to 42 % in 4 s with none of them killed;
    // run4493 04:26:36-04:26:41, 30 December 2026.)
    public Func<MainPlayer, Monster, bool>? SeesNothing { get; init; }

    /// <summary>Whether a pack in the way is blinded a few steps on, before the character is among them: run on to then; null: none is.</summary>
    // (Four Dominuses seen 25 steps ahead, "fought from here", and Cloak of Shadows, which reaches 20, only in that fight: 100 % life to 59 % in 2 s, none killed, out of the game with the
    // way past them open; run4523 16:14:39-16:14:42, 30 December 2026.)
    public Func<MainPlayer, IReadOnlyList<Monster>, bool>? BlindedSoon { get; init; }

    /// <summary>Whether a fight with a monster was given up of late: one or two who take no harm are run past then, with no more others about; null: none was.</summary>
    public Func<Monster, bool>? GivenUp { get; init; }

    /// <summary>Leaves the fight under way on such a way once running is better (<see cref="IsFightNoUse"/>), not only between two fights; null: each is fought to its end.</summary>
    public Combat.FightLeave? Leave { get; init; }

    // At this much of its life (percent) or less a monster is being hurt, whatever its resistances say.
    // (Four champion Urdars, 95 % resistant to lightning by their stats, down to 50 to 75 % after ten seconds of traps, and run up to as "takes no harm"; run4499 07:17:52-07:18:04,
    // 30 December 2026.)
    private const int BeingHurt = 50;

    private bool Unhurt(MainPlayer me, Monster m) => (m.LifePercent ?? 100) > BeingHurt && (Monsters!.IsImmune(me, m) || LittleHurt?.Invoke(me, m) == true);

    // Those who fill the way ahead and are a danger to them. (A unique Mauler with seven of its pack across the one corridor of the Durance's second level: run into, stunned, and 91 % of
    // their life to 23 % in 2 s, no portal in sight; run4366 18:27:07-18:27:10, 28 December 2026.)
    private List<Monster> InTheWay(HashSet<UnitId> fought, bool blinds)
    {
        if (Way?.Invoke() is not { Count: > 0 } way || Monsters is null || Threats is null)
            return [];
        var me = _player.Player();
        var about = Monsters.Enemies(me.Position, Ahead).ToList();
        var near = about.Where(m => !fought.Contains(m.Id) && BlowsUp?.Invoke(m) != true && SeesNothing?.Invoke(me, m) != true).ToList();
        var at = Enumerable.Range(0, way.Count).MinBy(i => way[i].DistanceTo(me.Position));
        var ahead = way.Skip(at).Take(Ahead).ToList();
        if (near.Count < Pack)
        {
            TellOfMany(about, [], ahead, near.Count);
            return [];
        }

        // (Those on the move as far beside it as they come meanwhile: a pack of Tainted on the way as a door opened, the way round it a little more than these 5 off, and stopped for
        // only once it was 3 off with 22 about: 758 life gone twice over in 2 s and no portal; run4564 03:01:17-03:01:22, 31 December 2026.)
        var filling = near.Where(m => (Beside + (MonsterQueries.OnTheMove(m) ? Monsters.Comes(m, RunningIn) : 0)) is var beside && ahead.Any(p => p.DistanceTo(m.Position) <= beside)).ToList();
        // (Not stopped for where most of them take no harm from the character and nobody else is there to kill them: 3 s among two Undead Scavengers and a Sand Warrior in the Far
        // Oasis, not one trap laid, while 27 came up, and out of the game at 66 % life; run4438 15:00:39-15:00:46, 29 December 2026.)
        // (Nor for more of them than a mercenary gets rid of: six Fetishes "fought from here", left to the mercenary, and 41 monsters round them two seconds later;
        // run4440 15:59:52-15:59:54, the same day.)
        var unhurt = filling.Count(m => Unhurt(me, m));
        if (filling.Count < Pack)
        {
            TellOfMany(about, filling, ahead, near.Count);
            return [];
        }

        var on = 2 * unhurt >= filling.Count && (unhurt > Combat.AreaClearer.MostForTheMercenary || MercenaryLives?.Invoke() == false) ? $"{unhurt} of them take no harm"
            : blinds && BlindedSoon?.Invoke(me, filling) == true ? "they are blinded first"
            : Threats.Assess(me, me.Position, filling, ThreatStay.Working).IsDanger ? null : "no danger";
        if (on is null)
            return filling;
        TellOn(near, filling, ahead, on);
        return [];
    }

    // (Two packs of Fiends and one of Frenzied Ice Spawn closing in, 18 about, 100 % life to 30 % in 2 s, and nothing told as fewer than a pack of those counted were on the way;
    // run4614 17:01:36-17:01:43, 1 January 2027.)
    private void TellOfMany(List<Monster> about, List<Monster> filling, List<Point> ahead, int counted)
    {
        if (about.Count >= Many)
            TellOn(about, filling, ahead, $"{counted} counted, the others blow up as they die, were fought or are blinded");
    }

    // So many about are told of though few of them are on the way.
    private const int Many = 6;

    // Why the run goes on with a pack on the way, every few seconds at the most. (Into three champion Blood Lords and eight Zealots in the Worldstone Keep, 100 % life to 31 % in
    // 2 s, nothing told of why they were not stopped for; run4611 16:03:39-16:03:41, 1 January 2027.)
    private void TellOn(List<Monster> near, List<Monster> filling, List<Point> ahead, string why)
    {
        var now = Time.GetUtcNow();
        if (now - _told < ToldEvery)
            return;
        _told = now;
        NavigationLog.Line(_logger, $"The run goes on with {near.Count} about, {filling.Count} of them on the way: {why} ({string.Join(", ", near.Take(6).Select(m =>
            $"{m.Class} {m.Position.DistanceTo(_player.Player().Position):0} off, {ahead.Min(p => p.DistanceTo(m.Position)):0} beside the way"))}).");
    }

    private static readonly TimeSpan ToldEvery = TimeSpan.FromSeconds(3);
    private DateTimeOffset _told = DateTimeOffset.MinValue;

    /// <summary>Whether the character hops past what stands about anyway, and never runs; null: they walk.</summary>
    public Func<bool>? Hops { get; init; }

    // As far off as those about count for whether a fight is of use, and as few of them as are fought all the same.
    private const int About = 40, Few = 3;

    // So many about are a crowd, among whom nobody stands still for the lesser part of them.
    private const int Crowd = 15;

    /// <summary>
    /// Whether the way on is better run than fought for: of those about, three at the least and half of them or more take no harm from the character, or one or two of them and no more others, once a fight with one was given up. A fight with the others
    /// among them leaves these at the character and their mercenary all the while. Not once the character is hurt, nor for one who hops.
    /// </summary>
    // (One Sand Maggot fought for 21 s in the Far Oasis among nine Sand Warriors immune to lightning: the mercenary dead of them and the game left, with nothing gained, where three runs
    // across the same level had cost next to nothing; run4429 13:06:25-13:06:52, run4428 12:54:52-12:57:59, 29 December 2026.)
    public bool IsFightNoUse()
    {
        return Hops?.Invoke() != true && _player.Player() is { LifePercent: >= Above } && MostUnhurt();
    }

    private bool MostUnhurt()
    {
        var (unhurt, others) = Those();
        return unhurt.Count >= others && (unhurt.Count >= Few
            // (One or two, once a fight has shown it: two Abyss Knights immune to lightning, given up on and fought again for want of anybody else, a Fire Blast
            // taking a hundredth of their life; driven home five times in three minutes, both all but whole; run4501 07:50:10-07:52:26, 30 December 2026.)
            || unhurt.Exists(m => GivenUp?.Invoke(m) == true));
    }

    // Those about who take no harm from the character, and how many others there are.
    private (List<Monster> Unhurt, int Others) Those()
    {
        if (Monsters is null)
            return ([], 0);
        var me = _player.Player();
        var about = Monsters.Enemies(me.Position, About).ToList();
        var unhurt = about.Where(m => Unhurt(me, m)).ToList();
        return (unhurt, about.Count - unhurt.Count);
    }

    /// <summary>
    /// Hops to a spot with a charge of a staff on the weapon swap, past a pack that fills the way to what is reached for good (<see cref="ForGood"/>) or is upon the character on it;
    /// false without one. Null: never.
    /// </summary>
    // (Lam Esen's Tome 60 steps from the temple's door, and fifteen Night Lords and Wailing Beasts at it, extra strong and teleporting: driven out seven times in eight minutes, the last
    // visits with none of them killed, 21 charges of Teleport unused; run4656 07:25:43-07:32:42, 2 January 2027.)
    public Func<Point, CancellationToken, Task<bool>>? Hop { get; init; }

    /// <summary>
    /// Whether the staff has charges to spare for a way that is gone again and again: a pack on any run is hopped past then, not only on the way to what is reached for good; null: never.
    /// </summary>
    // (Six tries at the way to Mephisto in Hell lost in four minutes to the Maulers on it, stunned and out of the game at 38 % and 58 %, with 15 charges left; run4657 07:58:28 to run4658
    // 08:01:38, 2 January 2027.)
    public Func<bool>? HopToSpare { get; init; }

    // As far as a hop is cast, as far on as makes one worth its charge, and as far from any of them as it ends where there is such a spot.
    private const int HopReach = 18, HopWorth = 8, HopClearOf = 4;

    // Those upon the character, a pack at the least and a danger to them: nobody outruns them on foot.
    // (Ten at the temple's door, three champion Night Lords among them, 90 % of their life to 39 % in under 2 s before the first step; run4657 07:41:55-07:41:57, 2 January 2027.)
    private List<Monster> Upon()
    {
        var me = _player.Player();
        return Monsters?.Enemies(me.Position, AtHand).Where(m => SeesNothing?.Invoke(me, m) != true).ToList() is { Count: >= Pack } upon
            && Threats?.Assess(me, me.Position, upon, ThreatStay.Working).IsDanger == true ? upon : [];
    }

    // The farthest spot of the way a hop reaches, clear of them where one is.
    private Point? Landing(MapGrid grid, Point target)
    {
        if (Monsters is null)
            return null;
        var here = _player.Player().Position;
        // (Until the first step of a walk here the way is the last walk's, of the level before as like as not.)
        var way = Way?.Invoke() is { Count: > 0 } walked && walked.Any(p => p.DistanceTo(here) <= HopWorth) ? walked : grid.FindPath(here, target) ?? [];
        if (way.Count == 0)
            return null;
        var about = Monsters.Enemies(here, 2 * HopReach).Select(m => m.Position).ToList();
        var at = Enumerable.Range(0, way.Count).MinBy(i => way[i].DistanceTo(here));
        var spots = way.Skip(at).Where(p => p.DistanceTo(here) is >= HopWorth and <= HopReach && grid.HasRoomToStand(p)).ToList();
        var clear = spots.Where(p => about.TrueForAll(m => m.DistanceTo(p) >= HopClearOf)).ToList();
        return (clear.Count > 0 ? clear : spots) is { Count: > 0 } ends ? ends[^1] : null;
    }

    // The most runs begun anew on one way.
    private const int MostRuns = 3;

    /// <summary>
    /// Walks to within <paramref name="arriveWithin"/> of <paramref name="target"/>, or until <paramref name="until"/> holds: run past what stands about where the level is run through
    /// (<see cref="RunAsync"/>), else fought for, and run from where a fight turns out to be of no use (<see cref="IsFightNoUse"/>). True when the character ran all the way.
    /// </summary>
    /// <param name="grid">The level's walkable grid.</param>
    /// <param name="target">Where to.</param>
    /// <param name="arriveWithin">How near is there.</param>
    /// <param name="what">What is there, by name, for the panel and the log.</param>
    /// <param name="until">Ends the way, as there, once it holds.</param>
    /// <param name="words">The step on the panel while the way is fought for; null: the walk's own.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<bool> OrFightAsync(MapGrid grid, Point target, int arriveWithin, string what, Func<bool> until, Func<IDisposable>? words = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(until);
        for (var runs = 1; ; runs++)
        {
            var ran = await RunAsync(grid, target, arriveWithin, what, until, cancellationToken).ConfigureAwait(false);
            var again = false;
            var mayRun = !ran && runs < MostRuns;
            using (words?.Invoke())
            using (mayRun ? Leave?.When(IsFightNoUse) : null)
                await _bus.InvokeAsync(new WalkTo(grid, target, arriveWithin, Fight: !ran, Until: () => until() || (again = mayRun && IsFightNoUse())), cancellationToken).ConfigureAwait(false);
            if (!again || until())
                return ran;
        }
    }

    /// <summary>The time, for how long the character has stood pressed against somebody.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;

    // Pressed against somebody this long, nobody is run past: some four steps' time.
    private static readonly TimeSpan PressedFor = TimeSpan.FromMilliseconds(700);

    // As far as one has to come for not standing still, and as near as the one stands who is in the way.
    private const int Moved = 2, Against = 5;

    private (Point At, DateTimeOffset Since) _stood;

    /// <summary>Throws back whoever the character stands pressed against on a run, each once a run, and the run goes on (<see cref="Combat.PushAside"/>); false when it cannot. Null: never.</summary>
    // (Pressed for 0.7 s against a Strangler 2 off, immune to lightning, on the way to the Chaos Sanctuary, and an Urdar behind it "fought from here", 95 % of its life left after 12 s:
    // home at 35 %; run4507 09:09:09-09:09:38, 30 December 2026.)
    public Func<Monster, CancellationToken, Task<bool>>? ThrowBack { get; init; }

    // Pressed against somebody this long, they are thrown back: as on a straight walk.
    private static readonly TimeSpan ThrownAfter = TimeSpan.FromMilliseconds(400);

    // How long the character has stood on one spot; time in an action the game finishes first (a blow's recovery, a cast) is none of it.
    private TimeSpan StoodFor(MainPlayer me)
    {
        var now = Time.GetUtcNow();
        if (_stood.Since == default || me.IsInAction || _stood.At.DistanceTo(me.Position) > Moved)
            _stood = (me.Position, now);
        return now - _stood.Since;
    }

    // Who the character stands pressed against, not thrown back on this run yet.
    private Monster? PressedAgainst(HashSet<UnitId> thrown)
    {
        var me = _player.Player();
        if (ThrowBack is null || Monsters is null || StoodFor(me) < ThrownAfter || Way?.Invoke() is not { Count: > 0 } way)
            return null;
        var at = Enumerable.Range(0, way.Count).MinBy(i => way[i].DistanceTo(me.Position));
        return Movement.WalkMobility.Blocker(me.Position, way[Math.Min(way.Count - 1, at + Against)], Monsters.Enemies(me.Position, Against).Where(m => !thrown.Contains(m.Id) && BlowsUp?.Invoke(m) != true));
    }

    // Those who close a passage the way leads through and take harm from the character, however few and whatever they are to them: none gets past them on foot. Told by there being no way round, or by the character standing
    // pressed against them. (A Sand Maggot fills the lanes of the Maggot Lair: run against for 11 s with Sand Warriors coming up behind, the portal then rose beyond it, and the game was left
    // at 8 % life; run4426 12:36:38-12:37:02, 29 December 2026.)
    // (Nor those that only the attack kept in reserve scratches: two Abyss Knights "fought from here" a few steps into the run, and out at 50 % and 43 % life, theirs whole; run4492
    // 04:18:19-04:18:40, 30 December 2026.)
    // (Told by the map, each counts once: a barricade's gate 25 steps ahead, "fought from here" for a tenth of a second and there still, ended the run at 94 % life, and the walk after it went
    // round the gate, no step longer; run4518 14:59:32-14:59:34, 30 December 2026.)
    private List<Monster> Closing(MapGrid grid, Point target, HashSet<UnitId> fought, out bool pressedAgainst)
    {
        pressedAgainst = false;
        var me = _player.Player();
        var stood = StoodFor(me);
        if (Way?.Invoke() is not { Count: > 0 } way || Monsters is null)
            return [];
        var at = Enumerable.Range(0, way.Count).MinBy(i => way[i].DistanceTo(me.Position));
        var ahead = way.Skip(at).Take(Ahead).ToList();
        var near = Monsters.Enemies(me.Position, Ahead + Beside).Where(m => BlowsUp?.Invoke(m) != true && !Unhurt(me, m)).ToList();
        if (stood >= PressedFor && near.Where(m => m.Position.DistanceTo(me.Position) <= Against && ahead.Any(p => p.DistanceTo(m.Position) <= Moved)).ToList() is { Count: > 0 } pressed)
        {
            pressedAgainst = true;
            return pressed;
        }

        // (Round them to where the way goes on behind them, not to its far end: that is never within 40 steps of these 25, so no way round was ever found, and whoever stood within 2 of
        // the way in the open "filled" it: a Flesh Beast, a Pit Lord alone, fought from there with the rest coming up behind, nine times on the way to the City of the Damned and
        // driven home from the fights; run4466 22:36:02-22:36:35, run4467 22:37:51-22:40:38, 29 December 2026.)
        var positions = near.Select(m => m.Position).ToList();
        var behind = way.Skip(at + Ahead).Take(Beside).Where(p => !Walker.InTheirWay(grid, p, positions, me.Position, target)).Select(p => (Point?)p).FirstOrDefault() ?? target;
        return near.Count > 0 && Walker.MonstersOnWay(grid, me.Position, positions, ahead, behind) is { Around: null }
            ? [.. near.Where(m => !fought.Contains(m.Id) && ahead.Any(p => Walker.Closes(grid, p, m.Position, me.Position, behind)))] : [];
    }

    // So near what is reached for good, straight and by the way that is left, nobody ahead is stopped for: some two seconds' run.
    private const int LastSteps = 30, LastWay = 45;

    /// <summary>Whether what is reached and kept for good (a waypoint) is run for whatever stands about, as the run has to succeed only once; null: as any other way.</summary>
    public Func<MainPlayer, bool>? ForGood { get; init; }

    /// <summary>Runs to a waypoint not theirs yet, as <see cref="RunAsync"/> does, also where another way would be fought (<see cref="ForGood"/>).</summary>
    // (Four levels in a row run through at the first try, the City of the Damned's waypoint at the end of it, and then six tries in the River of Flame fought from its first steps, each
    // out among Urdars and Maw Fiends 300 steps short of its waypoint; run4473 23:43:53-23:51:39, 29 December 2026.)
    internal Task<bool> RunForGoodAsync(MapGrid grid, Point target, int arriveWithin, string what, CancellationToken cancellationToken = default) =>
        RunWhereAsync(grid, target, arriveWithin, what, null, player => _where(player) || ForGood?.Invoke(player) == true, cancellationToken, forGood: true);

    /// <summary>Runs to within <paramref name="arriveWithin"/> of <paramref name="target"/>, or until <paramref name="until"/> holds: true when the character is there, still well.</summary>
    /// <param name="grid">The level's walkable grid.</param>
    /// <param name="target">Where to.</param>
    /// <param name="arriveWithin">How near is there.</param>
    /// <param name="what">What is there, by name, for the panel and the log.</param>
    /// <param name="until">Ends the run, as there, once it holds.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public Task<bool> RunAsync(MapGrid grid, Point target, int arriveWithin, string what, Func<bool>? until = null, CancellationToken cancellationToken = default) =>
        RunWhereAsync(grid, target, arriveWithin, what, until, _where, cancellationToken);

    private async Task<bool> RunWhereAsync(MapGrid grid, Point target, int arriveWithin, string what, Func<bool>? until, Func<MainPlayer, bool> where, CancellationToken cancellationToken, bool forGood = false)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var from = _player.Player();
        // (Cursed with anyone about, on all the same: what comes after a run is a fight, and that is the worst of it. With nobody about it ends, for the healer in town. A unique
        // Dark Lord 9 off that cursed them, with two more: stopped at 99 % life, 30 s into a run nothing had touched, fought, and out of the game at 53 %; run4375 19:59:36-20:00:00.
        // Back through their portal among eleven, cursed in the first second and no run for
        // it: 100 % to dead in 6 s, a doll blown up beside them for 700 of 1078; run4367 18:38:29-18:38:35, 28 December 2026.)
        // (What is reached once and kept is worth its last steps whoever stands about, hurt or not: 94 % life and the last bend before Anya behind them after two minutes of running, Kessra
        // stopped to fight Frozenstein's Yetis for a click that takes a moment, and was out of the game 2 s later at 42 %; run4523 16:18:32-16:18:34, 30 December 2026. What is deadly
        // still sends the character home or out of the game: that is the heartbeat's to say.)
        bool Last() => forGood && _player.Player() is var here && here.Area == from.Area && here.Position.DistanceTo(target) <= LastSteps
            && Way?.Invoke() is { Count: > 0 } left && left.Count - Enumerable.Range(0, left.Count).MinBy(i => left[i].DistanceTo(here.Position)) <= LastWay;
        bool Well() => Last() || _player.Player() is var now && (now.LifePercent >= Above
                && (!Town.HealInTownHandler.Cursed(now) || Monsters?.Enemies(now.Position, Ahead).Any() == true)
            || BlowsUp is { } blowsUp && Monsters?.Enemies(now.Position, AmongThem).Any(blowsUp) == true);
        if (!Well())
            return false;
        var noUse = !where(from);
        if (noUse && !IsFightNoUse())
            return false;
        NavigationLog.Line(_logger, $"To {what} past what stands about, without a fight: {(noUse ? "most of it takes no harm from them" : "the way on counts for more")}.");
        // (A run begun for those who take no harm is over once others are the most of those about. Begun for five Stranglers immune to lightning, it went on past them into Maw Fiends,
        // Grotesque Wyrms and more, 17 of them all about the character, the portal out of sight, and the game given up at 52 % life ten kills into it; run4499 07:21:37-07:21:48,
        // 30 December 2026.)
        // (The others, counted: asked as "no longer three who take no harm", a run past three Abyss Knights was over after a second as one of them was out of sight, and the two left
        // drove the character home, four times in a row; run4501 07:53:15-07:54:25, the same day.)
        bool OthersNow() => noUse && Those() is var (unhurt, others) && others >= Pack && others > unhurt.Count;
        Begun?.Invoke(from.Area);
        var fought = new HashSet<UnitId>();
        var foughtAtHand = new HashSet<UnitId>();
        var thrown = new HashSet<UnitId>();
        var blinds = Blind is not null; // (until a cast of it fails)
        var owed = false; // (a portal among them that waits for room)
        var why = "they are hurt"; // (what ended it, for the log)
        var (armoured, justRenewed) = (from.Position, false); // (where that which soaks blows was last cast)
        var canHop = Hop is not null; // (until one cannot be made)
        bool Hopping() => canHop && (forGood || HopToSpare?.Invoke() == true);
        async Task<bool> HoppedPastAsync(List<Monster> them)
        {
            if (them.Count == 0 || !Hopping() || until?.Invoke() == true || _player.Player().Area != from.Area)
                return false;
            canHop = Landing(grid, target) is { } landing && await Hop!(landing, cancellationToken).ConfigureAwait(false);
            if (canHop)
                NavigationLog.Line(_logger, $"{them.Count} in the way to {what}, {them[0].Class} among them: a hop past them with their staff.");
            return canHop;
        }

        while (Well() && until?.Invoke() != true)
        {
            RunOn?.Invoke(target);
            // (Before anything else: every buff and portal is a second among them.)
            if (canHop && await HoppedPastAsync(Upon()).ConfigureAwait(false))
                continue;

            // (Nobody near: the time for town, if something is needed from there that every stretch of a run uses up.)
            if (!Last() && ToTownFor is { } errand && Monsters?.Enemies(_player.Player().Position, TownErrandInterjection.QuietWithin).Any() != true)
            {
                await errand(cancellationToken).ConfigureAwait(false);
                if (_player.Player().Area != from.Area)
                    return false;
            }

            // (Not for one that stops at once for those in the way, whose fight puts its own on: 12 of 60 runs put Burst of Speed on and fought from the same spot, half a second
            // lost and Fade taken off by it; run4511 10:27:09-10:27:18, 30 December 2026.)
            bool free;
            using (new SlowTimer(Time, _logger, "those on the way of the run"))
                free = !justRenewed && Protect is not null && (Last() || InTheWay(fought, blinds).Count == 0) && Closing(grid, target, fought, out _).Count == 0;
            RunOn?.Invoke(target);
            if (free && Protect is { } protect)
            {
                await protect(cancellationToken).ConfigureAwait(false);
                armoured = _player.Player().Position;
            }

            justRenewed = false;
            DrinkAlong?.Invoke();
            RunOn?.Invoke(target);
            using (new SlowTimer(Time, _logger, "a way out on the run"))
                await _bringPortal(cancellationToken).ConfigureAwait(false);
            await RefreshAsync(Unhurried, cancellationToken).ConfigureAwait(false);
            if (HoldAura is { } hold)
                await hold(cancellationToken).ConfigureAwait(false);
            var began = _player.Player().Position;
            List<Monster> filling = [];
            Monster? against = null;
            var (seen, stretched, pressed, bare, beset) = (false, false, false, false, false);
            _stood = default;
            RunOn?.Invoke(target);
            await _bus.InvokeAsync(new WalkTo(grid, target, arriveWithin, Fight: false,
                Until: () => !Well() || until?.Invoke() == true || (stretched |= _player.Player().Position.DistanceTo(began) >= Stretch) || (seen = blinds && SeenByACrowd?.Invoke() == true)
                    || (against = PressedAgainst(thrown)) is not null || !Last() && (filling = InTheWay(fought, blinds)).Count > 0 || (filling = Closing(grid, target, fought, out pressed)).Count > 0
                    || owed && PortalWaits?.Invoke() != true || OthersNow() || (beset = canHop && Upon().Count > 0 && Hopping())
                    || (bare = RenewArmour is not null && !Last() && _player.Player().Position.DistanceTo(armoured) >= Armoured && ArmourDue?.Invoke(_player.Player()) == true && Monsters?.Enemies(_player.Player().Position, Ahead).Any() == true),
                What: what), cancellationToken).ConfigureAwait(false);
            if (until?.Invoke() != true && OthersNow())
            {
                why = "most of those about take harm from them now";
                break;
            }

            if (bare && until?.Invoke() != true && Well() && _player.Player().Area == from.Area)
            {
                await RenewArmour!(cancellationToken).ConfigureAwait(false);
                (armoured, justRenewed) = (_player.Player().Position, true);
                continue;
            }

            // (Whether it can be thrown or not: once.)
            if (against is not null && Well() && until?.Invoke() != true)
            {
                thrown.Add(against.Id);
                await ThrowBack!(against, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (owed && PortalAmongThem is { } waited && until?.Invoke() != true && Well() && _player.Player().Area == from.Area && PortalWaits?.Invoke() != true)
            {
                owed = false;
                await waited(cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (seen && Blind is { } blind && Well())
            {
                blinds = await blind(cancellationToken).ConfigureAwait(false);
                // (Most stand still for a few seconds now: the half second a portal takes is theirs.)
                owed = blinds && PortalAmongThem is not null && PortalWaits?.Invoke() == true;
                if (blinds && !owed && PortalAmongThem is { } open)
                    await open(cancellationToken).ConfigureAwait(false);
                if (blinds)
                    await RefreshAsync(Against, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (beset || Well() && await HoppedPastAsync(filling).ConfigureAwait(false))
                continue;

            if (filling.Count > 0 && Well())
            {
                var ids = filling.Select(m => m.Id).ToHashSet();
                if (ids.IsSubsetOf(pressed ? foughtAtHand : fought))
                {
                    why = "those fought for it fill the way still";
                    break; // (the rest of the way is fought for)
                }

                // (One or two ahead are no reason to stand among more than they are: a Bone Mage at a narrow spot 25 steps on, "fought from here", and the eight Ghosts behind were round the
                // character within 2 s, out of the game at 66 % life; run4521 15:42:41-15:42:43, 30 December 2026. Pressed against them, they are fought or thrown back all the same.)
                // (Nor is a pack that is the lesser part of a crowd: past nine Dark Archers, slowed by their leader's Holy Freeze, with five more and a Blood Lord ahead, "6 fill the way: fought from here", 87 %
                // life to 45 % in 2 s, and dead with none killed; run4603 16:34:41-16:34:48, 31 December 2026. Over 200 runs, of those stopped for a lesser part of 15 or more about, 48 of 66 ended out of the
                // game or home, and of those run on among as many, 17 of 49; among fewer than that the two are alike.)
                int Others(int within) => Monsters!.Enemies(_player.Player().Position, within)
                    .Count(m => !ids.Contains(m.Id) && BlowsUp?.Invoke(m) != true && SeesNothing?.Invoke(_player.Player(), m) != true);
                if (!pressed && (ids.Count < Pack && Others(Ahead) >= Pack || Others(About) is var others && others > ids.Count && others + ids.Count >= Crowd))
                {
                    fought.UnionWith(ids);
                    continue;
                }

                fought.UnionWith(ids); // (once from afar: whoever is left after it is run past, and fought once more when the character stands pressed against them)
                if (pressed)
                    foughtAtHand.UnionWith(ids);
                NavigationLog.Line(_logger, $"{filling.Count} fill the way to {what}, {filling[0].Class} among them: fought from here.");
                await _bringPortal(cancellationToken).ConfigureAwait(false);
                // (And with them running up already, once the last is over a second's run off: of the seventeen games left within seconds of such a stop on 30 December 2026, fourteen had their portal 18
                // to 54 steps behind or out of sight, where those with one at the stop went home by it and kept what was killed; run4524 16:32:04-16:32:06 the last of them.)
                if (PortalAmongThem is { } wayOut)
                    await wayOut(cancellationToken).ConfigureAwait(false);
                // (Not with a pack at the character already: they are stunned and blinded first, and it is put on in the fight. Fade cast among fourteen Infidels and Bone Mages, 76 % to
                // 44 % of Kessra's life before the first stun and 16 % as the game was left; run4528 17:40:14, 30 December 2026.)
                if (ReadyToFight is { } ready && !(Monsters?.Enemies(_player.Player().Position, AtHand).Count() >= Pack))
                    await ready(cancellationToken).ConfigureAwait(false);
                await _bus.InvokeAsync(new Combat.ClearAround(Ahead, m => ids.Contains(m.Id)), cancellationToken).ConfigureAwait(false);
                if (_player.Player().Area != from.Area)
                {
                    why = "the fight led out of the level";
                    break;
                }

                continue;
            }

            // (A stretch is one as the walk saw it end: read a step short of it a moment later, six runs of the seven that "ended 39 on" or "40 on" were given up at 77 % life and more, and
            // the rest of the way fought for; run4518 14:56:38, 30 December 2026.)
            if (_player.Player() is var now && (now.Area != from.Area || !stretched && now.Position.DistanceTo(began) < Stretch))
            {
                if (Well())
                    why = $"the walk ended {now.Position.DistanceTo(began):0} on";
                break; // (there, or a walk that ended for a reason of its own)
            }
        }

        // (Ended without a word, a run could not be told from one that was never begun; run4375 19:59:36, 28 December 2026.)
        // (Nor is one that ended on its way a way run, however well the character is: told as one, the rest was walked with nobody fought, blinded or fled from. Kessra went on
        // through the Flayer Jungle at 100 % life for half a minute, one Flayer about as the run ended, 30 of them at the end, home at 57 %; eight such ends in six runs of the bot,
        // run4450 18:19:27-18:20:04, 29 December 2026.)
        // (Nor is one level more behind them the level ahead: a step back in a fight by the border, over it into the Outer Steppes, and the run counted as over; run4471 23:31:17, the
        // same day.)
        // (There is as the walk saw it end, too: read a moment later, the last step still under way, Osmund stood 4 and a bit from the Tree of Inifuss where 4 was there, at 100 % life. The one
        // click the run was for never came, the pack about the tree was fought from its middle, and the game left 12 s later; run4562 02:28:53-02:29:05, 31 December 2026.)
        var there = until?.Invoke() == true;
        if (_player.Player() is var last && !(there |= until is null && last.Area != from.Area || last.Position.DistanceTo(target) <= arriveWithin + Moved))
            NavigationLog.Line(_logger, $"The run to {what} ended {last.Position.DistanceTo(target):0} from it: {last.LifePercent} % life, {(Town.HealInTownHandler.Cursed(last) ? "cursed, " : "")}"
                + $"{Monsters?.Enemies(last.Position, Ahead).Count() ?? 0} monsters within {Ahead}; {why}.");
        return there && Well();
    }
}
