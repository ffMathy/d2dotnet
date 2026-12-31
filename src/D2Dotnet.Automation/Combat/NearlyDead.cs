using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Whether a boss is finished off from where the character stands, rather than stepped away from: their next casts, at most <see cref="Within"/>
/// of them (twice that for one that heals fast or stands beside a healer) and paid for by the mana they have, take what is left of its life, and the character is healthy enough to stand for them.
/// </summary>
// (Diablo at 10 %, 2 off Ysmira at 62 % life and 44 mana: three or four Fire Balls. The hop to 20 off took 24 of the mana, no cast followed, and Diablo's
// lightning took 40 % of their life on the walk after it: out of the game, five seals to open again; run4004 14:09:19-14:09:21, 24 December 2026.)
public sealed class NearlyDead
{
    /// <summary>How long the last casts may take.</summary>
    public static readonly TimeSpan Within = TimeSpan.FromSeconds(2);

    // How long they may take where the boss has its life back soon: let be for a step away, it is not nearly dead any more.
    // (Wyand Voidbringer beside another of the High Council, brought from 78 % to 17 % in 20 s: stepped away from for 3 s and one cast, 64 % then; run4583
    // 10:22:42-10:22:46, 31 December 2026. A cast took some 2.5 %: seven casts, 3.4 s.)
    private static readonly TimeSpan WithinWhereHealed = TimeSpan.FromSeconds(4);

    private readonly SkillOnTarget _damage;
    private readonly SkillMana _mana;
    private readonly ICharacterProfileProvider _profiles;
    private readonly TimeProvider _time;

    /// <summary>Weighs their attacks by <paramref name="damage"/> and their price by <paramref name="mana"/>.</summary>
    /// <param name="damage">What a cast takes off a monster, and what is left of it.</param>
    /// <param name="mana">What a cast costs.</param>
    /// <param name="profiles">The attacks the character plays.</param>
    /// <param name="clock">The time.</param>
    public NearlyDead(SkillOnTarget damage, SkillMana mana, ICharacterProfileProvider profiles, IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(damage);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(clock);
        (_damage, _mana, _profiles, _time) = (damage, mana, profiles, clock.Time);
    }

    /// <summary>Their life as the character has really lost it of late (null: only the life left counts).</summary>
    public VitalsHistory? Vitals { get; init; }

    /// <summary>True when <paramref name="boss"/> is finished off from here.</summary>
    /// <param name="player">Them, as just read.</param>
    /// <param name="boss">The boss beside them.</param>
    public bool Is(MainPlayer player, Monster boss)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(boss);
        return Steady(player, Vitals, _time.GetUtcNow().UtcDateTime) && ByDirectCasts(player, boss, _damage.HealsBack(boss) ? WithinWhereHealed : Within);
    }

    /// <summary>True when casts that fly straight at <paramref name="target"/> finish it within <see cref="Within"/>, however the character fares.</summary>
    /// <param name="player">Them, as just read.</param>
    /// <param name="target">The monster.</param>
    public bool ByDirectCasts(MainPlayer player, Monster target)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        return ByDirectCasts(player, target, Within);
    }

    private bool ByDirectCasts(MainPlayer player, Monster target, TimeSpan within)
    {
        if (_damage.LifeLeft(player, target) is not (> 0 and var left))
            return false;
        var mana = player.GetStat(StatId.Mana) ?? 0;
        var most = within.TotalSeconds * 25 / Math.Max(1, player.CastingFrames);
        return _profiles.For(player).AsPlayed(player).Skills.Played(s => player.Skills.TryGetValue(s, out var points) ? points.Learned : 0)
            // (Nor a trap: it goes up first, then shoots at its own pace, at whoever is nearest to it. Of 61 monsters "that die of what is on its way" beside which
            // Kessra, a Trap Assassin, stood, 24 were dead within the second and 23 never died of it, a champion Arach 3 off among them, striking; runs 4414 to 4421,
            // 29 December 2026.)
            .Where(s => _damage.CooldownOf(s) == TimeSpan.Zero && !TrapPlacement.IsTrap(s))
            .Any(s => _damage.DamageTo(player, s, target) is > 0 and var hit && Math.Ceiling(left / hit) is var casts && casts <= most && casts * _mana.ManaCostOf(player, s) <= mana);
    }

    /// <summary>
    /// Whether one more cast, with <paramref name="coming"/> points of damage on their way already, may kill <paramref name="target"/>; null when what the
    /// character's skills take off it is not known.
    /// </summary>
    /// <param name="player">Them, as just read.</param>
    /// <param name="target">The monster.</param>
    /// <param name="coming">What is on its way to it, in points (<see cref="ShotsInFlight.Expected"/>).</param>
    public bool? ByTheNextCast(MainPlayer player, Monster target, double coming)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        var played = _profiles.For(player).AsPlayed(player).Skills.Played(s => player.Skills.TryGetValue(s, out var points) ? points.Learned : 0)
            .Select(s => (Skill: s, Takes: _damage.DamageTo(player, s, target))).Where(s => s.Takes > 0 || _damage.IsKnown(player, s.Skill)).ToList();
        if (played.Count == 0 || _damage.LifeLeft(player, target) is not (> 0 and var left))
            return null;
        // (One that nothing of theirs hurts is not killed by a cast: Toorc Icefist, fire and cold immune and at the 47 % where Static Field ends in Hell, was hopped
        // away from some thirty times in a minute and a half; run4232 07:48:30-07:50:00, 27 December 2026.)
        // (Not a skill that cools down: what falls from the sky or bursts on the way strikes well after its cast, and counts among what is coming by then, with
        // the time to step out. Six hops in eight seconds from one of Hell's High Council at 43 %, not a cast between, for the whole Blizzard the next cast
        // could have been; run4228 06:27:22-06:27:30, 27 December 2026.)
        var next = played.Where(s => _damage.CooldownOf(s.Skill) == TimeSpan.Zero).Select(s => s.Takes).DefaultIfEmpty(0).Max();
        return left <= AtTheMost * (coming + next);
    }

    /// <summary>What <see cref="ByTheNextCast"/> goes by, for the log: the life left, what is coming and what the best cast takes.</summary>
    /// <param name="player">Them, as just read.</param>
    /// <param name="target">The monster.</param>
    /// <param name="coming">What is on its way to it, in points.</param>
    public string Weighed(MainPlayer player, Monster target, double coming)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        var best = _profiles.For(player).AsPlayed(player).Skills.Played(s => player.Skills.TryGetValue(s, out var points) ? points.Learned : 0)
            .Where(s => _damage.CooldownOf(s) == TimeSpan.Zero).Select(s => (Skill: s, Takes: _damage.DamageTo(player, s, target))).DefaultIfEmpty().MaxBy(s => s.Takes);
        return $"{_damage.LifeLeft(player, target):0} life left, {coming:0} coming, {best.Takes:0} by the next {best.Skill}";
    }

    // What a cast and the shots on their way take at the most, by their middle: a Fire Ball strays a fifth either way, and the life read is a percent.
    private const double AtTheMost = 1.5;

    /// <summary>Healthy enough to stand beside a boss for a cast: over half their life, and no great part of it lost a moment ago.</summary>
    internal static bool Steady(MainPlayer player, VitalsHistory? vitals, DateTime now) =>
        player.LifePercent is >= ShareOfABossFirst.LeastLife and var life
        && (vitals is null || vitals.HighestWithin(now, ShareOfABossFirst.Lately, life) - life < ShareOfABossFirst.MostLost);
}
