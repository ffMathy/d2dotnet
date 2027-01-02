using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Survival;

// Moved verbatim from the SampleBot's Bot.Survival (Bot.Survival.cs) at stage 69 (step 5) of the architecture's migration, with
// its comments: DrinkIfNeededAsync (with its Where labels: the repair, the mercenary, their potions), TopUpManaAsync,
// LeaveBelowLife and LeaveBelow (both gone since 2026-12-14: the survival policy decides alone); TendMercenary with its five fields is its part MercenaryTender (departure, and why: so
// the mercenary's potions are tested without the survival check's and the repairs' dependencies). What they asked of the
// bot is given to it: the reader, the clock, the reporter (Where), the repairs trip (TownTripCheck), the mercenary, the
// monsters near them, the survival check and the potion drinker, the fight near them (the AreaClearer, through a Func: it
// reaches back here through the fight), and them (Player). Its lines go through ILogger in
// the same words. TopUpManaAsync keeps DateTime.UtcNow, as it compares with the drinker's times, which the survival check
// stamps with it.

/// <summary>
/// The upkeep in the field at each step: the repairs, the mercenary kept alive, and the survival check; and mana topped
/// up before something that needs a lot of it.
/// </summary>
public sealed partial class FieldUpkeep : IFieldUpkeep, IManaTopUp
{
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly IActivityReporter _reporter;
    private readonly TownTripCheck _townTrips;
    private readonly MercenaryTender _mercenary;
    private readonly MonsterQueries _monsters;
    private readonly SurvivalCheck _check;
    private readonly PotionDrinker _drinker;
    private readonly Wolverine.IMessageBus _bus;
    private readonly Func<MainPlayer> _player;
    private readonly ILogger _logger;

    /// <summary>The field's upkeep, reading the game through <paramref name="reader"/>.</summary>
    /// <param name="reader">The belt (a mana potion of a top-up).</param>
    /// <param name="clock">The waits.</param>
    /// <param name="reporter">Where in the checks the character is (for the hang probe).</param>
    /// <param name="townTrips">The repairs trip when something worn breaks.</param>
    /// <param name="mercenary">The mercenary kept alive.</param>
    /// <param name="monsters">The monsters near them.</param>
    /// <param name="check">The survival check.</param>
    /// <param name="drinker">The mana potions of a top-up.</param>
    /// <param name="bus">The commands' bus: the fight with the monsters near them.</param>
    /// <param name="player">Them, read anew.</param>
    /// <param name="logger">Where its lines go.</param>
    public FieldUpkeep(GameReader reader, IGameClock clock, IActivityReporter reporter, TownTripCheck townTrips, MercenaryTender mercenary,
        MonsterQueries monsters, SurvivalCheck check, PotionDrinker drinker, Wolverine.IMessageBus bus, Func<MainPlayer> player,
        ILogger<FieldUpkeep>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(townTrips);
        ArgumentNullException.ThrowIfNull(mercenary);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(drinker);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(player);
        (_reader, _clock, _reporter, _townTrips, _mercenary, _monsters) = (reader, clock, reporter, townTrips, mercenary, monsters);
        (_check, _drinker, _bus, _player) = (check, drinker, bus, player);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The repairs, the mercenary and the survival check, the check awaited.</summary>
    /// <param name="player">Them, as just read.</param>
    /// <param name="cancellationToken">Ends the check's waits early.</param>
    public async Task DrinkIfNeededAsync(MainPlayer player, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        var outer = _reporter.Where;
        _reporter.Where = $"{outer} / repair";
        await TakeSpareThrowsAsync(player, cancellationToken).ConfigureAwait(false);
        _townTrips.RepairWhenBroken(player);
        _reporter.Where = $"{outer} / the mercenary";
        _mercenary.TendMercenary(player);
        _reporter.Where = $"{outer} / their potions";
        // Stage 25: the library's survival check decides (the policy, DrinkIfNeeded's old tree) and acts: a potion through
        // the PotionDrinker, a wait for mana, LowLife or NeedTown thrown (Bot.SurvivalCheck).
        await _check.CheckAsync(player, cancellationToken).ConfigureAwait(false);
        // Out of fire, poison or a storm the character stands in, whatever the character is doing: every step in the field comes by here (a cast of
        // a burst, a walk's step, a pick-up, a wait at a portal). Until 2026-12-14 only a fight's round asked.
        _reporter.Where = $"{outer} / the ground the character stands on";
        if (Hazards is { } hazards)
            await hazards().StepOutOfFireAsync(player, cancellationToken).ConfigureAwait(false);
        _reporter.Where = outer;
    }

    /// <summary>The throws left in their hands (0 to 1) and whether a fuller stack is carried; null: not looked at.</summary>
    public Func<(double Left, bool Spare)>? Throws { get; init; }

    private bool _takingThrows;
    private DateTimeOffset _nextThrows = DateTimeOffset.MinValue;

    // The spare stack in hand: at once when the last throw is gone, in a fight too, and from a quarter on while no monster is near.
    private async Task TakeSpareThrowsAsync(MainPlayer player, CancellationToken cancellationToken)
    {
        var now = _clock.Time.GetUtcNow();
        if (Throws is not { } throws || _takingThrows || now < _nextThrows || player.Area.IsTown() || throws() is not { Left: < WeaponSkills.AmmunitionLow, Spare: true } left
            || left.Left > 0 && _monsters.Enemies(player.Position, 20).Any())
            return;
        (_takingThrows, _nextThrows) = (true, now.AddSeconds(5));
        try
        {
            await _bus.InvokeAsync<bool>(new WearSpareThrows(), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _takingThrows = false;
        }
    }

    /// <summary>What the monsters near are to them (null: any near is fought before mana is waited for).</summary>
    public IThreatAssessment? Threats { get; init; }

    /// <summary>The dangerous ground stepped out of at each step (made on first use: it moves them, and a move comes back here); null: not looked at.</summary>
    public Func<HazardService>? Hazards { get; init; }

    /// <summary>
    /// Mana up to <paramref name="percent"/> before something that needs a lot of it (the teleports of Mephisto's moat
    /// trick): mana potions drunk from the belt 3 seconds apart, else waited for while no monster is within 15;
    /// up to 30 seconds. With no mana potion in the belt and more wanted than comes back by itself in that time, not waited
    /// for at all. True when it got there. The belt is filled from the bag first, while no monster is near: what comes is met with all
    /// the potions carried at hand.
    /// </summary>
    /// <param name="percent">The mana (percent) wanted.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<bool> TopUpManaAsync(int percent, CancellationToken cancellationToken = default)
    {
        // (Osmund met Diablo with one healing potion in the belt and nine in the bag, and was driven home 14 s later: the refill on the way
        // had found no quiet moment since the last seal; run3929 16:19:05-16:19:19, 23 December 2026.)
        if (!Threats.Disturbed(_monsters, _player(), 12))
            await _bus.InvokeAsync<int>(new RefillBelt(), cancellationToken).ConfigureAwait(false);
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline && (_player().ManaPercent ?? 100) < percent)
        {
            var player = _player();
            await DrinkIfNeededAsync(player, cancellationToken: cancellationToken).ConfigureAwait(false);
            var near = _monsters.Enemies(player.Position, 15).ToList();
            // (Monsters none of their attacks hurts do not go away: no waiting beside them. The Chaos Sanctuary's door, 2026-12-14
            // 12:05:37: 4 s stood for mana five steps from fifteen Doom Knights, immune to fire in Nightmare, not a shot fired;
            // the mercenary dead, then the character at 33%.)
            var stays = StaysForMana(near, m => _monsters.IsImmune(player, m));
            if (stays && Threats.Disturbed(_monsters, player, 15))
                await _bus.InvokeAsync(new Combat.ClearAround(15, Threats is null ? null : static _ => true), cancellationToken).ConfigureAwait(false);
            else if (DateTime.UtcNow - _drinker.LastMana >= TimeSpan.FromSeconds(3))
            {
                _drinker.ManaAsked(DateTime.UtcNow);
                DrinkForWhatComes(player);
            }

            if (!stays)
            {
                Log(_logger, $"Mana {player.ManaPercent}%, not waited for: {near.Count} monsters near that the character cannot hurt ({string.Join(", ", near.Select(m => m.Class).Distinct())}).");
                return false;
            }

            // (30 s stood at the Hellforge at 5 % for 50 with no potion left, and off to town for mana 35 s later: run3870
            // 19:46:31, 22 December 2026.)
            if (_reader.ReadInventory().Belt.FindPotion(PotionType.Mana) is null && _player() is { ManaPercent: { } mana } now
                && _reader.Database.GetTable("charstats") is not null && _reader.Database.ManaRecovery.TryGetValue(now.Class, out var whole)
                && !ComesBack(mana, percent, whole, now.GetStat(StatId.ManaRecoveryBonus) ?? 0, deadline - DateTime.UtcNow))
            {
                Log(_logger, $"Mana {mana}%, not waited for: no mana potion left, and it does not come back to {percent}% by itself in time.");
                return false;
            }

            // (Until their mana is up, a monster comes within 15 or a potion may be drunk again: the game's own signals, not slices
            // of 300 ms, each logged as "Slow: waiting for TopUpMana gave up", 21 in 7 s at the Chaos Sanctuary's door, run3830
            // 02:22:10-02:22:17, 22 December 2026.)
            var count = near.Count;
            var left = deadline - DateTime.UtcNow;
            var until = _reader.ReadInventory().Belt.FindPotion(PotionType.Mana) is null ? left
                : TimeSpan.FromSeconds(3) - (DateTime.UtcNow - _drinker.LastMana);
            if (until < TimeSpan.FromMilliseconds(50))
                until = TimeSpan.FromMilliseconds(50);
            await _clock.UntilAsync(() => (_player().ManaPercent ?? 100) >= percent || _monsters.Enemies(_player().Position, 15).Count() > count,
                until < left ? until : left, "TopUpMana", cancellationToken).ConfigureAwait(false);
        }

        return (_player().ManaPercent ?? 100) >= percent;
    }

    private bool DrinkForWhatComes(MainPlayer player)
    {
        if (_reader.ReadInventory().Belt.FindPotion(PotionType.Mana) is not { } potion)
            return false;
        Log(_logger, $"Mana {player.ManaPercent}%: a mana potion from belt column {potion.Position.X + 1}, for what comes.");
        _drinker.DrinkFromBelt(potion);
        return true;
    }

    /// <summary>A mana potion from the belt for what is about to come, with no wait for it, three seconds after the last at the soonest: true while one is at work, false when none is left.</summary>
    public bool DrinkManaAhead()
    {
        if (DateTime.UtcNow - _drinker.LastMana < TimeSpan.FromSeconds(3))
            return true;
        if (!DrinkForWhatComes(_player()))
            return false;
        _drinker.ManaAsked(DateTime.UtcNow);
        return true;
    }

    /// <summary>Whether the character stays where the character is for their mana: not beside monsters that none of their attacks hurts.</summary>
    /// <param name="near">The monsters near them.</param>
    /// <param name="immune">Whether none of their attacks hurts one.</param>
    public static bool StaysForMana(IReadOnlyList<Monster> near, Func<Monster, bool> immune) => !near.Any(immune);

    /// <summary>Whether mana gets from <paramref name="percent"/> to <paramref name="wanted"/> by itself within <paramref name="time"/>.</summary>
    /// <param name="percent">The mana now, percent.</param>
    /// <param name="wanted">The mana wanted, percent.</param>
    /// <param name="wholeSeconds">The seconds the class's mana takes from none to full (<see cref="Data.GameDatabase.ManaRecovery"/>).</param>
    /// <param name="bonus">What their gear and skills add to that, percent.</param>
    /// <param name="time">The time there is.</param>
    internal static bool ComesBack(int percent, int wanted, int wholeSeconds, int bonus, TimeSpan time) =>
        wholeSeconds <= 0 || percent + 100.0 / wholeSeconds * (100 + bonus) / 100 * time.TotalSeconds >= wanted;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
