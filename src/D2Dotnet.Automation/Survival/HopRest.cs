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
    /// Waits for life and mana enough to hop on, drinking for it, while no monster is near; true when the character waited (what is
    /// round them is to be looked at again before the hop), false at once when there is nothing to wait for, or when the last
    /// wait left them short: the character hops on as the character is.
    /// </summary>
    /// <param name="hop">The blink the character travels by.</param>
    /// <param name="onFoot">
    /// A few steps on along the way, false when they got the character nowhere: taken instead of standing where only mana is
    /// waited for and no potion gives it, as it comes back as fast on the way (null: the character stands).
    /// </param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task<bool> RestBeforeHopAsync(SkillId hop, Func<CancellationToken, Task<bool>>? onFoot = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// The survival check between two hops, whatever is near: a potion, the way to town, or out of the game.
    /// </summary>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task CheckAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// The rest before a hop: past Normal, where the monsters at a landing kill in seconds, the character hops on only with the mana for
/// this hop and the one out of where it lands, and with most of their life.
/// </summary>
public sealed partial class HopRest : IHopRest
{
    /// <summary>The life (percent) below which the character heals before the character hops on.</summary>
    public const int LifeToHopOn = 65;

    // How long life or mana is given to rise before it is taken not to (a point of mana comes back in about a second at the
    // least; a potion's filling shows after 1.5 s at most).
    private static readonly TimeSpan Still = TimeSpan.FromSeconds(1.5), PotionShows = TimeSpan.FromSeconds(2);

    // No monster nearer than this while the character rests.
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
    private readonly IBeltRefill? _belt;
    private readonly ILogger _logger;

    // The life and the mana (points) at which a rest found them not to rise, with no potion for them: no rest is
    // taken for them again until they are well above it (a twentieth of all the character has: a point every two seconds, a ring's,
    // had them stand 1.5 s before each hop), or there is a potion (the same 20 s stood out before every hop).
    private double _lifeStill = -1;
    private double _manaStill = -1;

    // The last rest left them short: the next hop is made as the character is, what is round them looked at again first.
    private bool _onAsTheCharacterIs;

    /// <summary>The rest before a hop.</summary>
    /// <param name="player">Them, read anew.</param>
    /// <param name="monsters">The monsters near them.</param>
    /// <param name="mana">What a hop costs.</param>
    /// <param name="reader">The belt.</param>
    /// <param name="drinker">The mana potions.</param>
    /// <param name="upkeep">The survival check at each look (the healing potions).</param>
    /// <param name="acts">The difficulty.</param>
    /// <param name="field">Whether gold is being farmed, when no potion is drunk for this.</param>
    /// <param name="clock">The waits and the times.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="belt">The belt refilled from the inventory before a hop, nothing near; none: not between hops.</param>
    public HopRest(Func<MainPlayer> player, MonsterQueries monsters, SkillMana mana, GameReader reader, PotionDrinker drinker, IFieldUpkeep upkeep,
        IActMap acts, FieldMode field, IGameClock clock, ILogger<HopRest>? logger = null, IBeltRefill? belt = null)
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
        _belt = belt;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>In a level being cleared, done before each hop: their portal brought along (<see cref="Town.TownPortalService.BringPortalAlongAsync"/>).</summary>
    public Func<CancellationToken, Task>? BeforeHopInClearing { get; init; }

    /// <summary>What the monsters near are to them (null: any near ends a rest). With it, the character rests beside what is harmless.</summary>
    public IThreatAssessment? Threats { get; init; }

    /// <summary>
    /// True when the character is to fill up before the character hops on: less life than <see cref="LifeToHopOn"/>, or mana for this hop but
    /// not for two more out of where it lands.
    /// </summary>
    /// <param name="life">Their life, percent.</param>
    /// <param name="mana">Their mana, in points.</param>
    /// <param name="hopCost">What a hop costs, in points.</param>
    /// <param name="reserve">The mana no hop is cast with: kept for the fight.</param>
    /// <param name="most">
    /// Their mana when full, in points: no more than six tenths of it is waited for, unless the hop itself with
    /// its reserve needs more.
    /// </param>
    // (A mana potion works until the mana is full and no longer: with 111 mana, three hops of 24 and the 42 kept for the fight
    // were more than all of it, so a potion was drunk at 85% before every hop, 16 of its 300 points taken; fourteen went on the
    // way to the Countess and none was left for the fight there, run4013 17:59-18:01, 24 December 2026. Drunk lower, and hopped
    // on with while it works, one lasts for its whole five seconds of hops.)
    public static bool Wanted(int life, double mana, double hopCost, double reserve, double most = double.PositiveInfinity) =>
        life < LifeToHopOn || mana < Math.Min(Math.Min(reserve + 3 * hopCost, Math.Max(reserve + hopCost, most * ShareOfASmallPool)), most);

    // The share of all their mana that is enough to hop on with when three hops and the reserve are more than that.
    private const double ShareOfASmallPool = 0.6;

    /// <inheritdoc/>
    public Task CheckAsync(CancellationToken cancellationToken = default) => _upkeep.DrinkIfNeededAsync(_player(), cancellationToken);

    /// <inheritdoc/>
    public async Task<bool> RestBeforeHopAsync(SkillId hop, Func<CancellationToken, Task<bool>>? onFoot = null, CancellationToken cancellationToken = default)
    {
        if (BeforeHopInClearing is { } before && _field.Clearing)
            await before(cancellationToken).ConfigureAwait(false);
        if (_onAsTheCharacterIs)
        {
            _onAsTheCharacterIs = false;
            return false;
        }

        var me = _player();
        if (_field.NoPotions || _acts.KnownAct?.Difficulty is not (Difficulty.Nightmare or Difficulty.Hell) || Near(me))
            return false;
        // (Travelling by teleport the walk's own refill does not run: the character came to the Chaos Sanctuary's fights with 4 of 8 in
        // the belt and 17 potions in their pack. It asks for a row's room, eight seconds since the last, and nothing near.)
        if (_belt is not null)
        {
            await _belt.RefillBeltWhenQuietAsync(cancellationToken).ConfigureAwait(false);
            me = _player();
        }

        if (!ToWaitFor(me, hop) || Near(me))
            return false;
        // (Out of mana potions, 30 s stood out in three rests on the way to an altar already cleared round, walkable all the way; run4159
        // 10:05:10-10:05:41, 26 December 2026.)
        if (onFoot is not null && !(LifeShort(me) && _lifeStill < 0) && !PotionFor(PotionType.Mana, _drinker.LastMana)
            && await onFoot(cancellationToken).ConfigureAwait(false))
            return true;
        var started = Now();
        var deadline = started.AddSeconds(20);
        var (lifeRose, manaRose) = (started, started);
        var came = false;
        while (ToWaitFor(me, hop) && Now() is var now && now < deadline)
        {
            await _upkeep.DrinkIfNeededAsync(me, cancellationToken).ConfigureAwait(false);
            if (ManaShort(me, hop) && now - _drinker.LastMana >= TimeSpan.FromSeconds(3) && _reader.ReadInventory().Belt.FindPotion(PotionType.Mana) is { } potion)
            {
                _drinker.ManaAsked(now);
                _drinker.DrinkFromBelt(potion);
                Log(_logger, $"Mana {me.ManaPercent}%: drinking from belt column {potion.Position.X + 1} before the next hop, nothing near.");
            }

            // (Kept: the pace of the rest's looks and drinks; the loop's own test is what ends it, on their life, mana and what is near.)
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(100), "HopRest", cancellationToken).ConfigureAwait(false);
            var last = me;
            me = _player();
            came = me.Area != last.Area || Near(me);
            if (came)
                break;

            // What does not rise, with no potion for it, is not waited for: life comes back by a potion alone, without gear
            // for it.
            now = Now();
            if (LifeOf(me) > LifeOf(last) || PotionFor(PotionType.Healing, _drinker.LastHealing))
                lifeRose = now;
            if (ManaOf(me) > ManaOf(last) || PotionFor(PotionType.Mana, _drinker.LastMana))
                manaRose = now;
            if (now - lifeRose >= Still)
                _lifeStill = LifeOf(me);
            if (now - manaRose >= Still)
                _manaStill = ManaOf(me);
        }

        var filled = !LifeShort(me) && !ManaShort(me, hop);
        Log(_logger, $"{(filled ? "Filled up" : came ? "Broke off filling up" : "Nothing more to fill up with")} before the next hop: life {me.LifePercent}%, mana {me.ManaPercent}%, in {(Now() - started).TotalSeconds:F1} s.");
        // (Still short with the wait at its end, or nothing to drink: on all the same, once what came about them meanwhile and
        // where the hop lands are looked at again. The look before the wait is up to 20 s old.)
        _onAsTheCharacterIs = !filled && !came;
        return true;
    }

    // What there is a point in waiting for: short of it, and not found to stay where it is.
    private bool ToWaitFor(MainPlayer me, SkillId hop)
    {
        if (LifeOf(me) > _lifeStill + (me.GetStat(StatId.MaxLife) ?? 0) / 20 || PotionFor(PotionType.Healing, _drinker.LastHealing))
            _lifeStill = -1;
        if (ManaOf(me) > _manaStill + (me.GetStat(StatId.MaxMana) ?? 0) / 20 || PotionFor(PotionType.Mana, _drinker.LastMana))
            _manaStill = -1;
        return (LifeShort(me) && _lifeStill < 0) || (ManaShort(me, hop) && _manaStill < 0);
    }

    // One to drink, or one just drunk whose filling may not show yet.
    private bool PotionFor(PotionType type, DateTime drunk) =>
        Now() - drunk < PotionShows || _reader.ReadInventory().Belt.FindPotion(type) is not null;

    private static double LifeOf(MainPlayer me) => me.GetStat(StatId.Life) ?? 0;

    private static double ManaOf(MainPlayer me) => me.GetStat(StatId.Mana) ?? 0;

    private static bool LifeShort(MainPlayer me) => Wanted(me.LifePercent ?? 100, double.PositiveInfinity, 0, 0);

    private bool ManaShort(MainPlayer me, SkillId hop) =>
        Wanted(100, ManaOf(me), _mana.ManaCostOf(me, hop), _mana.MobilityReserveOf(me), me.GetStat(StatId.MaxMana) ?? double.PositiveInfinity);

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    private bool Near(MainPlayer me) => Threats.Disturbed(_monsters, me, ClearOf);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
