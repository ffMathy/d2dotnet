using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Survival;

/// <summary>Life and mana filled up where nothing is near, before the next hop of a trip by teleport.</summary>
/// <remarks>
/// Default <see cref="HopRest"/>. Register one of your own before <c>AddD2Automation</c>, and every consumer takes
/// it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SurvivalRoles.cs" region="IHopRest"/></example>
public interface IHopRest
{
    /// <summary>
    /// Waits for life and mana enough to hop on, drinking for it, while no monster is near; true when she waited (what is
    /// round her is to be looked at again before the hop), false at once when there is nothing to wait for.
    /// </summary>
    /// <param name="hop">The blink she travels by.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task<bool> RestBeforeHopAsync(SkillId hop, CancellationToken cancellationToken = default);

    /// <summary>
    /// The survival check between two hops, whatever is near: a potion, the way to town, or out of the game.
    /// </summary>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task CheckAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// The rest before a hop: past Normal, where the monsters at a landing kill in seconds, she hops on only with the mana for
/// this hop and the one out of where it lands, and with most of her life.
/// </summary>
public sealed partial class HopRest : IHopRest
{
    /// <summary>The life (percent) below which she heals before she hops on.</summary>
    public const int LifeToHopOn = 65;

    // No monster nearer than this while she rests.
    private const int ClearOf = 25;

    private readonly Func<MainPlayer> _player;
    private readonly MonsterQueries _monsters;
    private readonly SkillMana _mana;
    private readonly GameReader _reader;
    private readonly PotionDrinker _drinker;
    private readonly IFieldUpkeep _upkeep;
    private readonly IActMap _acts;
    private readonly FieldMode _field;
    private readonly IGameClock _clock;
    private readonly ILogger _logger;

    /// <summary>The rest before a hop.</summary>
    /// <param name="player">Her, read anew.</param>
    /// <param name="monsters">The monsters near her.</param>
    /// <param name="mana">What a hop costs.</param>
    /// <param name="reader">The belt.</param>
    /// <param name="drinker">The mana potions.</param>
    /// <param name="upkeep">The survival check at each look (the healing potions).</param>
    /// <param name="acts">The difficulty.</param>
    /// <param name="field">Whether gold is being farmed, when no potion is drunk for this.</param>
    /// <param name="clock">The waits and the times.</param>
    /// <param name="logger">The log lines.</param>
    public HopRest(Func<MainPlayer> player, MonsterQueries monsters, SkillMana mana, GameReader reader, PotionDrinker drinker, IFieldUpkeep upkeep,
        IActMap acts, FieldMode field, IGameClock clock, ILogger<HopRest>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(drinker);
        ArgumentNullException.ThrowIfNull(upkeep);
        ArgumentNullException.ThrowIfNull(acts);
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(clock);
        (_player, _monsters, _mana, _reader, _drinker, _upkeep, _acts, _field, _clock) =
            (player, monsters, mana, reader, drinker, upkeep, acts, field, clock);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>
    /// True when she is to fill up before she hops on: less life than <see cref="LifeToHopOn"/>, or mana for this hop but
    /// not for two more out of where it lands.
    /// </summary>
    /// <param name="life">Her life, percent.</param>
    /// <param name="mana">Her mana, in points.</param>
    /// <param name="hopCost">What a hop costs, in points.</param>
    /// <param name="reserve">The mana no hop is cast with: kept for the fight.</param>
    public static bool Wanted(int life, double mana, double hopCost, double reserve) => life < LifeToHopOn || mana < reserve + 3 * hopCost;

    /// <inheritdoc/>
    public Task CheckAsync(CancellationToken cancellationToken = default) => _upkeep.DrinkIfNeededAsync(_player(), cancellationToken);

    /// <inheritdoc/>
    public async Task<bool> RestBeforeHopAsync(SkillId hop, CancellationToken cancellationToken = default)
    {
        var me = _player();
        if (_field.NoPotions || _acts.KnownAct?.Difficulty is not (Difficulty.Nightmare or Difficulty.Hell) || !Short(me, hop) || Near(me))
            return false;
        var started = _clock.Time.GetUtcNow().UtcDateTime;
        var deadline = started.AddSeconds(20);
        while (Short(me, hop) && !Near(me) && _clock.Time.GetUtcNow().UtcDateTime is var now && now < deadline)
        {
            await _upkeep.DrinkIfNeededAsync(me, cancellationToken).ConfigureAwait(false);
            if ((me.GetStat(StatId.Mana) ?? 0) is var mana && Wanted(100, mana, _mana.ManaCostOf(me, hop), _mana.MobilityReserveOf(me)) && now - _drinker.LastMana >= TimeSpan.FromSeconds(3)
                && _reader.ReadInventory().Belt.FindPotion(PotionType.Mana) is { } potion)
            {
                _drinker.ManaAsked(now);
                _drinker.DrinkFromBelt(potion);
                Log(_logger, $"Mana {me.ManaPercent}%: drinking from belt column {potion.Position.X + 1} before the next hop, nothing near.");
            }

            await _clock.DelayAsync(TimeSpan.FromMilliseconds(100), "HopRest", cancellationToken).ConfigureAwait(false);
            var before = me;
            me = _player();
            if (me.Area != before.Area)
                break;
        }

        Log(_logger, $"Filled up before the next hop: life {me.LifePercent}%, mana {me.ManaPercent}%, in {(_clock.Time.GetUtcNow().UtcDateTime - started).TotalSeconds:F1} s.");
        // (Still short after it, with nothing to drink: on all the same.)
        return !Short(me, hop);
    }

    private bool Short(MainPlayer me, SkillId hop) => Wanted(me.LifePercent ?? 100, me.GetStat(StatId.Mana) ?? 0, _mana.ManaCostOf(me, hop), _mana.MobilityReserveOf(me));

    private bool Near(MainPlayer me) => _monsters.Enemies(me.Position, ClearOf).Any();

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
