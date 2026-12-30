using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Survival;

// Stage 25 of the architecture's migration (.claude/rules/flow-and-interrupts.md): the survival switch. The SampleBot's DrinkIfNeeded decided and acted in
// one tree (Bot.Survival); the decision is the policy's since stage 24 (DefaultSurvivalPolicy, the same tree), and this is
// the acting left over, verbatim: the life seen, the big blow's and the states' log lines, each drink through the
// PotionDrinker with the old log line and the old times marked, the wait for mana, and LowLife and NeedTown thrown. A
// drink the policy chose and that could not be drunk after all (the potion gone between the read and the drink, which
// the old tree answered by going on down its branches) is decided again on a new read.
// Stage 62: CheckAsync, the drinks from the inventory and the wait for mana awaited, a token passed down; the throws are
// the same, out of the awaited task.
// 2026-12-14: the life seen is kept in points through a rejuvenation too, with the potions drunk (the policy's controllers
// follow both), and only antidotes and thawing potions are taken from the inventory.
// Stage 69 (step 7): ILegacySurvival retired. What the check read through the bot is given to it: the read of a check (the
// SurvivalContextReader, was ReadSurvival), them (the heartbeat's read, Bot.Player), the enemies (MonsterQueries, as
// Bot.Enemies forwarded), a big blow's surroundings (the SceneDescriber) and its picture (the ProofTrail, Bot.Proof).

/// <summary>
/// A survival check (.claude/rules/flow-and-interrupts.md): evaluates the <see cref="ISurvivalPolicy"/> and acts on its
/// decision: drinks through the <see cref="PotionDrinker"/>, waits for mana, or throws <see cref="LowLifeException"/>
/// (out of the game) or <see cref="NeedTownException"/> (to town by portal).
/// </summary>
public sealed partial class SurvivalCheck
{
    private readonly ISurvivalPolicy _policy;
    private readonly PotionDrinker _drinker;
    private readonly VitalsHistory _vitals;
    private readonly SurvivalContextReader _reader;
    private readonly Func<MainPlayer> _player;
    private readonly MonsterQueries _monsters;
    private readonly SceneDescriber _scenes;
    private readonly ProofTrail _proof;
    private readonly IGameClock _clock;
    private readonly ILogger _logger;

    // When the big blow and their states were last logged (a line every 5 s and every 10 s at most).
    private DateTime _bigBlowLogged = DateTime.MinValue;
    private DateTime _lastStatesLog = DateTime.MinValue;

    /// <summary>What the monsters near are to them (null: any near ends a wait for mana).</summary>
    public IThreatAssessment? Threats { get; init; }

    /// <summary>The blink of a hop away (null: none, and a hop away is a way out of the game instead).</summary>
    public Lazy<IMovement>? Movement { get; init; }

    /// <summary>Whether going to town now would undo the fight they are in (the Ancients of Arreat Summit): a hop held up for a moment is waited for longer then. Null: never.</summary>
    public Func<bool>? FightLostByLeaving { get; init; }

    /// <summary>Told the level the game is left in for the character's life (null: nobody is).</summary>
    public Action<AreaId>? DrivenOutOf { get; init; }

    /// <summary>A check deciding through <paramref name="policy"/> and drinking through <paramref name="drinker"/>.</summary>
    /// <param name="policy">The decision.</param>
    /// <param name="drinker">The potions, and when each kind was last drunk.</param>
    /// <param name="vitals">Their life seen at the last checks.</param>
    /// <param name="reader">The read of a check: the enemies within 30, their own portal, the belt and the inventory.</param>
    /// <param name="player">Them, read anew (a safe point: the heartbeat's guards run).</param>
    /// <param name="monsters">The living enemies near them (the wait for mana is not made with one near).</param>
    /// <param name="scenes">What is round them at a big blow, in words.</param>
    /// <param name="proof">A big blow's picture in the trail.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="logger">The log lines (a drink, a big blow, a wait for mana).</param>
    public SurvivalCheck(ISurvivalPolicy policy, PotionDrinker drinker, VitalsHistory vitals, SurvivalContextReader reader, Func<MainPlayer> player,
        MonsterQueries monsters, SceneDescriber scenes, ProofTrail proof, IGameClock clock, ILogger<SurvivalCheck>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(drinker);
        ArgumentNullException.ThrowIfNull(vitals);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(scenes);
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(clock);
        (_policy, _drinker, _vitals, _reader, _player, _monsters, _scenes, _proof, _clock) = (policy, drinker, vitals, reader, player, monsters, scenes, proof, clock);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The policy decided on.</summary>
    public ISurvivalPolicy Policy => _policy;

    /// <summary>The decision acted on at the last check (null before the first, or when a check was cut short).</summary>
    public SurvivalDecision? LastDecision { get; private set; }

    /// <summary>The checks made so far.</summary>
    public int Checks { get; private set; }

    /// <summary>
    /// The context the policy would decide on at a check now, without acting or keeping anything: the read, their life
    /// seen in the last seconds with this reading added (what a check adds before it decides), the potions' times.
    /// </summary>
    public SurvivalContext ContextOf(MainPlayer player)
    {
        var context = _reader.Read(player);
        var now = context.Now;
        return context with
        {
            LifeSeen = [.. _vitals.Seen.Where(l => now - l.At <= VitalsHistory.Kept), ReadingOf(context)],
            Timers = _drinker.Timers,
            Drunk = [.. _drinker.Drunk],
            FightLostByLeaving = FightLostByLeaving ?? (static () => false),
        };
    }

    /// <summary>
    /// The check: decides and acts. Throws <see cref="LowLifeException"/> to leave the game and
    /// <see cref="NeedTownException"/> to go to town by portal.
    /// </summary>
    public async Task CheckAsync(MainPlayer player, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        Checks++;
        LastDecision = null;
        if (Interlocked.Increment(ref _underWay) > 1 && _beater is { } beater)
            _logger.LogInformation("Two looks at their life at once: a beat's on {Beater}, their own on {Own}.", beater, ThreadOf());
        _lastCheck = Now();
        try
        {
            await DecideAndActAsync(player, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lastCheck = Now();
            Interlocked.Decrement(ref _underWay);
        }
    }

    /// <summary>
    /// The check made at a heartbeat, by the <see cref="SurvivalGuard"/>: for whatever waits without asking (a warp's click, a
    /// portal, a townsperson, a load, a pick-up), so no wait leaves them without their potions and the flight rules. Nothing when a
    /// check was made within <see cref="AtLeastEvery"/>. Only what needs no wait of its own is done: a potion from the belt, or the
    /// flight (thrown, which ends the wait).
    /// </summary>
    /// <param name="player">Them, as the beat read them.</param>
    // (Travincal, Nightmare, 2026-12-14, 19:22:39: the click on the stairs to the Durance, the council between the character and the stairs, then
    // 5.6 s in WaitWhileIn, 80% to dead in their hydras' fire, a rejuvenation in the belt all the while: potions were only
    // looked at between two steps.)
    public void CheckAtBeat(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (!DueAtBeat)
            return;
        Interlocked.Increment(ref _underWay);
        _beater = ThreadOf();
        try
        {
            using var held = _gate.EnterScope();
            Checks++;
            var context = _reader.Read(player);
            _vitals.Add(ReadingOf(context), context.Area);
            LogBigBlow(player, context);
            var now = context.Now;
            var full = context with
            {
                LifeSeen = [.. _vitals.Seen.Where(l => now - l.At <= VitalsHistory.Kept)],
                Timers = _drinker.Timers,
                Drunk = [.. _drinker.Drunk],
                FightLostByLeaving = FightLostByLeaving ?? (static () => false),
            };
            var decision = _policy.Evaluate(full);
            // A hop is a move, and a beat cannot make one (it would wait within a wait): decided again without it, so the potion
            // or the way out it stood for is taken here. (run2948 01:31:57-59: 2 s in a step out of the Countess's fire, the
            // beats' checks every 107 ms at most, no potion drunk and the game not left, full life to dead among their Dark
            // Stalkers: each check chose the hop and the beat did nothing with it.)
            // The way out a hop stood for waits for the bot's own check, which makes the hop, while that takes no longer than the
            // hop would: the policy offers a hop only where the character outlives it and the way out after it. (Out of potions and hemmed in
            // at the Hellforge, run3534 12:37:23, a beat in a wait turned the hop into leaving the game at 76 %.) Past that, out
            // as before: a step without a check of its own (run2948's) does not hold them there.
            var hopWanted = decision.Action == SurvivalAction.HopAway;
            _hopWantedSince = hopWanted ? _hopWantedSince ?? now : null;
            if (hopWanted)
                decision = WithoutTheHop(full);
            if (decision.BeltPotion is { } potion)
                Drink(decision with { Reason = $"{decision.Reason}; seen in a wait" }, full, potion);
            // (Not again while the character is on their way out already: the waits of the way to town and of leaving the game beat too.)
            else if (decision.Action is SurvivalAction.Retreat or SurvivalAction.LeaveGame && Now() >= _underWayUntil
                     && !(hopWanted && (now - _hopWantedSince < HopLeftToTheBot || context.Life >= StaysAbove() && FightLostByLeaving?.Invoke() == true)))
                Flee(decision, full);
        }
        finally
        {
            (_beater, _lastCheck) = (null, Now());
            Interlocked.Decrement(ref _underWay);
        }
    }

    // What is done where a hop clear is wanted and none can be made (a wait's beat, the watch's own thread): what the policy says without it, but the way
    // home by portal instead of out of the game, as that begins with the same hop and brings nothing back to life.
    // (Four of Hell's High Council dead, 64 % life, their portal standing: the game was left in the middle of a Static Field, and all four were back;
    // run4228 06:30:13, 27 December 2026. Some forty games left that night, a third of them at 40 to 69 %.)
    private SurvivalDecision WithoutTheHop(SurvivalContext full)
    {
        var instead = _policy.Evaluate(full with { SafeLanding = static () => null });
        return instead.Action != SurvivalAction.LeaveGame || full.Retreating || full.TownPortals <= 0 ? instead
            : instead with { Action = SurvivalAction.Retreat, FleeToTown = true, Reason = $"{instead.Reason?.TrimEnd('.')}: a hop clear of them, and home by portal." };
    }

    // Since when the beats have seen a hop wanted; null: the last did not.
    private DateTime? _hopWantedSince;

    // How long a beat leaves a hop to the bot's own check before it takes the way out instead: a cap, the time of the hop
    // itself (SurvivalOptions.HopAwayTakes' default), which the policy counts them as outliving.
    private static readonly TimeSpan HopLeftToTheBot = TimeSpan.FromSeconds(0.5);

    // Their life in percent down to which a hop held up is waited for, not left for, when leaving undoes the fight: what two more of the hardest blow of the last seconds take, and no less than a quarter.
    // (Two teleports broken off by blows, at 62 % life with their potions at work: home from the Ancients with Talic at 21 % after 53 s, and all three whole
    // again; run4258 14:18:48, 27 December 2026.)
    private double StaysAbove() => Math.Max(25, 2 * _vitals.HardestBlow);

    /// <summary>Whether their life is looked at by the heartbeat too (the default). False: only where a step asks, as a test of one check does.</summary>
    public bool ChecksAtBeats { get; set; } = true;

    /// <summary>True when nobody looks at their life now or did within <see cref="AtLeastEvery"/>.</summary>
    public bool DueAtBeat => ChecksAtBeats && !Checking && Now() - _lastCheck >= AtLeastEvery;

    /// <summary>How long at most between two looks at their life, whatever is waited for.</summary>
    // (50 ms: at 200 the looks during a wait came every 200 ms at best: the pack ledgers of runs 2735 to 2740 showed a longest
    // gap over 100 ms in 1331 of 1461 packs, median 124 ms, and at 1080 lost a second, run2739 06:37:38, 200 ms is 216 life.
    // A look reads them, the monsters near and the belt: about 2 ms, "Timings" in the log.)
    public static readonly TimeSpan AtLeastEvery = TimeSpan.FromMilliseconds(50);

    // How many checks are under way (their own reads and waits beat the heart too), the thread of a beat's, when the last one ended, and until when a
    // flight just thrown is taken to be under way.
    // (Counted, not a flag each check puts back as it found it: of two that overlapped on two threads the later one put back "under way", and from then on no wait
    // and no watch looked at their life for the rest of the run. 64 % to 45 % while traps were laid, 45 % to 2 % in the next two seconds, a rejuvenation in the belt all the
    // while, and dead; run4482 02:16:09-02:16:16, 30 December 2026, and all of run4475 after 00:30:14.)
    private int _underWay;
    private volatile string? _beater;
    private bool Checking => Volatile.Read(ref _underWay) > 0;
    private static string ThreadOf() => $"{Thread.CurrentThread.Name ?? "a pool thread"} ({Environment.CurrentManagedThreadId})";
    private DateTime _lastCheck = DateTime.MinValue, _underWayUntil = DateTime.MinValue;

    private async Task DecideAndActAsync(MainPlayer player, CancellationToken cancellationToken)
    {
        SurvivalContext context;
        lock (_gate)
        {
            context = _reader.Read(player);
            _vitals.Add(ReadingOf(context), context.Area);
            LogBigBlow(player, context);
        }

        // (Three tries at most: a potion read and gone before the drink, then the next one.)
        for (var attempt = 0; attempt < 3; attempt++)
        {
            // (Their life seen with this reading in it: added above.)
            var now = context.Now;
            SurvivalContext full;
            SurvivalDecision decision;
            lock (_gate)
            {
                full = context with
                {
                    LifeSeen = [.. _vitals.Seen.Where(l => now - l.At <= VitalsHistory.Kept)],
                    Timers = _drinker.Timers,
                    Drunk = [.. _drinker.Drunk],
                    FightLostByLeaving = FightLostByLeaving ?? (static () => false),
                };
                decision = _policy.Evaluate(full);
            }

            if (attempt == 0 && PastThePotionGate(decision, full))
                LogStates(player, full);
            if (await ActAsync(decision, full, cancellationToken).ConfigureAwait(false))
                return;
            // The potion was not there after all: decided again on a new read of the belt, the inventory and the monsters.
            context = _reader.Read(player);
        }
    }

    private static LifeReading ReadingOf(SurvivalContext context) => context.Vitals ?? new LifeReading(context.Now, context.Life);

    // Acts on the decision; false when the potion it chose could not be drunk.
    private async Task<bool> ActAsync(SurvivalDecision decision, SurvivalContext c, CancellationToken cancellationToken)
    {
        var (now, life, mana) = (c.Now, c.Life, c.Mana);
        switch (decision.Action)
        {
            case SurvivalAction.Continue:
                AskedFor(decision, c);
                LastDecision = decision;
                return true;
            case SurvivalAction.Retreat or SurvivalAction.LeaveGame:
                Flee(decision, c);
                return true;
            case SurvivalAction.HopAway:
                AskedFor(decision, c);
                LastDecision = decision;
                if (decision.Landing is { } to && Movement?.Value is { } movement
                    && await movement.MoveAsync(new MoveRequest(to) { CastTo = to, Only = MobilityKind.Blink, Quick = true, Fleeing = true }, cancellationToken).ConfigureAwait(false) == MobilityKind.Blink)
                {
                    lock (_gate)
                        _drinker.HoppedAway(Now());
                    CombatLog.Line(_logger, $"Hopped away to {to}: {decision.Reason}");
                    return true;
                }

                // The hop did not go: decided again without it (a potion, their portal, or out of the game as the rest of the rules say),
                // not out of the game at once. (Travincal, Hell, run3378 02:27:42: one hop lost at 58 % with healing potions in the
                // belt, and the game left.)
                var instead = _policy.Evaluate(c with { SafeLanding = static () => null });
                if (instead.Action != SurvivalAction.HopAway)
                    return await ActAsync(instead with { Reason = $"{instead.Reason} (the hop did not go)" }, c, cancellationToken).ConfigureAwait(false);
                Flee(new SurvivalDecision(SurvivalAction.LeaveGame, $"{decision.Reason} The hop did not go."), c);
                return true;
            case SurvivalAction.WaitForMana:
                AskedFor(decision, c);
                LastDecision = decision;
                await WaitForManaAsync(decision, c, cancellationToken).ConfigureAwait(false);
                return true;
            case SurvivalAction.DrinkAntidote:
                if (!(await _drinker.DrinkAsync(PotionType.Antidote, cancellationToken: cancellationToken).ConfigureAwait(false)))
                    return false;
                LogAntidote(_logger, life, decision.Reason);
                _drinker.AntidoteDrunk(now);
                LastDecision = decision;
                return true;
            case SurvivalAction.DrinkThawing:
                if (!(await _drinker.DrinkAsync(PotionType.Thawing, cancellationToken: cancellationToken).ConfigureAwait(false)))
                    return false;
                LogThawing(_logger, life, decision.Reason);
                _drinker.ThawingDrunk(now);
                LastDecision = decision;
                return true;
            case SurvivalAction.DrinkStamina:
                if (!(await _drinker.DrinkAsync(PotionType.Stamina, cancellationToken: cancellationToken).ConfigureAwait(false)))
                    return false;
                LogStamina(_logger, decision.Reason);
                _drinker.Drank(now);
                LastDecision = decision;
                return true;
        }

        // A healing, mana or rejuvenation potion: the key of its belt column. (Nothing was waited for since the read: it is there.)
        if (decision.BeltPotion is not { } potion)
            return false;
        Drink(decision, c, potion);
        return true;
    }

    /// <summary>
    /// Asked with the game's menu open, before Save and Exit for their life (the menu stops a single-player game, so their life
    /// stands still): true while the policy still says out of the game, and while they are still hurt (<see cref="Engagement.HurtBelow"/>). False when the potions
    /// have brought their life back since: the flight is called off, and the next beat may decide again at once.
    /// </summary>
    /// <param name="player">Them, read with the menu open.</param>
    public bool StillLeaving(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var context = ContextOf(player);
        // Called off only when their life really came back since the leaving was decided: the game stands still behind the menu,
        // and the policy asked again there may judge otherwise from the same life (17 December 2026: at 51%, losing 229 a
        // second among ten monsters, the leaving was called off with their life unchanged, the menu closed, and the character died).
        // (Nor for a little of it: 27 % when it was decided and 33 % with the menu open, two of the Tainted still at them; the gold hunt begun again there
        // took them to 10 % in five seconds. Run4201 01:00:52-01:00:57, 27 December 2026.)
        if (_leavingAtLife is { } decided && (context.Life <= decided || context.Life < Engagement.HurtBelow))
            return true;
        var decision = _policy.Evaluate(context);
        if (decision.Action == SurvivalAction.LeaveGame)
            return true;
        _underWayUntil = default;
        _leavingAtLife = null;
        return false;
    }

    // Their life when the game was last left for it; null when no leaving is under way.
    private int? _leavingAtLife;

    // How long a flight is taken to be under way at most: no other is decided meanwhile.
    private static TimeSpan LastsAtMost(SurvivalDecision flight) => TimeSpan.FromSeconds(flight.Action == SurvivalAction.Retreat ? 3 : 15);

    // To town or out of the game: thrown, whatever is under way.
    private void Flee(SurvivalDecision decision, SurvivalContext c)
    {
        AskedFor(decision, c);
        LastDecision = decision;
        var reason = decision.Reason ?? $"Life is at {c.Life}%.";
        // Driven out with a kind of potion all gone: the town's spares are sized by it (ProfileRestockPlan).
        if (!c.Belt.Items.Any(i => i.IsHealingPotion))
            _drinker.RanDry(PotionType.Healing, Now());
        // (Out of mana as the policy means it, not only under 10%: a pool of 58 is dry at 12%, and three flights of five "to
        // town for mana" at 10 to 12% were not counted; 22 December 2026.)
        if ((c.Mana < 10 || c.OutOfMana) && !c.Belt.Items.Any(i => i.IsManaPotion))
            _drinker.RanDry(PotionType.Mana, Now());
        _underWayUntil = Now() + LastsAtMost(decision);
        if (decision.Action != SurvivalAction.Retreat)
        {
            _leavingAtLife = c.Life;
            DrivenOutOf?.Invoke(c.Area);
            _logger.LogInformation("Leaving the game was weighed against: {Landing}, {Portal}, {Scrolls} town portals carried.",
                c.SafeLanding() is { } clear ? $"a landing clear of them at {clear}" : "no landing clear of them",
                c.OwnPortalDistance is { } off ? $"their own portal {off:0} off{(c.OwnPortalOneHopOff ? ", one teleport" : "")}" : "no portal of theirs in sight", c.TownPortals);
            throw new LowLifeException(reason);
        }
        if (decision.FleeToTown)
            _drinker.FledToTown(c.Now);
        throw new NeedTownException(reason) { ForOwnLife = !decision.ForMana, ForMana = decision.ForMana };
    }

    // The belt's key, and what is remembered of it.
    private void Drink(SurvivalDecision decision, SurvivalContext c, Item potion)
    {
        using var held = _gate.EnterScope();
        var (now, life, mana) = (c.Now, c.Life, c.Mana);
        AskedFor(decision, c);
        _drinker.DrinkFromBelt(potion);
        if (decision.Emergency)
        {
            LogRejuvenation(_logger, life, mana, decision.Reason);
            if (decision.Need == PotionType.Mana)
                _drinker.RejuvenatedForMana(now);
            else
                _drinker.Rejuvenated(now);
        }
        else
        {
            LogBeltDrink(_logger, life, mana, potion.Position.X + 1, decision.Reason);
            _drinker.Drank(_clock.Time.GetUtcNow().UtcDateTime);
        }

        LastDecision = decision;
    }

    // The potion asked for marks its time, drunk or not: a second healing (or mana) potion is not asked for while the
    // first works.
    private void AskedFor(SurvivalDecision decision, SurvivalContext c)
    {
        if (decision.Need == PotionType.Healing)
            _drinker.HealingAsked(c.Now, c.Life);
        else if (decision.Need == PotionType.Mana)
            _drinker.ManaAsked(c.Now);
    }

    // Out of mana with nothing to drink for it and no monster near: mana comes back on its own; the character waits for it.
    private async Task WaitForManaAsync(SurvivalDecision decision, SurvivalContext c, CancellationToken cancellationToken)
    {
        // Not while the character is being hit, nor with a monster within 20: Death Maulers reach further than 10, and the character stood
        // in this wait 24 s among them, 55% to dead, no potion drunk.
        LogWaitForMana(_logger, decision.Reason ?? $"Mana is at {c.Mana}% and no mana potion is left: waiting for it to come back.");
        // (Until their mana is back, or the character is hurt or disturbed; 25 s caps it.)
        await _clock.UntilAsync(() => _player() is var now && ((now.ManaPercent ?? 100) >= 50 || (now.LifePercent ?? 100) < c.Life || Threats.Disturbed(_monsters, now, 20)),
            TimeSpan.FromSeconds(25), "DrinkIfNeeded", cancellationToken).ConfigureAwait(false);
        _drinker.Drank(Now());
    }

    // A big blow (40 or more in 2 s: 99% to 17% in a second in the Flayer Dungeon, beside an Undead Flayer, what did
    // it not known): what is round them, for finding out.
    private void LogBigBlow(MainPlayer player, SurvivalContext c)
    {
        var now = c.Now;
        if (_vitals.HighestWithin(now, TimeSpan.FromSeconds(2), c.Life) is var high && high - c.Life >= 40 && now - _bigBlowLogged > TimeSpan.FromSeconds(5))
        {
            _bigBlowLogged = now;
            LogBigBlow(_logger, high, c.Life, string.Join(", ", player.States), _scenes.Surroundings(player.Position));
            _proof.Proof("big blow");
        }
    }

    // Their states while hurt in a fight, every 10 s at most (for finding out what poisons and curses them).
    private void LogStates(MainPlayer player, SurvivalContext c)
    {
        if (c.Life < 60 && c.Now - _lastStatesLog > TimeSpan.FromSeconds(10) && c.EnemiesWithin(12).Any())
        {
            _lastStatesLog = c.Now;
            LogStates(_logger, c.Life, string.Join(", ", player.States));
        }
    }

    // True when the old tree got as far as its states line: past the ways out (none of which asks for a potion) and the
    // gate of one potion a second (none in town).
    private static bool PastThePotionGate(SurvivalDecision decision, SurvivalContext c) =>
        !c.Area.IsTown() && c.Now - c.Timers.LastPotion >= TimeSpan.FromSeconds(1)
        && (decision.Need is not null || !(decision.Emergency || decision.Action is SurvivalAction.LeaveGame or SurvivalAction.Retreat));

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    [LoggerMessage(Level = LogLevel.Information, Message = "Big blow: life {High}% -> {Life}% within 2 s; states [{States}]; {Surroundings}")]
    private static partial void LogBigBlow(ILogger logger, int high, int life, string states, string surroundings);

    [LoggerMessage(Level = LogLevel.Information, Message = "Life {Life}%: states [{States}].")]
    private static partial void LogStates(ILogger logger, int life, string states);

    [LoggerMessage(Level = LogLevel.Information, Message = "Life {Life}%, mana {Mana}%: a rejuvenation potion ({Why}).")]
    private static partial void LogRejuvenation(ILogger logger, int life, int mana, string? why);

    [LoggerMessage(Level = LogLevel.Information, Message = "Life {Life}%, {Why}: drinking an antidote.")]
    private static partial void LogAntidote(ILogger logger, int life, string? why);

    [LoggerMessage(Level = LogLevel.Information, Message = "Life {Life}%, {Why}: drinking a thawing potion.")]
    private static partial void LogThawing(ILogger logger, int life, string? why);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Why}: drinking a stamina potion.")]
    private static partial void LogStamina(ILogger logger, string? why);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Reason}")]
    private static partial void LogWaitForMana(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Life {Life}%, mana {Mana}%: drinking from belt column {Column} ({Why}).")]
    private static partial void LogBeltDrink(ILogger logger, int life, int mana, int column, string? why);
}
