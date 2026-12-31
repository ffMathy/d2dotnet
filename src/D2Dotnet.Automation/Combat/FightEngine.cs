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
public sealed class FightEngine : IMonsterFight
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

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
    /// <param name="player">Them, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="grid">The walkable grid of the level the character stands in.</param>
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
        // (The time the tactics that passed took: they act on nothing, so it is all thinking. A tick's over 150 ms is logged with
        // each one's share: idles of 1 to 3 s in fights named no wait, run3536 13:04:49, "fighting Hephasto (1194 ms)".)
        var passed = new List<(string Tactic, long Ms)>();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            foreach (var tactic in Tactics)
            {
                watch.Restart();
                // (Its steps the fight's: what it does shows under the fight, which can be ended between them.)
                var result = await tactic.TryAsync(context, cancellationToken).ConfigureAwait(false);
                if (result.Verdict != TacticVerdict.Pass)
                    return (tactic, result);

                // (The tactic itself, not its wrapper: "ForCombatKinds 70 ms, ForCombatKinds 44 ms" named none, run3592 23:25:04.)
                passed.Add((NameOf(tactic), watch.ElapsedMilliseconds));
            }

            return (null, TacticResult.Pass);
        }
        finally
        {
            if (passed.Sum(p => p.Ms) is var thinking and > SlowThinking)
                Log($"Slow tick: the tactics that passed took {thinking} ms: {string.Join(", ", passed.Where(p => p.Ms >= 10).OrderByDescending(p => p.Ms).Select(p => $"{p.Tactic} {p.Ms} ms"))}.");
        }
    }

    private static string NameOf(IFightTactic tactic) => (tactic is ForCombatKinds kinds ? kinds.Inner : tactic).GetType().Name;

    /// <summary>The game's names of the monsters, for the panel's "fighting the Flayer"; null: their ids.</summary>
    public Localization? Names { get; init; }

    /// <summary>How far the character casts at the target with the skill the character would use (each tick's <see cref="FightContext.Reach"/>); null: <see cref="RangedPositioning.CastRange"/>.</summary>
    public CastReach? Reach { get; init; }

    /// <summary>What picks the next monster: one it passes over for now is not fought meanwhile (null: not asked).</summary>
    public SummonersFirstSelector? Selector { get; init; }

    /// <summary>Attacks one monster with the class's combat until it dies, leaves, or <paramref name="seconds"/> pass.</summary>
    // (The task "fighting the Flayer" of the panel's tree, a mark before each round: .claude/rules/flow-and-interrupts.md.)
    public async Task FightAsync(UnitId id, int seconds = 12, CancellationToken cancellationToken = default) =>
        // (A run of its own: the step shown before the fight comes back after it.)
        await Steps.RunAsync(ct => FightCoreAsync(id, seconds, ct), cancellationToken: cancellationToken).ConfigureAwait(false);

    // The time a fight is given past its deadline when the target's life, at the pace it has fallen, would be gone by then: at
    // least this, and up to half the fight so far, as a fight two thirds done is finished, not left. (A Specter taken from 100%
    // to 25% in 13 s by a Barbarian whose mana it drained, given up 4.3 s from dead, three times in five minutes, run3683
    // 00:11:49 to 00:18:31.)
    private static readonly TimeSpan MostMoreToFinish = TimeSpan.FromSeconds(4);

    // How long at a time one that heals fast is fought on, WornDown each time.
    private static readonly TimeSpan WornDownWithin = TimeSpan.FromSeconds(6);

    // (With the fight it is an aside of, when it is one; its outcome.)
    private async Task<string> FightCoreAsync(UnitId id, int seconds, CancellationToken cancellationToken, FightSession? asideOf = null)
    {
        using var spent = new SpentTime(_clock.Time, "fighting");
        var started = Now();
        var startMana = _player.Player().GetStat(StatId.Mana) ?? 0;
        int? startLife = _reader.ReadMonsters().FirstOrDefault(m => m.Id == id)?.LifePercent;
        var first = _reader.ReadMonsters().FirstOrDefault(m => m.Id == id);
        // (A super unique by their own name: the Countess stood on the panel and in the log as a Dark Stalker, run4123 23:47:39, 25 December 2026.)
        // (The game's name, not the table's key for it: Hephasto the Armorer is "The Feature Creep" there, Shenk "Siege Boss"; run4389 23:11:56, 28 December 2026.)
        var own = first?.SuperUniqueId is { } superUnique && _data.SuperUniques.Find(superUnique)?.Code is { Length: > 0 } code
            ? _data.Localization.GetSuperUniqueName(superUnique) is { Length: > 0 } known ? known : code : null;
        var name = own ?? first?.Class.ToString() ?? "?";
        var called = own is null && first is not null && Names?[first.Class] is { Length: > 0 } shown ? shown : name;
        // Bosses, uniques, champions and summoners are pictured: the start, every 5 seconds, and the end.
        var session = new FightSession(id, first, name, started, started.AddSeconds(seconds))
        {
            Notable = first is not null && (first.Type is not (MonsterType.Normal or MonsterType.Minion) || _monsters.IsSummoner(first)),
            StartLife = startLife, Shown = called,
            HasToFall = first is not null && (first.SuperUniqueId is not null || _data.Monsters.Find(first.Class) is { IsBoss: true }),
            KillFirstOf = first is null ? null : () => _monsters.KillFirstRank(first),
            Aside = asideOf is not null, AsideFromABoss = asideOf?.OfABoss == true, OfABoss = first?.Type is MonsterType.Unique or MonsterType.SuperUnique,
        };
        using var reason = _reporter.Because(first is null ? "an enemy near"
            : $"{(first.Type is MonsterType.SuperUnique ? "a boss" : first.Type is MonsterType.Unique or MonsterType.Champion ? $"a {first.Type.ToString().ToLowerInvariant()}" : "an enemy")} "
              + $"{first.Position.DistanceTo(_player.Player().Position):F0} away{(first.Position.DistanceTo(_player.Player().Position) <= 12 ? ", in reach of them" : ", in the way")}");
        if (session.Notable)
        {
            _proof.Proof($"fighting {name}", log: true);
            Log($"{name} {id.Value} is {first!.Type}{(first.SuperUniqueId is { } su ? $" {su} ({_data.SuperUniques.Find(su)?.Code})" : "")}, mods [{string.Join(", ", first.Mods)}].");
        }
        var nextPicture = Now().AddSeconds(5);
        session.LastAttackAt = Now();
        var loopStarts = (Now() - started).TotalMilliseconds; // after the picture of a notable one
        string outcome;
        using (Steps.Task($"fighting {(first?.Type is MonsterType.Normal or MonsterType.Minion ? "the " : "")}{called}"))
        {
            var ended = false;
            try
            {
                outcome = await RoundsAsync(id, first, name, session, nextPicture, cancellationToken, asideOf is not null).ConfigureAwait(false);
                ended = true;
            }
            // (Said on the way out: a fight fled from, or left with the game, ended with no word of what it had come to.
            // Mephisto's first try, run3868 19:24:50-19:25:03: neither their life nor the casts were known.)
            finally
            {
                // (Thresh Socket, immune to lightning, by the way into the Crystalline Passage: fought for 13, 11 and 23 s, home at 50 to 57 % life each time and past it again by the
                // waypoint, 89 % of its life left after 45 attacks; run4520 15:17:21-15:21:18, 30 December 2026.)
                if (!ended && session.Attacks >= FairTry && startLife - _reader.ReadMonsters().FirstOrDefault(m => m.Id == id)?.LifePercent <= NextToNothing)
                    _blacklist.NoteInVain(id);
                if (!ended && session.Notable)
                    Log($"{name} {id.Value}: broken off after {(Now() - started).TotalSeconds:F1} s, {session.Attacks} attacks, "
                        + $"its life {startLife}% -> {_reader.ReadMonsters().FirstOrDefault(m => m.Id == id)?.LifePercent}%. Spent: {session.SpentSaid}.");
            }
        }

        var endLife = _reader.ReadMonsters().FirstOrDefault(m => m.Id == id)?.LifePercent ?? 0;
        // (Out of time, but the monster well on its way down: not given up on, the next round takes it up again. Baal Subject 5, down from
        // 92 % to 46 % in their 30 s, was left alone for a minute, stood at the character once the others were dead and struck them
        // out of the game, not a spear cast at it at full mana; run3936 17:47:55-17:48:36, 23 December 2026.)
        var wornDown = outcome == "gave up" && Now() >= session.Deadline && startLife - endLife >= WornDown && !session.GoesNowhere(endLife, Now());
        if (outcome is "gave up" or "no shot" && !wornDown)
        {
            // (Stage 34: the monsters given up on are the library's TargetBlacklist.)
            // (One that raises the others, not shot at: a few seconds only, the character may reach it from the next place.)
            var unreached = session.Attacks == 0 && first is not null && _monsters.IsSummoner(first);
            var time = unreached ? TimeSpan.FromSeconds(5) : TimeSpan.FromMinutes(1);
            // (No shot is a matter of where both stand: one that then comes up to the character is fought.)
            if (outcome == "no shot")
                _blacklist.GiveUpWithoutShot(id, time);
            else
                _blacklist.GiveUp(id, time);
            _screenshots.ScreenshotLater($"gave up on {name}");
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
        // (Only a matter of the spot: another meanwhile, and this one again a step or two later. Nine monsters at arm's length were left alone for
        // a minute each, at full mana, by a wall that ended the hammers; run4122 23:17:42-23:26:48, 25 December 2026.)
        else if (outcome == NotFromHere)
        {
            _blacklist.GiveUp(id, AnotherMeanwhile);
        }

        // (One of the kind killed: it can be hit here after all.)
        if (outcome == "killed")
            _monsters.Sightings?.Killed(id, Now());
        if (outcome == "killed" && first is not null)
        {
            _blacklist.NoteKilled(_player.Player().Area, first);
        }
        if (session.Notable)
            _proof.Proof($"{name} {outcome}", log: true);
        Log($"{name} {id.Value}: {outcome} after {(Now() - started).TotalSeconds:F1} s, {session.Attacks} attacks"
            + (session.FirstCast is { } firstMs ? $" (the first {firstMs:F0} ms in, the loop {loopStarts:F0})" : "")
            + (_attack.Selected is { } used ? $" with {used}" : "") + ", " +
            $"mana {startMana} -> {_player.Player().GetStat(StatId.Mana)}, its life {startLife}% -> {(outcome == "killed" ? 0 : endLife)}%."
            // (Where the time went that brought no attack: four seconds each, ten times in Travincal, run3868, and the log named nothing.)
            + ((outcome == "no shot" || session.Notable || Slow(Now() - started, session.Attacks)) && session.SpentSaid is { Length: > 0 } took ? $" Spent: {took}." : "")
            // (The modes of one that hides under the water, to tell when it does.)
            + (first is { CanSubmerge: true } ? $" Modes seen: {string.Join(", ", session.ModesSeen)}." : ""));
        return outcome;
    }


    // The outcome of a fight whose time ran out on others that were in reach: the monster is not given up on.
    internal const string SpentOnOthers = "time spent on others";

    // The outcome of a fight with one that their skills hurt, but not from where the character stands, and how long another is fought meanwhile.
    internal const string NotFromHere = "not from here";
    internal static readonly TimeSpan AnotherMeanwhile = TimeSpan.FromSeconds(2);

    // So many attacks are a fair try at a monster, and so much of its life (percent) is next to nothing for them.
    private const int FairTry = 5, NextToNothing = 10;

    // How much of its life (percent of it all) a fight that ran out of time has to have taken for the monster to be fought on.
    private const int WornDown = 10;

    // The rounds of a fight, a mark before each (see FightAsync); outcome says how it ended.
    // Three seconds and more, with less than an attack in each: what else took the time is told.
    private static bool Slow(TimeSpan took, int attacks) => took.TotalSeconds >= 3 && attacks < took.TotalSeconds;

    private async Task<string> RoundsAsync(UnitId id, Monster? first, string name, FightSession session, DateTime nextPicture,
        CancellationToken cancellationToken, bool aside)
    {
            var (detours, onOthers) = (0, TimeSpan.Zero);
            var (fromLife, from, extended) = (_reader.ReadMonsters().FirstOrDefault(m => m.Id == session.Id)?.LifePercent, Now(), false);
            while (true)
            {
                if (session.Notable && Now() >= nextPicture)
                {
                    _proof.Proof($"fighting {name}", log: false);
                    nextPicture = Now().AddSeconds(5);
                }

                if (_leave?.Now == true)
                {
                    return "left, with the mana to hop on";
                }

                if (Now() >= session.Deadline)
                {
                    // Nearly dead by the pace of the fight so far: the few seconds more it needs, once. (A Barbarian with no
                    // mana swung a Vile Hunter from 92% to 7% in 12.5 s, and gave it up one swing from dead, run3658 20:38:56,
                    // 19 December 2026.)
                    if (!extended && fromLife is { } was && _reader.ReadMonsters().FirstOrDefault(m => m.Id == session.Id)?.LifePercent is { } lifeNow
                        && lifeNow < was && (Now() - from).TotalSeconds * lifeNow / (was - lifeNow) is var needs
                        && needs <= Math.Max(MostMoreToFinish.TotalSeconds, (Now() - from).TotalSeconds / 2))
                    {
                        (extended, session.Deadline) = (true, Now().AddSeconds(Math.Max(1, needs * 1.5)));
                        continue;
                    }

                    // (One that heals fast and is well on its way down is fought on, not left for another meanwhile: a Dark Lord down from 100 % to 39 % in 19 s
                    // stood at 100 % again a minute later, and so did the three beside it, by turns; run4282 23:02:06-23:03:39, 27 December 2026.)
                    // (Or that the others heal: two of the High Council left after 12 s at 58 and 30 % for one another, 26 attacks, and neither dead; run4581 09:20:17-09:20:42, 31 December 2026.)
                    if (fromLife is { } before && _reader.ReadMonsters().FirstOrDefault(m => m.Id == session.Id) is { LifePercent: { } remains } wounded
                        && before - remains >= WornDown && _monsters.HealsBack(wounded) && !session.GoesNowhere(remains, Now()))
                    {
                        (fromLife, from, extended, session.Deadline) = (remains, Now(), false, Now() + WornDownWithin);
                        continue;
                    }

                    // (Most of the time went to others in reach: it says nothing of this one, which is picked again. A Brute 4 hammers in, three others
                    // killed meanwhile, was left alone for a minute at 92 % of its life; run4123 23:38:12, 25 December 2026.)
                    return onOthers > (Now() - session.Started) / 2 ? SpentOnOthers : "gave up";
                }

                // No attack 4 s in, or none for 4 s later on (no shot: a door that will not open, a wall between, a locust
                // swarm over a wall): given up for now, not stood at for the whole fight (30 s behind a tomb door; 14 s
                // moving in place at a young rock worm after one cast). A boss is kited longer between casts.
                if (session.Attacks != session.AttacksSeen)
                    (session.AttacksSeen, session.LastAttackAt) = (session.Attacks, Now());
                // (The time on others in reach left out: one turned from for 4 s before an attack was "no shot" on the way back.)
                if (session.Attacks == 0 ? Now() - session.Started - onOthers > TimeSpan.FromSeconds(4)
                        : !session.Notable && Now() - session.LastAttackAt > TimeSpan.FromSeconds(4))
                {
                    return "no shot";
                }

                var player = _player.Player();
                var asked = Now();
                await _upkeep.Value.DrinkIfNeededAsync(player, cancellationToken).ConfigureAwait(false);
                session.Spend("the upkeep", Now() - asked);
                // (Read again: the upkeep steps them out of fire, and the round's casts and moves go from where the character is.)
                player = _player.Player();
                if (first is { CanSubmerge: true }
                    && _reader.ReadMonsters().FirstOrDefault(m => m.Id == id) is { } now && (session.ModesSeen.Count == 0 || now.Mode != session.ModesSeen[^1]))
                    session.ModesSeen.Add(now.Mode);
                if (_reader.ReadMonsters().FirstOrDefault(m => m.Id == id) is not { IsEnemy: true } monster)
                {
                    return _reader.ReadCorpses().Any(m => m.Id == id) ? "killed" : "lost";
                }

                _mercenary.Value.CheckMercenaryKind();
                // (A mark a round: the fight is stopped between two rounds, never inside a cast.)
                await Steps.MarkAsync("", cancellationToken).ConfigureAwait(false);
                var ticked = Now();
                var (by, result) = await TickAsync(new FightContext(session, player, monster, _grid.GridHere) { Reach = Reach?.For(player, monster) ?? RangedPositioning.CastRange }, cancellationToken).ConfigureAwait(false);
                session.Spend(by is null ? "no tactic" : NameOf(by), Now() - ticked);
                // (A trip to town for potions says nothing of this monster: a Hell Witch at 11 % of its life was "no shot" on the way back, half a minute after the
                // last cast, and left alone for 13 s from 16 off, the first wave of Baal waiting for it to die; run4280 22:13:06-22:13:19, 27 December 2026.)
                if (by is PotionsWhileClear && result.Verdict == TacticVerdict.Handled)
                    session.LeaveOut(Now() - ticked);
                // Another in range while this one is not: that one fought here and now, and back to this one in the time left.
                // A fight asked for one monster ended at once on it before, the caller asked for the same one again, and
                // the one in range was never fought: Lord De Seis left alive behind a Doom Knight 15 off, the fight
                // ending some forty times in a second, the seals' boss given up (Chaos Sanctuary, run3637, 15:01:03 on
                // 19 December 2026). Not inside such a fight aside, and at most 5 a fight.
                if (result.Verdict == TacticVerdict.End && result.Outcome == "another in range" && !aside && detours < 5
                    && (session.Another ?? AnotherTarget.Instead(_monsters, _blacklist, player, monster, _grid.GridHere(), Reach?.For(player, monster) ?? RangedPositioning.CastRange, session.KillFirst, Selector)) is { } other
                    && session.Deadline - Now() is { TotalSeconds: >= 1 } left)
                {
                    detours++;
                    session.Another = null;
                    var turned = Now();
                    var how = await FightCoreAsync(other.Id, (int)Math.Min(12, left.TotalSeconds), cancellationToken, session).ConfigureAwait(false);
                    // (Left for one to kill first that the character can shoot, which this one is not: this fight is over too, and that one
                    // picked next. Back at this one, a curser out of reach, the same Storm Caster was turned to and left again six times
                    // in a second, not a shot; run4031 22:25:09-10, 24 December 2026, 61 of 73 fights left so with none in seven runs.)
                    if (!session.OfABoss && how is (SummonerPriority.ForASummoner or SummonerPriority.ForACurser))
                        return how;
                    onOthers += Now() - turned;
                    session.LastAttackAt = Now();
                    continue;
                }

                if (result.Verdict == TacticVerdict.End)
                    return result.Outcome ?? "gave up";
            }
    }
}
