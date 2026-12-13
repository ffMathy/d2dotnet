using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Survival;

// Moved verbatim from the SampleBot's Bot.Survival (Bot.Survival.cs) at stage 69 (step 5) of docs/architecture.md, with
// its comments: DrinkIfNeededAsync (with its Where labels: the repair, the mercenary, her potions), TopUpManaAsync,
// LeaveBelowLife and LeaveBelow; TendMercenary with its five fields is its part MercenaryTender (departure, and why: so
// the mercenary's potions are tested without the survival check's and the repairs' dependencies). What they asked of the
// bot is given to it: the reader, the clock, the reporter (Where), the repairs trip (TownTripCheck), the mercenary, the
// monsters near her, the survival check and the potion drinker, the fight near her (the AreaClearer, through a Func: it
// reaches back here through the fight), her (Player) and the act's map (the difficulty). Its lines go through ILogger in
// the same words. TopUpManaAsync keeps DateTime.UtcNow, as it compares with the drinker's times, which the survival check
// stamps with it.

/// <summary>
/// The upkeep in the field at each step: the repairs, the mercenary kept alive, and the survival check; and mana topped
/// up before something that needs a lot of it.
/// </summary>
public sealed partial class FieldUpkeep : IFieldUpkeep, IManaTopUp
{
    /// <summary>The life (percent) below which the bot leaves the game when monsters are about.</summary>
    public const int LeaveBelowLife = 25;

    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly IActivityReporter _reporter;
    private readonly TownTripCheck _townTrips;
    private readonly MercenaryTender _mercenary;
    private readonly MonsterQueries _monsters;
    private readonly SurvivalCheck _check;
    private readonly PotionDrinker _drinker;
    private readonly Func<AreaClearer> _clearer;
    private readonly Func<MainPlayer> _player;
    private readonly ActMapCache _actMap;
    private readonly ILogger _logger;

    /// <summary>The field's upkeep, reading the game through <paramref name="reader"/>.</summary>
    /// <param name="reader">The belt (a mana potion of a top-up).</param>
    /// <param name="clock">The waits.</param>
    /// <param name="reporter">Where in the checks she is (for the hang probe).</param>
    /// <param name="townTrips">The repairs trip when something worn breaks.</param>
    /// <param name="mercenary">The mercenary kept alive.</param>
    /// <param name="monsters">The monsters near her.</param>
    /// <param name="check">The survival check.</param>
    /// <param name="drinker">The mana potions of a top-up.</param>
    /// <param name="clearer">The fight with the monsters near her (made on first use).</param>
    /// <param name="player">Her, read anew.</param>
    /// <param name="actMap">The act's difficulty.</param>
    /// <param name="logger">Where its lines go.</param>
    public FieldUpkeep(GameReader reader, IGameClock clock, IActivityReporter reporter, TownTripCheck townTrips, MercenaryTender mercenary,
        MonsterQueries monsters, SurvivalCheck check, PotionDrinker drinker, Func<AreaClearer> clearer, Func<MainPlayer> player, ActMapCache actMap,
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
        ArgumentNullException.ThrowIfNull(clearer);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(actMap);
        (_reader, _clock, _reporter, _townTrips, _mercenary, _monsters) = (reader, clock, reporter, townTrips, mercenary, monsters);
        (_check, _drinker, _clearer, _player, _actMap) = (check, drinker, clearer, player, actMap);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>
    /// The life (percent) below which she leaves with monsters about, by difficulty: a quarter in Normal; more beyond, where
    /// the blows are harder (in Nightmare the Smith took her from 26% to dead before the next read, the Tower's archers
    /// from 48% to 2% in 5 s).
    /// </summary>
    public int LeaveBelow => _actMap.KnownAct?.Difficulty switch { Difficulty.Hell => 50, Difficulty.Nightmare => 40, _ => LeaveBelowLife };

    /// <summary>The repairs, the mercenary and the survival check, the check awaited.</summary>
    /// <param name="player">Her, as just read.</param>
    /// <param name="cancellationToken">Ends the check's waits early.</param>
    public async Task DrinkIfNeededAsync(MainPlayer player, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        var outer = _reporter.Where;
        _reporter.Where = $"{outer} / repair";
        _townTrips.RepairWhenBroken(player);
        _reporter.Where = $"{outer} / the mercenary";
        _mercenary.TendMercenary(player);
        _reporter.Where = $"{outer} / her potions";
        // Stage 25: the library's survival check decides (the policy, DrinkIfNeeded's old tree) and acts: a potion through
        // the PotionDrinker, a wait for mana, LowLife or NeedTown thrown (Bot.SurvivalCheck).
        await _check.CheckAsync(player, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Mana up to <paramref name="percent"/> before something that needs a lot of it (the teleports of Mephisto's moat
    /// trick): mana potions drunk 3 seconds apart (belt, else inventory), else waited for while no monster is within 15;
    /// up to 30 seconds. True when it got there.
    /// </summary>
    /// <param name="percent">The mana (percent) wanted.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<bool> TopUpManaAsync(int percent, CancellationToken cancellationToken = default)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (DateTime.UtcNow < deadline && (_player().ManaPercent ?? 100) < percent)
        {
            var player = _player();
            await DrinkIfNeededAsync(player, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (_monsters.Enemies(player.Position, 15).Any())
                await _clearer().FightNearbyAsync(15, cancellationToken: cancellationToken).ConfigureAwait(false);
            else if (DateTime.UtcNow - _drinker.LastMana >= TimeSpan.FromSeconds(3))
            {
                _drinker.ManaAsked(DateTime.UtcNow);
                if (_reader.ReadInventory().Belt.FindPotion(PotionType.Mana) is { } potion)
                {
                    Log(_logger, $"Mana {player.ManaPercent}%: a mana potion from belt column {potion.Position.X + 1}, for what comes.");
                    _drinker.DrinkFromBelt(potion);
                }
                else if (await _drinker.DrinkFromInventoryAsync(PotionType.Mana, cancellationToken: cancellationToken).ConfigureAwait(false))
                    Log(_logger, $"Mana {player.ManaPercent}%: a mana potion from the inventory, for what comes.");
            }

            await _clock.DelayAsync(TimeSpan.FromMilliseconds(300), "TopUpMana", cancellationToken).ConfigureAwait(false);
        }

        return (_player().ManaPercent ?? 100) >= percent;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
