using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Survival;

// Stage 25 of docs/architecture.md (section 7.1): the survival switch. The SampleBot's DrinkIfNeeded decided and acted in
// one tree (Bot.Survival); the decision is the policy's since stage 24 (DefaultSurvivalPolicy, the same tree), and this is
// the acting left over, verbatim: the life seen, the big blow's and the states' log lines, each drink through the
// PotionDrinker with the old log line and the old times marked, the wait for mana, and LowLife and NeedTown thrown. A
// drink the policy chose and that could not be drunk after all (the potion gone between the read and the drink, which
// the old tree answered by going on down its branches) is decided again on a new read.
// Stage 62: CheckAsync, the drinks from the inventory and the wait for mana awaited, a token passed down; the throws are
// the same, out of the awaited task.
// Stage 69 (step 7): ILegacySurvival retired. What the check read through the bot is given to it: the read of a check (the
// SurvivalContextReader, was ReadSurvival), her (the heartbeat's read, Bot.Player), the enemies (MonsterQueries, as
// Bot.Enemies forwarded), a big blow's surroundings (the SceneDescriber) and its picture (the ProofTrail, Bot.Proof).

/// <summary>
/// A survival check (docs/architecture.md, section 7.1): evaluates the <see cref="ISurvivalPolicy"/> and acts on its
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

    // When the big blow and her states were last logged (a line every 5 s and every 10 s at most).
    private DateTime _bigBlowLogged = DateTime.MinValue;
    private DateTime _lastStatesLog = DateTime.MinValue;

    /// <summary>A check deciding through <paramref name="policy"/> and drinking through <paramref name="drinker"/>.</summary>
    /// <param name="policy">The decision.</param>
    /// <param name="drinker">The potions, and when each kind was last drunk.</param>
    /// <param name="vitals">Her life seen at the last checks.</param>
    /// <param name="reader">The read of a check: the enemies within 30, her own portal, the belt and the inventory.</param>
    /// <param name="player">Her, read anew (a safe point: the heartbeat's guards run).</param>
    /// <param name="monsters">The living enemies near her (the wait for mana is not made with one near).</param>
    /// <param name="scenes">What is round her at a big blow, in words.</param>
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
    /// The context the policy would decide on at a check now, without acting or keeping anything: the read, her life
    /// seen in the last 3 seconds with this reading added (what a check adds before it decides), the potions' times.
    /// </summary>
    public SurvivalContext ContextOf(MainPlayer player)
    {
        var context = _reader.Read(player);
        var now = context.Now;
        return context with
        {
            LifeSeen = [.. _vitals.Seen.Where(l => now - l.At <= VitalsHistory.Kept), new LifeReading(now, context.Life)],
            Timers = _drinker.Timers,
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
        var context = _reader.Read(player);
        // Gold farming drinks the cheap potions it bought too; with none left in the belt it leaves to heal instead
        // (the policy's FleeWithoutPotions: nothing of hers is seen or logged then).
        var farming = context.NoPotions && context.Belt.FindPotion(PotionType.Healing) is null && context.Belt.FindPotion(PotionType.Rejuvenation) is null;
        if (!farming)
        {
            _vitals.Add(context.Now, context.Life);
            LogBigBlow(player, context);
        }

        // (Three tries at most: a potion read and gone before the drink, then the next one.)
        for (var attempt = 0; attempt < 3; attempt++)
        {
            // (Her life seen with this reading in it: added above, or, gold farming, only for the policy to see.)
            var now = context.Now;
            List<LifeReading> seen = [.. _vitals.Seen.Where(l => now - l.At <= VitalsHistory.Kept)];
            if (farming)
                seen.Add(new LifeReading(now, context.Life));
            var full = context with { LifeSeen = seen, Timers = _drinker.Timers };
            var decision = _policy.Evaluate(full);
            if (attempt == 0 && !farming && PastThePotionGate(decision, full))
                LogStates(player, full);
            if (await ActAsync(decision, full, cancellationToken).ConfigureAwait(false))
                return;
            // The potion was not there after all: decided again on a new read of the belt, the inventory and the monsters.
            context = _reader.Read(player);
        }
    }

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
            case SurvivalAction.Retreat:
                AskedFor(decision, c);
                LastDecision = decision;
                if (decision.FleeToTown)
                    _drinker.FledToTown(now);
                throw new NeedTownException(decision.Reason ?? $"Life is at {life}%.");
            case SurvivalAction.LeaveGame:
                AskedFor(decision, c);
                LastDecision = decision;
                throw new LowLifeException(decision.Reason ?? $"Life is at {life}%.");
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
        }

        // A rejuvenation as a way out: from the belt (a key) when one is there, else from the inventory.
        if (decision.Emergency)
        {
            if (!(await _drinker.DrinkAsync(PotionType.Rejuvenation, cancellationToken: cancellationToken).ConfigureAwait(false)))
                return false;
            AskedFor(decision, c);
            const string fallingFast = "falling fast with ";
            if (decision.Reason is { } why && why.StartsWith(fallingFast, StringComparison.Ordinal))
                LogFallingFastRejuvenation(_logger, life, why[fallingFast.Length..]);
            else
                LogRejuvenation(_logger, life, mana, decision.Reason);
            _drinker.Rejuvenated(now);
            _vitals.Clear();
            LastDecision = decision;
            return true;
        }

        // A plain potion from the belt: its column's key.
        if (decision.BeltPotion is { } potion)
        {
            AskedFor(decision, c);
            LogBeltDrink(_logger, life, mana, potion.Position.X + 1);
            _drinker.DrinkFromBelt(potion);
            _drinker.Drank(_clock.Time.GetUtcNow().UtcDateTime);
            LastDecision = decision;
            return true;
        }

        // None in the belt: one from the inventory (potions picked up while the belt was full wait there).
        if (!(await _drinker.DrinkFromInventoryAsync(KindOf(decision.Action), cancellationToken: cancellationToken).ConfigureAwait(false)))
            return false;
        AskedFor(decision, c);
        LogInventoryDrink(_logger, life, mana, decision.Need ?? KindOf(decision.Action));
        _drinker.Drank(_clock.Time.GetUtcNow().UtcDateTime);
        LastDecision = decision;
        return true;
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

    // Out of mana with nothing to drink for it and no monster near: mana comes back on its own; she waits for it.
    private async Task WaitForManaAsync(SurvivalDecision decision, SurvivalContext c, CancellationToken cancellationToken)
    {
        // Not while she is being hit, nor with a monster within 20: Death Maulers reach further than 10, and she stood
        // in this wait 24 s among them, 55% to dead, no potion drunk.
        var deadline = Now().AddSeconds(25);
        LogWaitForMana(_logger, decision.Reason ?? $"Mana is at {c.Mana}% and no mana potion is left: waiting for it to come back.");
        while (Now() < deadline && _player() is var now && (now.ManaPercent ?? 100) < 50
               && (now.LifePercent ?? 100) >= c.Life && !_monsters.Enemies(now.Position, 20).Any())
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(250), "DrinkIfNeeded", cancellationToken: cancellationToken).ConfigureAwait(false);
        _drinker.Drank(Now());
    }

    // A big blow (40 or more in 2 s: 99% to 17% in a second in the Flayer Dungeon, beside an Undead Flayer, what did
    // it not known): what is round her, for finding out.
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

    // Her states while hurt in a fight, every 10 s at most (for finding out what poisons and curses her).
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

    // The kind of potion an action drinks.
    private static PotionType KindOf(SurvivalAction action) => action switch
    {
        SurvivalAction.DrinkRejuvenation => PotionType.Rejuvenation,
        SurvivalAction.DrinkMana => PotionType.Mana,
        SurvivalAction.DrinkAntidote => PotionType.Antidote,
        SurvivalAction.DrinkThawing => PotionType.Thawing,
        _ => PotionType.Healing,
    };

    [LoggerMessage(Level = LogLevel.Information, Message = "Big blow: life {High}% -> {Life}% within 2 s; states [{States}]; {Surroundings}")]
    private static partial void LogBigBlow(ILogger logger, int high, int life, string states, string surroundings);

    [LoggerMessage(Level = LogLevel.Information, Message = "Life {Life}%: states [{States}].")]
    private static partial void LogStates(ILogger logger, int life, string states);

    [LoggerMessage(Level = LogLevel.Information, Message = "Life {Life}%, mana {Mana}%: a rejuvenation potion ({Why}).")]
    private static partial void LogRejuvenation(ILogger logger, int life, int mana, string? why);

    [LoggerMessage(Level = LogLevel.Information, Message = "Life is falling fast: {Life}% with {About}; a rejuvenation potion instead of fleeing.")]
    private static partial void LogFallingFastRejuvenation(ILogger logger, int life, string about);

    [LoggerMessage(Level = LogLevel.Information, Message = "Life {Life}%, {Why}: drinking an antidote.")]
    private static partial void LogAntidote(ILogger logger, int life, string? why);

    [LoggerMessage(Level = LogLevel.Information, Message = "Life {Life}%, {Why}: drinking a thawing potion.")]
    private static partial void LogThawing(ILogger logger, int life, string? why);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Reason}")]
    private static partial void LogWaitForMana(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Life {Life}%, mana {Mana}%: drinking a {Need} potion from the inventory.")]
    private static partial void LogInventoryDrink(ILogger logger, int life, int mana, PotionType need);

    [LoggerMessage(Level = LogLevel.Information, Message = "Life {Life}%, mana {Mana}%: drinking from belt column {Column}.")]
    private static partial void LogBeltDrink(ILogger logger, int life, int mana, int column);
}
