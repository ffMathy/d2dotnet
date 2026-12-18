using D2Dotnet.Automation.Navigation;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Activities;

// Stage 52 of docs/architecture.md, section 5.6: the SampleBot's QuestRunner.LevelUp and LevelUpUntil (Quests.cs), moved
// verbatim, with the levelling state the level policy reads (_levelling, _levellingIn) and the areas explored in this game.
// Departure, and why: the goal runner still calls it (through Goals.IActivityPreparation.LevelUpAsync) after the town chores (Prepare),
// as QuestRunner.Run did; putting it first in the selector would run it before them (a behaviour change for its own
// commit).
// Stage 69 (step 17): the ILegacyLevelling seam is retired: the roles it forwarded to are the LevellingRoles.

/// <summary>What the level policy reads of the levelling: whether it is under way, and where.</summary>
/// <remarks>
/// Default <see cref="LevellingActivity"/> itself. One of your own, registered before <c>AddD2Automation</c>,
/// reaches what asks for the interface; the services that use more of the class keep the library's, unless that
/// class is registered too.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="ILevellingProgress"/></example>
public interface ILevellingProgress
{
    /// <summary>
    /// True while levelling: its flights are not the quest's (counted, they raised the level wanted faster than she
    /// gained levels: 35 wanted at 31 within half an hour).
    /// </summary>
    bool Levelling { get; }

    /// <summary>The area she is levelling in (the one she was going to, not the one she stands in), or null.</summary>
    AreaId? LevellingIn { get; }
}

/// <summary>
/// Levels in the areas the <see cref="ILevellingAreaSelector"/> picks until her level is <see cref="TargetLevel"/>: the
/// hardest one she is ready for that this game has not explored yet, else the next one up; a new game when all are
/// explored; points spent as she levels.
/// </summary>
public sealed partial class LevellingActivity : IActivity, ILevellingProgress, IActivitySteps
{
    private RoutineRunner? _runner;

    /// <summary>
    /// Runs this one's routines when they are not nested in another's: the one runner from dependency injection, which
    /// tells the panel what she does from the routines' marks (docs/architecture/supervisor.md 7.4). Left unset, one of
    /// its own with the reporter.
    /// </summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(_roles.Reporter); init => _runner = value; }

    private readonly LevellingRoles _roles;
    private readonly ILevellingAreaSelector _areas;
    private readonly AreaDifficultyMemory _memory;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    // An area that gives less than this part of what the best of the list gave is left for it.
    private const double WorthOfTheBest = 0.6;

    // The areas explored in this game: their monsters stay dead until a new game. (The map seed does not tell games
    // apart: a single-player character keeps its map from game to game.)
    private readonly HashSet<AreaId> _explored = [];

    /// <summary>A levelling that walks through <paramref name="roles"/> to the areas <paramref name="areas"/> picks.</summary>
    public LevellingActivity(LevellingRoles roles, ILevellingAreaSelector areas, AreaDifficultyMemory memory, ILogger<LevellingActivity>? logger = null, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(areas);
        ArgumentNullException.ThrowIfNull(memory);
        (_roles, _areas, _memory) = (roles, areas, memory);
        _time = time ?? TimeProvider.System;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>
    /// What is done before the next area once it can be: the quest rewards waiting (the <see cref="Quests.QuestCatalog"/>'s). A goal of
    /// her level alone has no other place for them, and one with the quests gets to them only when the levelling ends.
    /// </summary>
    // (Charsi's imbue waited for hours with the boots for it in the bag: the run was for level 75, 2026-12-14.)
    public Func<IReadOnlyList<IActivity>>? Errands { get; init; }

    /// <summary>Told why an errand is done in the middle of the levelling.</summary>
    public Diagnostics.IActivityReporter? Reporter { get; init; }

    /// <summary>Told after an errand of <see cref="Errands"/>: what is still waiting is told to the panel again.</summary>
    // (It showed Charsi's imbue as waiting for the rest of the levelling, the boots long imbued, 2026-12-14.)
    public Action? ErrandDone { get; init; }

    /// <summary>The level to reach.</summary>
    public int TargetLevel { get; set; }

    /// <inheritdoc/>
    public bool Levelling { get; private set; }

    /// <inheritdoc/>
    public AreaId? LevellingIn { get; private set; }

    /// <inheritdoc/>
    public string Title => $"Levelling to {TargetLevel}";

    /// <inheritdoc/>
    public string LogName => "Levelling";

    /// <inheritdoc/>
    public IReadOnlyList<MonsterId> RewardGivers => [];

    /// <inheritdoc/>
    public bool IsDone(ActivityContext context) => (_roles.Reader.ReadMainPlayer()?.Level ?? 0) >= TargetLevel;

    /// <summary>True once her level is <paramref name="level"/> or more (the ReachLevel goal's, stage 59).</summary>
    public bool Reached(int level) => (_roles.Reader.ReadMainPlayer()?.Level ?? 0) >= level;

    /// <inheritdoc/>
    public Readiness Readiness(ActivityContext context) => Activities.Readiness.Ready;

    /// <inheritdoc/>
    public int MinimumLevel(ActivityContext context) => 1;

    /// <inheritdoc/>
    public Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default) => Runner.RunAsync(Run(context), cancellationToken: cancellationToken);

    /// <summary>The levelling to <see cref="TargetLevel"/> (<see cref="RunAsync"/>) as a routine, for the goal to nest.</summary>
    /// <param name="context">The run's context.</param>
    public Routine Run(ActivityContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return cancellationToken =>
        {
            _context = context;
            return LevelUp(TargetLevel)(cancellationToken);
        };
    }

    /// <summary><see cref="LevelUpAsync"/> as a routine: the rounds nested, the flight out of it the levelling's.</summary>
    /// <param name="level">The level wanted.</param>
    public Routine LevelUp(int level) => cancellationToken =>
    {
        TargetLevel = level;
        // (Cleared only when the quest itself runs again: a flight out of the levelling passes here on its way to the
        // quest loop's catch, which must not count it.)
        Levelling = true;
        return Rounds(level)(cancellationToken);
    };

    /// <summary>An activity starts: a flight from now on is its own, not the levelling's.</summary>
    public void ActivityStarting() => Levelling = false;

    // Explores the act's levelling areas until the character reaches the level: the hardest one it is ready for that
    // this game has not been explored yet, else the next one up; points are spent as it levels.
    /// <summary>Levels until her level is <paramref name="level"/>.</summary>
    public Task LevelUpAsync(int level, CancellationToken cancellationToken = default) =>
        // (The panel's tree: each trip a task, its travel and exploring the steps under it.)
        Runner.RunAsync(LevelUp(level), cancellationToken: cancellationToken);

    /// <summary>
    /// The levelling until her level is <paramref name="level"/> as a routine (docs/architecture/supervisor.md, 7.4): a mark
    /// at the start of each round (the errands, the choice of an area, the trip there, the points spent), where it may be
    /// stopped cleanly.
    /// </summary>
    /// <param name="level">The level wanted.</param>
    public Routine Rounds(int level) => cancellationToken => RoundsAsync(level, cancellationToken);

    private async IAsyncEnumerable<RoutineMark> RoundsAsync(int level, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        IReadOnlyList<AreaId> told = [];
        while (_roles.Player.Player().Level < level)
        {
            // (The errands their own step: their clicks were told as "choosing where to level", 928 ms of it, 12:55:58.)
            yield return new RoutineMark("the errands before levelling");
            await DoErrandsAsync(cancellationToken).ConfigureAwait(false);
            if (_roles.EmptyTheBag is { } empty)
            {
                await foreach (var mark in empty(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
            }
            yield return new RoutineMark($"choosing where to level up to {level}");
            var characterLevel = _roles.Player.Player().Level;
            _memory.Recall(characterLevel, Now());
            // The areas whose monsters give the most experience for the level; when they are cleared, a new game
            // brings them back (quicker than clearing easier ones, which give next to nothing).
            var ready = Choose(characterLevel);
            if (!ready.SequenceEqual(told))
                Log(_logger, $"Level {characterLevel}: levelling to {level} in {string.Join(", ", ready)}.");
            told = ready;
            // (Baal's waves are never given up for an easier area: a death there is a try that levels her, as the quest's are,
            // and the Halls of Pain gave a third of what the waves do. 23:09, 15 December 2026, after a death on a pillar.)
            if (ready.Where(a => !_memory.IsTooHard(a, characterLevel) || (a == AreaId.ThroneOfDestruction && _roles.Waves is not null)).ToList() is { Count: > 0 } easier)
                ready = easier;
            else if (_areas.EasierThan(ready, characterLevel) is { Count: > 0 } elsewhere)
            {
                // Every one of the act's areas drove her out (Act 4's four, again and again at level 34, and she died in
                // the River of Flame): the waypoint areas of the acts behind with the next lower monster level.
                Log(_logger, $"Driven out of {string.Join(", ", ready)} while levelling: levelling in {string.Join(", ", elsewhere)} instead.");
                ready = elsewhere;
            }
            var fresh = ready.Where(a => !_explored.Contains(a) && !_roles.Retreat.IsAvoided(a)).ToList();
            if (fresh.Count == 0)
                fresh = ready.Where(a => !_explored.Contains(a)).ToList(); // only avoided ones left: better than new games
            fresh = WorthGoingTo(fresh, ready);
            if (fresh.Count == 0)
            {
                // The monsters of every levelling area are dead in this game: a new one brings them back. Left from where she
                // stands: it begins in town anyway. (The way to town first, its loading screen of 7 s with it, was 9 of the 70 s
                // of a round, 20 rounds in half an hour. 14 December 2026.)
                await foreach (var mark in Session.NewGames.Of(_roles.NewGames)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
                _explored.Clear();
                continue;
            }
            var area = Best(fresh);
            var drivenOut = new StrongBox<bool>();
            var trip = Routines.Under($"levelling to {level} in {area}", ct => TripAsync(area, level, drivenOut, ct));
            await foreach (var mark in trip(cancellationToken).ConfigureAwait(false))
                yield return mark;
            if (drivenOut.Value)
                continue;

            if (_roles.Player.Player().Level < level)
                _explored.Add(area);
            await _roles.Points.SpendPointsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        LevellingIn = null; // levelled: no area to blame any more
    }

    // One trip of a round, as marks between its parts (the way there, the clearing, a lair's boss: docs/architecture/
    // supervisor.md 7.4): to the area and through it, its experience counted. drivenOut is set when a danger drove her out
    // (out by portal, and the area is done for this game).
    private async IAsyncEnumerable<RoutineMark> TripAsync(AreaId area, int level, StrongBox<bool> drivenOut,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        LevellingIn = area;
        // (What an area is worth: the experience it gave for the time, its flights and the way there included.)
        var (before, started) = (_roles.Reader.ReadMainPlayer(), Now());
        _memory.TripBegins(area, started);
        try
        {
            yield return new RoutineMark($"on the way to level in {area}");
            await foreach (var mark in OrDrivenOut(area, drivenOut, area == AreaId.Tristram
                    ? Routines.Do("", ct => _roles.Quests.EnterTristramAsync(cancellationToken: ct)) // through the Cairn Stones' portal, not on foot
                    // (Not fighting on the way to Baal's waves: only they are worth the time there.)
                    : Journeys.To(_roles.Traveler, area, fight: area != AreaId.ThroneOfDestruction || _roles.Waves is null))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            if (drivenOut.Value)
                yield break;
            // (For the monsters in it: they are fought, not hopped past.)
            if (_roles.Field is { } field)
                field.Clearing = true;
            // (Not on Baal's waves: a wave is all its monsters, and the next comes only once they are dead. Its ordinary
            // ones passed by as too low, she stood 4.4 s among wave 5's minions with no input, full life and mana, and
            // drank four rejuvenation potions in 3 s when they struck: run2871, 06:59:57, 16 December 2026.)
            var onWaves = area == AreaId.ThroneOfDestruction && _roles.Waves is not null;
            using var why = onWaves ? null : OnlyThoseWorthIt(area);
            var gone = why is null ? null : PacksGone(area);
            yield return new RoutineMark($"levelling in {area}");
            await foreach (var mark in OrDrivenOut(area, drivenOut, onWaves && _roles.Waves is { } waves
                    ? Routines.Do("", ct => waves.LevelOnWavesAsync(() => _roles.Player.Player().Level >= level, ct))
                    : Explorations.Of(_roles.Explorer, until: () => _roles.Player.Player().Level >= level || gone?.Invoke() == true))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            if (drivenOut.Value)
                yield break;
            // (In a boss's lair her boss too, the level reached or not: the Countess's runes. The user, 16 December 2026.)
            if (!onWaves && _roles.LairBosses.FirstOrDefault(b => b.Lair == area) is { } lairBoss)
            {
                yield return new RoutineMark($"{lairBoss.Name} in {area}");
                await foreach (var mark in OrDrivenOut(area, drivenOut, ct => KillLairBoss(lairBoss, ct))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
            }
        }
        finally
        {
            if (_roles.Field is { } field)
                (field.Clearing, field.OnlyWorth, field.LeavesPlainChests) = (false, null, false);
            var after = _roles.Reader.ReadMainPlayer();
            var (experience, share) = GainOf(before, after);
            _memory.TripEnds(experience, share, Now());
            if (Gained(before, after) is { } gained)
                Log(_logger, $"Levelled in {area} for {(Now() - started).TotalMinutes:F1} min: {gained}{(_memory.RateOf(area) is { } rate ? $"; {rate:#,0} a minute over its trips" : "")}.");
        }
    }

    // A part of a trip, nested; when a danger drove her out of the area (drivenOut set): out by portal, the retreat nested,
    // and the area is done for this game.
    private Routine OrDrivenOut(AreaId area, StrongBox<bool> drivenOut, Routine part) => ct => OrDrivenOutCore(area, drivenOut, part, ct);

    private async IAsyncEnumerable<RoutineMark> OrDrivenOutCore(AreaId area, StrongBox<bool> drivenOut, Routine part,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var danger = new StrongBox<TooDangerousException?>();
        await foreach (var mark in part.Catching<TooDangerousException>(danger)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (danger.Value is not { } driven)
            yield break;
        await foreach (var mark in _roles.Retreat.ToTown(driven.Message)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        _roles.Portals.Forget(); // its portal leads back to the danger
        _explored.Add(area);
        drivenOut.Value = true;
    }

    // A lair's boss found (the level explored until she is seen), fought, and her drop picked up.
    private async IAsyncEnumerable<RoutineMark> KillLairBoss(Farming.BossRunPreset boss, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (_roles.Bosses is not { } fight)
            yield break;
        var why = $"{boss.Name} lives here: killed too, for her drop";
        Log(_logger, $"Levelling in {boss.Lair}: {why}.");
        using var told = _roles.Reporter?.Because(why);
        await foreach (var mark in Explorations.Of(_roles.Explorer, () => _roles.Reader.ReadMonsters().Any(boss.IsBoss))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (!_roles.Reader.ReadMonsters().Any(boss.IsBoss))
        {
            Log(_logger, $"{boss.Name} not found in {boss.Lair}: dead already in this game, or out of sight.");
            yield break;
        }

        var killed = new StrongBox<bool>();
        await foreach (var mark in BossFights.Of(fight, boss.IsBoss, boss.Name, killed)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (killed.Value && _roles.Loot is { } loot)
        {
            yield return new RoutineMark($"picking up what {boss.Name} dropped");
            await loot.PickUpNearbyAsync(30, cancellationToken).ConfigureAwait(false);
        }
    }

    // Where every ordinary monster is too low to give her experience they are passed by, unless they are a danger to her or in
    // her way: the champions, the uniques with their minions and the bosses stand two and three levels higher and give three and
    // five times as much. (Maxroll's "Experience" page; the user, 14 December 2026: "If the monsters in the safe region chosen
    // are not high enough level, it should skip them and only aim for the champions or bosses that give additional XP.")
    private IDisposable? OnlyThoseWorthIt(AreaId area)
    {
        if (_roles is not { Field: { } field, Engagement: { } engagement, TooLow: { } tooLow } || tooLow(area, _roles.Player.Player().Level) is not { Count: > 0 } kinds)
            return null;
        (field.OnlyWorth, field.LeavesPlainChests) = (engagement.WorthExperience(_roles.Player.Player), true);
        var names = kinds.Select(k => k.ToString().TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9')).Distinct().ToList();
        var why = $"skipping the {(names.Count <= 2 ? string.Join(" and the ", names) : $"{names[0]}, the {names[1]} and the others")} of {area}: too low to give experience; after the champions, uniques and bosses";
        Log(_logger, $"Levelling: {why}.");
        return _roles.Reporter?.Because(why);
    }

    // Nearly all the experience of such an area is its packs' with a leader (one of them 19,211 in the Durance of Hate at level
    // 66, an ordinary monster 454): once as many are dead as a game puts there at the most, a new game brings more than the
    // rooms left do. (2 of the 3.5 minutes of a trip came after the last one, run 2709, 18:41:17 on 14 December 2026.)
    private Func<bool>? PacksGone(AreaId area)
    {
        if (_roles.MostLeaderPacks?.Invoke(area) is not { } most || most <= 0)
            return null;
        var (found, told) = (new LeaderPacksFound(), false);
        return () =>
        {
            found.See(_roles.Reader.ReadMonsters());
            if (found.Count < most || !found.AllDead)
                return false;
            if (!told)
                Log(_logger, $"All {found.Count} packs of {area} with a champion or a unique are dead, as many as there ever are: on to the next.");
            return told = true;
        };
    }

    // (Each once at a time: one that could not be done is done, for this run, by its own count.)
    private async Task DoErrandsAsync(CancellationToken cancellationToken)
    {
        foreach (var errand in Errands?.Invoke() ?? [])
        {
            if (errand.IsDone(_context) || !errand.Readiness(_context).IsReady)
                continue;
            LevellingIn = null;
            Log(_logger, $"Before the next area: {errand.Title}.");
            using (Reporter?.Because("a quest's reward can be used now: before going on levelling"))
                await errand.RunAsync(_context, cancellationToken).ConfigureAwait(false);
            ErrandDone?.Invoke();
        }
    }

    private DateTime Now() => _time.GetUtcNow().UtcDateTime;

    // The areas left to explore without those known to give much less than the best of the list does (none left: a new game
    // brings the best one's monsters back). One she keeps away from sets no measure: no new game would lead to it.
    private List<AreaId> WorthGoingTo(List<AreaId> fresh, IReadOnlyList<AreaId> ready)
    {
        if (ready.Where(a => !_roles.Retreat.IsAvoided(a)).Select(a => _memory.RateOf(a)).Max() is not { } best || best <= 0)
            return fresh;
        var worth = fresh.Where(a => _memory.RateOf(a) is not { } rate || rate >= best * WorthOfTheBest).ToList();
        foreach (var poor in fresh.Except(worth))
            Log(_logger, $"Not levelling in {poor}: {_memory.RateOf(poor):#,0} experience a minute, the best of the list {best:#,0}.");
        return worth;
    }

    // The hardest of those not known yet, else the one that gave the most.
    private AreaId Best(List<AreaId> fresh) =>
        fresh.Any(a => _memory.RateOf(a) is null) ? fresh.Last(a => _memory.RateOf(a) is null) : fresh.MaxBy(a => _memory.RateOf(a));

    // The experience between two reads of her, and the part of her level it is (0 when they do not show it).
    internal static (double Experience, double LevelShare) GainOf(MainPlayer? before, MainPlayer? after)
    {
        static uint? Of(MainPlayer? her, StatId stat) => her?.GetStat(stat) is { } value ? unchecked((uint)value) : null;
        if (Of(before, StatId.Experience) is not { } was || Of(after, StatId.Experience) is not { } now)
            return (0, 0);
        var gained = (double)now - was;
        return (gained, Of(after, StatId.LastExp) is { } from && Of(after, StatId.NextExp) is { } to && to > from ? gained / (to - from) : 0);
    }

    /// <summary>
    /// The experience between two reads of her, and how much of her level that is, as a line of the log; null when one of
    /// them shows no experience. (The stats hold where the level began and where the next one does.)
    /// </summary>
    public static string? Gained(MainPlayer? before, MainPlayer? after)
    {
        static uint? Of(MainPlayer? her, StatId stat) => her?.GetStat(stat) is { } value ? unchecked((uint)value) : null;
        if (Of(before, StatId.Experience) is not { } was || Of(after, StatId.Experience) is not { } now)
            return null;
        var line = $"{(long)now - was:+#,0;-#,0;0} experience";
        return Of(after, StatId.LastExp) is { } from && Of(after, StatId.NextExp) is { } to && to > from && now >= from
            ? $"{line} ({((long)now - was) * 100.0 / (to - from):F1}% of a level), {(now - from) * 100.0 / (to - from):F0}% of the way to {after!.Level + 1}"
            : line;
    }

    private IReadOnlyList<AreaId> Choose(int characterLevel) => _areas.Choose(_context, characterLevel);

    // The context of the last run; before one (the goal runner's LevelUpAsync through the preparation), one of the levelling's own.
    private ActivityContext _context = new(new Diagnostics.ActivityReporter());

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
