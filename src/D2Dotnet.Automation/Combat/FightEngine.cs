using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 35 of the architecture's migration: the SampleBot's Bot.Fight (Bot.Fight.cs), moved verbatim with its comments: its
// opening (the step, the reason, the picture of a notable one), the checks each tick that end the fight (no time left,
// no attack, the target killed or lost), the survival check and the mercenary's kind at each tick, and its closing (the
// give-up noted, the closing line). Each rule of the loop's body is an IFightTactic, run in Order: the first that handles
// the tick ends it (the old continue), one that ends the fight gives its outcome (the old break). The loop's locals are
// the FightSession's, the time the clock's (the system's in the bot, so the same as DateTime.UtcNow). The bot's Fight
// forwarded here until stage 69.
// Stage 62: TickAsync and FightAsync, each tactic, the survival check and the mercenary's kind awaited in the same order,
// a token passed down; nothing else changed.
// Stage 69 (step 10): the ILegacyFight seam retired; what it forwarded to is given instead: the pictures (the ProofTrail's
// Proof and the IScreenshots' Screenshot: Bot.Proof and Bot.Screenshot), the survival check (IFieldUpkeep: Bot.Upkeep's,
// through Lazy), the mercenary's kind (IMercenaryKindCheck: the MercenaryService's, through Lazy) and the skill used last
// (the attack's Selected: Bot.Combat.Selected); the same calls in the same order.

/// <summary>Fights one monster: its tactics, in order, each tick, until it dies, leaves, or the time is up.</summary>
public sealed class FightEngine : IMonsterFightSteps
{
    private RoutineRunner? _runner;

    /// <summary>
    /// Runs this one's routines when they are not nested in another's: the one runner from dependency injection, which
    /// tells the panel what she does from the routines' marks (.claude/rules/flow-and-interrupts.md). Left unset, one of
    /// its own with the reporter.
    /// </summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(_reporter); init => _runner = value; }

    private readonly GameReader _reader;
    private readonly GameDatabase _data;
    private readonly MonsterQueries _monsters;
    private readonly TargetBlacklist _blacklist;
    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly ProofTrail _proof;
    private readonly IScreenshots _screenshots;
    private readonly Lazy<IFieldUpkeep> _upkeep;
    private readonly Lazy<IMercenaryKindCheck> _mercenary;
    private readonly IAttackStrategy _attack;
    private readonly IActivityReporter _reporter;
    private readonly IGameClock _clock;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly FightLeave? _leave;

    /// <summary>A fight run by <paramref name="tactics"/>, in their order.</summary>
    /// <param name="reader">The target's reads, and its corpse.</param>
    /// <param name="data">The super uniques' codes, for the log.</param>
    /// <param name="monsters">The summoners (a notable fight).</param>
    /// <param name="blacklist">The monsters given up on, and the kinds left alone in an area.</param>
    /// <param name="player">Her, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="grid">The walkable grid of the level she stands in.</param>
    /// <param name="proof">The pictures of a notable fight in the trail.</param>
    /// <param name="screenshots">The picture of a fight given up.</param>
    /// <param name="upkeep">The survival check at each tick (taken late: its trips to town fight their way there).</param>
    /// <param name="mercenary">The mercenary's kind, checked at each tick (taken late).</param>
    /// <param name="attack">The class's attack: the skill it chose last, for the closing line.</param>
    /// <param name="reporter">The step and the reason on the panel.</param>
    /// <param name="clock">The fight's times.</param>
    /// <param name="tactics">The rules of the loop, run lowest <see cref="IFightTactic.Order"/> first.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="leave">When a fight on the way is left unfinished (null: never).</param>
    public FightEngine(GameReader reader, GameDatabase data, MonsterQueries monsters, TargetBlacklist blacklist, HeartbeatPlayer player, IPlayerGrid grid,
        ProofTrail proof, IScreenshots screenshots, Lazy<IFieldUpkeep> upkeep, Lazy<IMercenaryKindCheck> mercenary, IAttackStrategy attack,
        IActivityReporter reporter, IGameClock clock, IEnumerable<IFightTactic> tactics, ILogger? logger = null, FightLeave? leave = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(blacklist);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(screenshots);
        ArgumentNullException.ThrowIfNull(upkeep);
        ArgumentNullException.ThrowIfNull(mercenary);
        ArgumentNullException.ThrowIfNull(attack);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(tactics);
        (_reader, _data, _monsters, _blacklist, _player, _grid, _proof, _screenshots, _upkeep, _mercenary, _attack, _reporter, _clock, _time) =
            (reader, data, monsters, blacklist, player, grid, proof, screenshots, upkeep, mercenary, attack, reporter, clock, clock.Time);
        // (A stable sort: two of the same order keep the order they were given in.)
        Tactics = tactics.OrderBy(t => t.Order).ToList();
        _logger = logger ?? NullLogger.Instance;
        _leave = leave;
    }

    // A tick's thinking (the tactics that passed) over which it is logged: a diagnostic's threshold, not a timing of the game.
    private const long SlowThinking = 150;

    /// <summary>The tactics, in the order they are asked.</summary>
    public IReadOnlyList<IFightTactic> Tactics { get; }

    private void Log(string line) => CombatLog.Line(_logger, line);

    private DateTime Now() => _time.GetUtcNow().UtcDateTime;


    /// <summary>
    /// Asks the tactics in order, until one handles the tick or ends the fight; the one that did and what it made of
    /// the tick (none, and <see cref="TacticResult.Pass"/>, when all passed).
    /// </summary>
    public async Task<(IFightTactic? By, TacticResult Result)> TickAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var ticked = new StrongBox<(IFightTactic? By, TacticResult Result)>((null, TacticResult.Pass));
        await Runner.RunAsync(Tick(context, ticked), cancellationToken: cancellationToken).ConfigureAwait(false);
        return ticked.Value;
    }

    /// <summary>
    /// <see cref="TickAsync"/> as a routine: each tactic tried in turn (a tactic of steps nested, its steps the fight's), until
    /// one does not pass; which one, and what it came to, put in <paramref name="ticked"/>.
    /// </summary>
    /// <param name="context">The fight's moment.</param>
    /// <param name="ticked">Where the tactic that acted and its result go.</param>
    public Routine Tick(FightContext context, StrongBox<(IFightTactic? By, TacticResult Result)> ticked) =>
        Routines.Do("", cancellationToken => TickCore(context, ticked, cancellationToken));

    private async Task TickCore(FightContext context, StrongBox<(IFightTactic? By, TacticResult Result)> ticked,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(ticked);
        // (The time the tactics that passed took: they act on nothing, so it is all thinking. A tick's over 150 ms is logged with
        // each one's share: idles of 1 to 3 s in fights named no wait, run3536 13:04:49, "fighting Hephasto (1194 ms)".)
        var passed = new List<(string Tactic, long Ms)>();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            foreach (var tactic in Tactics)
            {
                watch.Restart();
                var result = new StrongBox<TacticResult>(TacticResult.Pass);
                if (tactic is IFightTacticSteps)
                {
                    await Runner.Scope.PullAsync(TacticTries.Tried(tactic, context, result), cancellationToken).ConfigureAwait(false);
                }
                else
                    result.Value = await tactic.TryAsync(context, cancellationToken).ConfigureAwait(false);

                if (result.Value.Verdict != TacticVerdict.Pass)
                {
                    ticked.Value = (tactic, result.Value);
                    return;
                }

                passed.Add((tactic.GetType().Name, watch.ElapsedMilliseconds));
            }

            ticked.Value = (null, TacticResult.Pass);
        }
        finally
        {
            if (passed.Sum(p => p.Ms) is var thinking and > SlowThinking)
                Log($"Slow tick: the tactics that passed took {thinking} ms: {string.Join(", ", passed.Where(p => p.Ms >= 10).OrderByDescending(p => p.Ms).Select(p => $"{p.Tactic} {p.Ms} ms"))}.");
        }
    }

    /// <summary>The game's names of the monsters, for the panel's "fighting the Flayer"; null: their ids.</summary>
    public Localization? Names { get; init; }

    /// <summary>How far she casts at the target with the skill she would use (each tick's <see cref="FightContext.Reach"/>); null: <see cref="RangedPositioning.CastRange"/>.</summary>
    public CastReach? Reach { get; init; }

    /// <summary>Attacks one monster with the class's combat until it dies, leaves, or <paramref name="seconds"/> pass.</summary>
    public Task FightAsync(UnitId id, int seconds = 12, CancellationToken cancellationToken = default) =>
        Runner.RunAsync(Fight(id, seconds), cancellationToken: cancellationToken);

    /// <summary>
    /// <see cref="FightAsync"/> as a routine (.claude/rules/flow-and-interrupts.md): the task "fighting the Flayer", a mark
    /// before each round; what is noted before and after the rounds (the pictures, the log line, a give-up) as before.
    /// </summary>
    /// <param name="id">The monster.</param>
    /// <param name="seconds">The longest the fight lasts.</param>
    public Routine Fight(UnitId id, int seconds = 12) => Routines.Do("", cancellationToken => FightCore(id, seconds, cancellationToken));

    private async Task FightCore(UnitId id, int seconds, CancellationToken cancellationToken)
    {
        using var spent = new SpentTime(_clock.Time, "fighting");
        var started = Now();
        var startMana = _player.Player().GetStat(StatId.Mana) ?? 0;
        int? startLife = _reader.ReadMonsters().FirstOrDefault(m => m.Id == id)?.LifePercent;
        var first = _reader.ReadMonsters().FirstOrDefault(m => m.Id == id);
        var name = first?.Class.ToString() ?? "?";
        // Bosses, uniques, champions and summoners are pictured: the start, every 5 seconds, and the end.
        var session = new FightSession(id, first, name, started, started.AddSeconds(seconds))
        {
            Notable = first is not null && (first.Type is not (MonsterType.Normal or MonsterType.Minion) || _monsters.IsSummoner(first)),
        };
        using var reason = _reporter.Because(first is null ? "an enemy near"
            : $"{(first.Type is MonsterType.SuperUnique ? "a boss" : first.Type is MonsterType.Unique or MonsterType.Champion ? $"a {first.Type.ToString().ToLowerInvariant()}" : "an enemy")} "
              + $"{first.Position.DistanceTo(_player.Player().Position):F0} away{(first.Position.DistanceTo(_player.Player().Position) <= 12 ? ", in reach of her" : ", in the way")}");
        if (session.Notable)
        {
            _proof.Proof($"fighting {name}", log: true);
            Log($"{name} {id.Value} is {first!.Type}{(first.SuperUniqueId is { } su ? $" {su} ({_data.SuperUniques.Find(su)?.Code})" : "")}, mods [{string.Join(", ", first.Mods)}].");
        }
        var nextPicture = Now().AddSeconds(5);
        session.LastAttackAt = Now();
        var loopStarts = (Now() - started).TotalMilliseconds; // after the picture of a notable one
        var outcome = new StrongBox<string>("gave up");
        // (A routine, the task "fighting the Flayer" of the panel's tree: .claude/rules/flow-and-interrupts.md, every action a routine.)
        var called = first is not null && Names?[first.Class] is { Length: > 0 } shown ? shown : name;
        await Runner.Scope.PullAsync(Routines.Under($"fighting {(first?.Type is MonsterType.Normal or MonsterType.Minion ? "the " : "")}{called}",
                           Routines.Do("", ct => RoundsAsync(id, first, name, session, nextPicture, outcome, ct))), cancellationToken).ConfigureAwait(false);

        var endLife = _reader.ReadMonsters().FirstOrDefault(m => m.Id == id)?.LifePercent ?? 0;
        if (outcome.Value is "gave up" or "no shot")
        {
            // (Stage 34: the monsters given up on are the library's TargetBlacklist.)
            // (One that raises the others, not shot at: a few seconds only, she may reach it from the next place.)
            var unreached = session.Attacks == 0 && first is not null && _monsters.IsSummoner(first);
            _blacklist.GiveUp(id, unreached ? TimeSpan.FromSeconds(5) : TimeSpan.FromMinutes(1));
            _screenshots.Screenshot($"gave up on {name}");
            // (Only after shots that did nothing: no shot at all, a wall between, says nothing of what hurts it. Run 2793: Oblivion
            // Knights and Storm Casters left alone in the Chaos Sanctuary after three times "round the wall", and the clearing
            // before each seal fought none of them.)
            if (first is not null && !unreached && session.Attacks > 0 && endLife >= (startLife ?? 100))
            {
                var key = (_player.Player().Area, first.Class);
                if (_blacklist.NoteUnhurt(key.Area, key.Class) == 3)
                    Log($"{name}: given up on unhurt three times in {key.Item1}: left alone here until one is killed.");
            }
        }
        // (One of the kind killed: it can be hit here after all.)
        if (outcome.Value == "killed" && first is not null)
        {
            _blacklist.NoteKilled(_player.Player().Area, first.Class);
        }
        if (session.Notable)
            _proof.Proof($"{name} {outcome.Value}", log: true);
        Log($"{name} {id.Value}: {outcome.Value} after {(Now() - started).TotalSeconds:F1} s, {session.Attacks} attacks"
            + (session.FirstCast is { } firstMs ? $" (the first {firstMs:F0} ms in, the loop {loopStarts:F0})" : "")
            + (_attack.Selected is { } used ? $" with {used}" : "") + ", " +
            $"mana {startMana} -> {_player.Player().GetStat(StatId.Mana)}, its life {startLife}% -> {(outcome.Value == "killed" ? 0 : endLife)}%."
            // (The modes of one that hides under the water, to tell when it does.)
            + (first is { CanSubmerge: true } ? $" Modes seen: {string.Join(", ", session.ModesSeen)}." : ""));
    }


    // The rounds of a fight, a mark before each (see FightAsync); outcome says how it ended.
    private async Task RoundsAsync(UnitId id, Monster? first, string name, FightSession session, DateTime nextPicture,
        StrongBox<string> outcome, CancellationToken cancellationToken)
    {
            while (true)
            {
                if (session.Notable && Now() >= nextPicture)
                {
                    _proof.Proof($"fighting {name}", log: false);
                    nextPicture = Now().AddSeconds(5);
                }

                if (_leave?.Now == true)
                {
                    outcome.Value = "left, with the mana to hop on";
                    return;
                }

                if (Now() >= session.Deadline)
                {
                    outcome.Value = "gave up";
                    return;
                }

                // No attack 4 s in, or none for 4 s later on (no shot: a door that will not open, a wall between, a locust
                // swarm over a wall): given up for now, not stood at for the whole fight (30 s behind a tomb door; 14 s
                // moving in place at a young rock worm after one cast). A boss is kited longer between casts.
                if (session.Attacks != session.AttacksSeen)
                    (session.AttacksSeen, session.LastAttackAt) = (session.Attacks, Now());
                if (session.Attacks == 0 ? Now() - session.Started > TimeSpan.FromSeconds(4)
                        : !session.Notable && Now() - session.LastAttackAt > TimeSpan.FromSeconds(4))
                {
                    outcome.Value = "no shot";
                    return;
                }

                var player = _player.Player();
                await _upkeep.Value.DrinkIfNeededAsync(player, cancellationToken).ConfigureAwait(false);
                // (Read again: the upkeep steps her out of fire, and the round's casts and moves go from where she is.)
                player = _player.Player();
                if (first is { CanSubmerge: true }
                    && _reader.ReadMonsters().FirstOrDefault(m => m.Id == id) is { } now && (session.ModesSeen.Count == 0 || now.Mode != session.ModesSeen[^1]))
                    session.ModesSeen.Add(now.Mode);
                if (_reader.ReadMonsters().FirstOrDefault(m => m.Id == id) is not { IsEnemy: true } monster)
                {
                    outcome.Value = _reader.ReadCorpses().Any(m => m.Id == id) ? "killed" : "lost";
                    return;
                }

                _mercenary.Value.CheckMercenaryKind();
                // (A mark a round: the fight is stopped between two rounds, never inside a cast.)
                await Runner.Scope.MarkAsync("", cancellationToken).ConfigureAwait(false);
                var ticked = new StrongBox<(IFightTactic? By, TacticResult Result)>((null, TacticResult.Pass));
                await Runner.Scope.PullAsync(Tick(new FightContext(session, player, monster, _grid.GridHere) { Reach = Reach?.For(player, monster) ?? RangedPositioning.CastRange }, ticked), cancellationToken).ConfigureAwait(false);
                var result = ticked.Value.Result;
                if (result.Verdict == TacticVerdict.End)
                {
                    outcome.Value = result.Outcome ?? "gave up";
                    return;
                }
            }
    }
}
