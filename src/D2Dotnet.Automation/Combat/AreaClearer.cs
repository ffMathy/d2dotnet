using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Stage 34 of the architecture's migration: the SampleBot's Bot.FightNearby (Bot.Fight.cs), moved verbatim with its comments.
// The choice of the next monster is the ITargetSelector's (SummonersFirstSelector, the same order), the reads the
// MonsterQueries', the monsters given up on the TargetBlacklist's; the fight of one monster was still the
// bot's (ILegacyCombat.Fight, stage 35's FightEngine), whose FightNearby forwarded here.
// Stage 62: FightNearbyAsync, each fight of one monster awaited, a token passed down.
// Stage 69 (step 9): the ILegacyCombat seam retired: her read is the HeartbeatPlayer's, the grid the IPlayerGrid's, the
// retreat flag the IWalkState's, the fight of one monster the IMonsterFight's (the FightEngine), the fight's range
// ThreatTracker.FightRange (Bot.FightRange, one constant); the same calls in the same order.

/// <summary>Clears the enemies near her: summoners first, then those in a clear line, then those she can walk to.</summary>
public sealed class AreaClearer : INearbyFight
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what she does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly MonsterQueries _monsters;
    private readonly TargetBlacklist _blacklist;
    private readonly ITargetSelector _selector;
    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly IWalkState _walk;
    private readonly Wolverine.IMessageBus _bus;
    private readonly IActivityReporter _reporter;

    /// <summary>Clears by the fights sent on <paramref name="bus"/>, picking with <paramref name="selector"/>.</summary>
    /// <param name="monsters">The enemies near her and what they are.</param>
    /// <param name="blacklist">The monsters given up on.</param>
    /// <param name="selector">The next monster to fight.</param>
    /// <param name="player">Her, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="grid">The walkable grid of the level she stands in.</param>
    /// <param name="walk">Her travel and retreat flags, and the walk under way.</param>
    /// <param name="bus">The commands' bus: the fight of one monster (FightMonster).</param>
    /// <param name="reporter">The step on the panel.</param>
    public AreaClearer(MonsterQueries monsters, TargetBlacklist blacklist, ITargetSelector selector, HeartbeatPlayer player, IPlayerGrid grid,
        IWalkState walk, Wolverine.IMessageBus bus, IActivityReporter reporter)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(blacklist);
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(reporter);
        (_monsters, _blacklist, _selector, _player, _grid, _walk, _bus, _reporter) = (monsters, blacklist, selector, player, grid, walk, bus, reporter);
    }

    /// <summary>
    /// What the monsters are to her and which she came for (null: every monster near is fought, and a lightning-enchanted
    /// one is too much for her under a level).
    /// </summary>
    public Engagement? Engagement { get; init; }

    /// <summary>How far she casts with the skill she would use (<see cref="CastReach"/>); null: <see cref="RangedPositioning.CastRange"/>.</summary>
    public CastReach? Reach { get; init; }

    /// <summary>The hunt for gold its fights are told to (null: none).</summary>
    public D2Dotnet.Automation.Survival.GoldHunt? Hunt { get; init; }

    /// <summary>Her mercenary's state, told when she has to leave a monster none of her skills hurt while he is dead; null: not told.</summary>
    public D2Dotnet.Automation.Town.MercenaryState? Mercenary { get; init; }

    /// <summary>
    /// How she gets clear of monsters none of her skills hurt when nothing else is left to fight (null: she stays where she is).
    /// </summary>
    // (Run2879, 08:58:14 to 08:58:32, the Throne of Destruction: Doom Knights immune to her stood on her, no fight was picked
    // with them, and she stood among them 18 s with no input, 85% to 37% life, until she left the game.)
    public D2Dotnet.Automation.Movement.IMovement? Movement { get; init; }

    /// <summary>The clock she waits on while her mercenary kills what she cannot hurt (null: she does not wait for him).</summary>
    public IGameClock? Clock { get; init; }


    // (Hell's Den of Evil, run2907 13:20-13:27: its fire immunes left alive at each pass, the level never cleared, she went
    // back to Akara and in again eight times. Her mercenary kills them while she stands clear; given up on when none of them
    // loses life for this long, or at all after the longest.)
    private const int RaiserBeside = 5;
    private static readonly TimeSpan MercenaryStalls = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan MercenaryLongest = TimeSpan.FromSeconds(60);

    private async Task LeaveImmunesToHerMercenary(int range, Func<Monster, bool>? worth, CancellationToken cancellationToken)
    {
        if (Clock is not { } clock || Mercenary is not { MercenaryDead: not true } || _player.Player().Area.IsTown())
            return;
        // (Only those within reach as her own fights judge it (ThreatTracker.InReach): her mercenary keeps by her and goes no
        // further round a wall than she would. Run2943 21:17:48-21:17:57, the Tower Cellar: the Countess, immune to both
        // her elements in Hell, 38 off but round a wall; 8 s of "keeping clear" while he never came near her.)
        List<Monster> Left() => _monsters.Enemies(_player.Player().Position, range + ImmuneClose)
            .Where(m => _monsters.IsImmune(_player.Player(), m) && !_blacklist.GivenUp(m.Id) && worth?.Invoke(m) != false
                && ThreatTracker.InReach(_grid.GridHere(), _player.Player().Position, m.Position, RangedPositioning.MissileHalfWidth)).ToList();
        var left = Left();
        if (left.Count == 0)
            return;
        var started = clock.Time.GetUtcNow();
        var progress = started;
        var life = left.Sum(m => m.LifePercent);
        CombatLog.Line(Logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, $"Left {left.Count} monsters immune to her skills ({string.Join(", ", left.Select(m => m.Class).Distinct())}) to her mercenary.");
        while (left.Count > 0 && clock.Time.GetUtcNow() - progress < MercenaryStalls && clock.Time.GetUtcNow() - started < MercenaryLongest
               && Mercenary is { MercenaryDead: not true })
        {
            // (A mark a round: the wait for him is ended between two looks, as any other step.)
            await Steps.MarkAsync("keeping clear while her mercenary kills the monsters her skills cannot hurt", cancellationToken).ConfigureAwait(false);
            // The one that raises or makes the others first, as in her own fights (KillFirstRank): her mercenary goes for what
            // is by her, so she stands by it. (Hell's Den of Evil, run2911 13:41-13:43: fire-immune Fallen Shamans raised the
            // Fallen her mercenary had killed, she kept clear of all alike, and the Den was never emptied.)
            if (left.Where(m => _monsters.KillFirstRank(m) > 0).OrderByDescending(_monsters.KillFirstRank)
                    .ThenBy(m => _player.Player().Position.DistanceTo(m.Position)).FirstOrDefault() is { } raiser
                && Movement is { } movement && _player.Player().Position.DistanceTo(raiser.Position) > RaiserBeside
                && _grid.GridHere().NearestWalkable(raiser.Position, RaiserBeside) is { } by && _monsters.Crowding(by, raiser.Id).Count == 0)
            {
                await Steps.MarkAsync($"bringing her mercenary to the {raiser.Class}, which raises the others and her skills cannot hurt", cancellationToken).ConfigureAwait(false);
                await movement.MoveAsync(new D2Dotnet.Automation.Movement.MoveRequest(by) { CastTo = by, Quick = true }, cancellationToken).ConfigureAwait(false);
            }
            // The others: she comes up to within the boss fight's band of the nearest (MercenaryBossFight.Far), out of its reach
            // (Close), as her mercenary follows her and fights what is by her, not what she stands 20 off. (Runs 2941 to 2943:
            // of eight such waits, her mercenary got the immune one once; the other seven were 8 s of "keeping clear" with
            // him by her side, a Devilkin and the Countess 20 to 40 off.)
            // Never in among others (MonsterQueries.Crowding): there she stands clear and lets him come to them.
            else if (Movement is { } comeUp && left[0] is var nearest && _player.Player().Position is var at && at.DistanceTo(nearest.Position) > MercenaryBossFight.Far
                     && _grid.GridHere().NearestWalkable(Toward(nearest.Position, at, (MercenaryBossFight.Close + MercenaryBossFight.Far) / 2), RaiserBeside) is { } near
                     && _monsters.Crowding(near, nearest.Id).Count == 0)
            {
                await Steps.MarkAsync($"bringing her mercenary to the {nearest.Class}, which her skills cannot hurt", cancellationToken).ConfigureAwait(false);
                await comeUp.MoveAsync(new D2Dotnet.Automation.Movement.MoveRequest(near) { CastTo = near, Quick = true }, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await Steps.MarkAsync("getting clear of monsters her skills cannot hurt", cancellationToken).ConfigureAwait(false);
                await GetClearOfImmunesAsync(_player.Player(), worth, cancellationToken).ConfigureAwait(false);
            }
            // (Kept: the pace at which her mercenary's progress is looked at; his blows show in no flag of hers to wait on.)
            await clock.DelayAsync(TimeSpan.FromMilliseconds(150), "AreaClearer.Mercenary", cancellationToken).ConfigureAwait(false);
            left = Left();
            var now = left.Sum(m => m.LifePercent);
            if (now < life)
                progress = clock.Time.GetUtcNow();
            life = now;
        }

        // Not got: given up on for a while, not waited for again at the next look. (run2941 18:55:58-18:56:31, the Tower
        // Cellar: one Devilkin immune to her by the next landing, her mercenary far behind; four waits of 8 s for it in a row,
        // each from "fighting them from here first".)
        foreach (var stalled in left)
            _blacklist.GiveUp(stalled.Id, MercenaryLongest);
        CombatLog.Line(Logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, left.Count == 0
            ? $"Her mercenary killed the monsters immune to her skills in {(clock.Time.GetUtcNow() - started).TotalSeconds:0.0} s."
            : $"Her mercenary did not get them: {left.Count} immune to her skills left after {(clock.Time.GetUtcNow() - started).TotalSeconds:0.0} s ({string.Join(", ", left.Select(m => $"{m.Class} {_player.Player().Position.DistanceTo(m.Position):0} from her, life {m.LifePercent}%"))}).");
    }

    // The point <paramref name="off"/> from <paramref name="from"/> on the way to <paramref name="to"/>.
    private static Point Toward(Point from, Point to, int off)
    {
        var length = from.DistanceTo(to);
        return length <= off ? to : new Point(from.X + (int)Math.Round((to.X - from.X) * off / length), from.Y + (int)Math.Round((to.Y - from.Y) * off / length));
    }

    /// <summary>Where the line of getting clear goes.</summary>
    public Microsoft.Extensions.Logging.ILogger? Logger { get; init; }

    // Close enough to hit her: a melee monster's reach and a step more (the pack's own measure).
    private const int ImmuneClose = OutOfThePack.Close;

    private async Task<bool> GetClearOfImmunesAsync(MainPlayer player, Func<Monster, bool>? worth, CancellationToken cancellationToken)
    {
        if (Movement is not { } movement || player.Area.IsTown()
            || !_monsters.Enemies(player.Position, ImmuneClose).Any(m => _monsters.IsImmune(player, m)))
            return false;
        var near = _monsters.Enemies(player.Position, OutOfThePack.Reach + 45).Select(m => m.Position).ToList();
        var grid = _grid.GridHere();
        if ((OutOfThePack.Landing(grid, player.Position, near, reach: Reach?.For(player) ?? RangedPositioning.CastRange)
             ?? OutOfThePack.Landing(grid, player.Position, near, clear: ImmuneClose)) is not { } to)
            return false;
        await movement.MoveAsync(new D2Dotnet.Automation.Movement.MoveRequest(to) { CastTo = to, Fleeing = true, Quick = true }, cancellationToken).ConfigureAwait(false);
        CombatLog.Line(Logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, $"Got clear of {near.Count} monsters, the near ones immune to her skills (life {player.LifePercent}%): to {to}, {near.Min(e => e.DistanceTo(to)):0} from the nearest.");
        return true;
    }


    // How many fights, with a hop between two, one that comes to blow up at her gets in one go.
    private const int MostBurstFights = 6;

    // The search for a fight over which its parts are logged: a diagnostic's threshold, not a timing of the game.
    private const long SlowSearch = 150;

    /// <summary>
    /// Fights the enemies within <paramref name="range"/> until none is left: summoners first (shamans, nests, Blood
    /// Raven: what makes more monsters), from a little further; then those a missile can reach in a straight line, then
    /// the others the player can walk to within twice the range.
    /// </summary>
    public async Task FightNearbyAsync(int range, Func<Monster, bool>? worth = null, CancellationToken cancellationToken = default) =>
        // (A run of its own: the step shown before it comes back after it.)
        await Steps.RunAsync(ct => FightNearbyCoreAsync(range, worth, ct), cancellationToken: cancellationToken).ConfigureAwait(false);

    private async Task FightNearbyCoreAsync(int range, Func<Monster, bool>? worth, CancellationToken cancellationToken)
    {
        using var fighting = Hunt?.Doing(D2Dotnet.Automation.Survival.HuntWork.Fighting);
        var skipped = new HashSet<UnitId>();
        var raisers = new Dictionary<UnitId, int>(); // the fights with each that raises the others
        var bursting = new Dictionary<UnitId, int>(); // and with each that is on the run to blow up at her
        // (After champions and chests alone, a fight nobody chose the monsters of is with those.)
        if (worth is null && Engagement is { Purpose: FieldPurpose.Prizes } prizes)
            worth = prizes.Choosing(_player.Player, ThreatTracker.FightRange, TimeProvider.System);
        while (true)
        {
            await Steps.MarkAsync("looking for a fight", cancellationToken).ConfigureAwait(false);
            // (No leaving on what a monster is foreseen to do: the user, 17 December 2026, "we should never chicken out just
            // based on predictions". A lightning-enchanted Night Lord 14 away, foreseen at 60% of her life, ended six tries at
            // the High Council. She leaves on what is taken from her, by the survival watch.)
            // (Where the search's time goes, logged when over 150 ms: "looking for a fight" stood 400 to 800 ms in idles of
            // 1 to 3 s with no wait named, run3536.)
            var search = System.Diagnostics.Stopwatch.StartNew();
            var laps = new List<string>();
            void Lap(string part) => laps.Add($"{part} {search.ElapsedMilliseconds} ms");
            var player = _player.Player();
            var grid = _grid.GridHere();
            Lap("the grid");
            // (One on the run to blow up at her is shot on its way, from as far as she sees it.)
            var coming = _monsters.ComingToBurst(player.Position).Select(m => m.Id).ToHashSet();
            Lap("those coming to blow up");
            // (One that goes first, a summoner or one that curses her, from as far as SummonerPriority leaves a fight for it, whatever
            // the fight's range and whatever it is worth: else the fight was left for one the next pick could not see, again and
            // again, six Doom Knights in 2 s with not a shot, the Chaos Sanctuary, run3585 22:31:05-22:31:07.)
            var firstFrom = Math.Max(range, ThreatTracker.FightRange) + MonsterQueries.SummonerReach;
            bool GoesFirst(Monster m) => _monsters.KillFirstRank(m) > 0 && player.Position.DistanceTo(m.Position) <= firstFrom;
            var read = _monsters.Enemies(player.Position, Math.Max(firstFrom, coming.Count > 0 ? MonsterQueries.BurstComesFrom : 0)).ToList();
            Lap($"{read.Count} read");
            var inRange = read.Where(m => !skipped.Contains(m.Id) && !_blacklist.GivenUp(m.Id) && !_blacklist.Hopeless(player, m) && (player.Position.DistanceTo(m.Position) <= range || coming.Contains(m.Id)
                || GoesFirst(m))).ToList();
            Lap($"{inRange.Count} in range");
            var hurt = inRange.Where(m => !_monsters.IsImmune(player, m)).ToList();
            Lap($"{hurt.Count} she can hurt");
            var enemies = hurt.Where(m => worth?.Invoke(m) != false || GoesFirst(m)).ToList();
            Lap($"{enemies.Count} worth it");
            var target = _selector.Next(player, grid, enemies);
            Lap("the target chosen");
            if (search.ElapsedMilliseconds > SlowSearch)
                CombatLog.Line(Logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, $"Slow: looking for a fight took {search.ElapsedMilliseconds} ms: {string.Join(", ", laps)} (from the start).");
            if (target is null)
            {
                // Left alone, one none of her skills hurt, with nobody to kill it: her mercenary is needed back.
                if (Mercenary is { MercenaryDead: true, NeededAgainstImmunes: false } his
                    && _monsters.Enemies(player.Position, range).Any(m => _monsters.IsImmune(player, m) && worth?.Invoke(m) != false))
                    his.NeededAgainstImmunes = true;

                // And not stood among them: they hit her while nothing of hers hurts them.
                await Steps.MarkAsync("getting clear of monsters her skills cannot hurt", cancellationToken).ConfigureAwait(false);
                await GetClearOfImmunesAsync(player, worth, cancellationToken).ConfigureAwait(false);
                // And left to her mercenary to kill, not walked away from (a level to clear is never cleared so).
                await LeaveImmunesToHerMercenary(range, worth, cancellationToken).ConfigureAwait(false);

                return;
            }

            if (!ThreatTracker.InReach(grid, player.Position, target.Position, RangedPositioning.MissileHalfWidth))
            {
                skipped.Add(target.Id); // behind walls and far round (or no way at all): leave it
                continue;
            }

            // (Its own task of the tree, "fighting the Flayer", a mark before each round.)
            await _bus.InvokeAsync(new Combat.FightMonster(target.Id, Seconds: _monsters.IsSummoner(target) || target.Type is not (MonsterType.Normal or MonsterType.Minion) ? 30 : 12), cancellationToken).ConfigureAwait(false);
            if (Hunt is { On: true } hunt && !_monsters.Enemies(_player.Player().Position, 80).Any(m => m.Id == target.Id))
                hunt.Killed(target);
            // One that raises the others stays the first to fight: a hop out of the pack ended her fight with an Unraveler,
            // it was not picked again, and every other fight was left for it at once, ten of them in a second. After three
            // it is let be for a while, by the fights with the others too.
            if (_monsters.IsSummoner(target) && !_blacklist.GivenUp(target.Id))
            {
                raisers[target.Id] = raisers.GetValueOrDefault(target.Id) + 1;
                if (raisers[target.Id] < 3)
                    continue;
                _blacklist.GiveUp(target.Id, TimeSpan.FromSeconds(10));
            }

            // Hopped away from one that blows up, it still comes: shot at again from there, not left to arrive.
            if (coming.Contains(target.Id) && _monsters.ComingToBurst(_player.Player().Position).Any(m => m.Id == target.Id)
                && (bursting[target.Id] = bursting.GetValueOrDefault(target.Id) + 1) < MostBurstFights)
                continue;

            skipped.Add(target.Id); // one fight each per round: one that ended at once ("no way to it") is not picked again
        }
    }
}
