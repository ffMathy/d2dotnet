using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 36 of the architecture's migration: the Meteor of the SampleBot's ClassCombat (Combat.cs), moved verbatim with its
// comments: MeteorFits (the choice's rule, here Allows), MeteorOnCharacter and MeteorAtMercenary (before the aim of each
// attack, here BeforeAttack), MeteorAt (ICombat.MeteorAt, the walk's Meteor where a teleport lands: here the IPackOpener),
// CastMeteor. The motion tracker is the attack's (SkillTableAttack.Motion), as ClassCombat held one for
// both. The times are the clock's (the system's in the bot, so the same as DateTime.UtcNow).
// (Stage 62: BeforeAttackAsync and OpenOnPackAsync, the Meteor's select and its wait for the cast awaited.)
// (Stage 69, step 6: the ILegacyAttack seam retired: the aim is the IScreenAim's, the key that selected nothing the
// SkillKeyBinder's, as the bot forwarded them.)
// Stage 69 (step 10) of the architecture's migration: the ILegacyFight seam retired; whether the character has a skill's mana is the
// SkillMana's CanCast (Bot.CanCast forwarded to it), the same call.

/// <summary>
/// The Sorceress's Meteor round the skill table's attack: at what stands still, at a pack standing still,
/// and at a pack where a teleport lands.
/// </summary>
public sealed class SorceressMeteorTactics : IAttackTactics, IAttackPreference, IPackOpener
{
    private readonly MonsterQueries _monsters;
    private readonly HeartbeatPlayer _player;
    private readonly SkillMana _mana;
    private readonly IScreenAim _aim;
    private readonly SkillKeyBinder _keys;
    private readonly ISkillCaster _caster;
    private readonly IGameInput _input;
    private readonly IGameClock _clock;
    private readonly TimeProvider _time;
    private readonly MonsterMotionTracker _motion;
    private readonly ILogger _logger;

    /// <summary>The game's waits between two casts, told of each Meteor of these rules (none: nobody is told).</summary>
    public SkillCooldowns? Cooldowns { get; init; }

    /// <summary>Where the game casts a Meteor at all (null: anywhere).</summary>
    public SpotLine? Line { get; init; }

    /// <summary>Where each cast is aimed is told through it (the overlay's lines to their targets); none: not told.</summary>
    public AttackAims? Aims { get; init; }

    /// <summary>The Meteor's rules.</summary>
    /// <param name="monsters">The monsters near them and their fire resistance.</param>
    /// <param name="player">Them, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="mana">Whether the character has a skill's mana.</param>
    /// <param name="aim">The aim.</param>
    /// <param name="keys">Binds the keys again when one did not select its skill.</param>
    /// <param name="caster">The Meteor selected by its key.</param>
    /// <param name="input">The click.</param>
    /// <param name="clock">The wait for the cast, and the 3 s between Meteors.</param>
    /// <param name="motion">Where the monsters were seen lately (the attack's).</param>
    /// <param name="logger">The log lines.</param>
    public SorceressMeteorTactics(MonsterQueries monsters, HeartbeatPlayer player, SkillMana mana, IScreenAim aim, SkillKeyBinder keys,
        ISkillCaster caster, IGameInput input, IGameClock clock, MonsterMotionTracker motion, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(aim);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(caster);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(motion);
        (_monsters, _player, _mana, _aim, _keys, _caster, _input, _clock, _time, _motion) =
            (monsters, player, mana, aim, keys, caster, input, clock, clock.Time, motion);
        _logger = logger ?? NullLogger.Instance;
    }

    private void Log(string line) => CombatLog.Line(_logger, line);

    private void Observe(IEnumerable<Monster> monsters) => _motion.Observe(monsters);

    // True when the monster has been seen for at least 0.4 s and has moved at most 2 subtiles in that time.
    private bool StandsStill(Monster monster) => _motion.StandsStill(monster);

    private bool CanCast(MainPlayer player, SkillId skill) => _mana.CanCast(player, skill, false);

    private int? KeyFor(SkillId skill) => _caster.KeyFor(skill);

    /// <inheritdoc/>
    /// <remarks>Meteor only where it fits (<see cref="MeteorFits"/>); every other skill is allowed.</remarks>
    public bool Allows(SkillId skill, Monster? target) => skill != SkillId.Meteor || MeteorFits(target);

    /// <summary>One that has not moved for longer than this gets a Meteor before a Fire Ball or Fire Bolt.</summary>
    public static readonly TimeSpan LongStill = TimeSpan.FromSeconds(2);

    /// <inheritdoc/>
    /// <remarks>
    /// Meteor at one that has stood still for more than two seconds (it stands there when the Meteor comes down too) that has more life left than a Meteor takes, or at least two others it can burn within its blast (else it is not worth
    /// its mana: the cheaper Fire Ball or Fire Bolt), and at one standing with another in the line to it, when it is one to kill first (it raises, heals or curses) or
    /// the one between takes no harm from fire: a Meteor falls on it over their heads, a bolt or a ball bursts on the first of them.
    /// </remarks>
    public SkillId? Prefers(MainPlayer player, Monster target)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        if (Cooldowns?.FallingOn(SkillId.Meteor, target.Position, Blast) == true)
            // (One is on its way down on it: another only at one that stands there and outlives them both. Ready again after 1.2 s, the Meteor waited for the last to land, 2.4 s,
            // each time: 39 s for an Oblivion Knight of Hell that never moved; run4293 01:27:44-01:28:22, 28 December 2026.)
            return _motion.StillFor(target) > LongStill && Damage is { } takes && takes.LifeLeft(player, target) is { } life
                   && takes.DamageTo(player, SkillId.Meteor, target) is > 0 and var each && life > 2 * each && player.ManaPercent >= ManaForTwo
                ? SkillId.Meteor : null;
        // (And at one alone that outlives a Meteor: for the weak a Fire Ball or two is cheaper, but four Fire Balls took 8 % off a Heirophant of Hell that stood for 8 s, which
        // killed the character meanwhile; run4217 04:15:13-04:15:20, 27 December 2026.)
        if (_motion.StillFor(target) > LongStill && (OthersInBlast(target) >= 2 || Outlives(player, target)))
            return SkillId.Meteor;
        // (Oblivion Knights behind Doom Knights, immune to fire: 15 fights given up for "one the character cannot hurt in the way" against 4 of them
        // killed, and their curses and bone spirits ended the tries at De Seis's seal; run4028, 24 December 2026.)
        return _motion.StillFor(target) > TimeSpan.FromMilliseconds(400)
               && MonsterQueries.InTheWay(player.Position, target, _monsters.Enemies(player.Position, RangedPositioning.CastRange + 5)) is { } between
               && (_monsters.KillFirstRank(target) > 0 || _monsters.Resistance(between, StatId.FireResist) >= Unburnt)
            ? SkillId.Meteor
            : null;
    }

    /// <summary>What a cast takes off a monster, and what is left of it (null: one alone gets no Meteor for its life).</summary>
    public SkillOnTarget? Damage { get; init; }

    private bool Outlives(MainPlayer player, Monster target) =>
        Damage?.LifeLeft(player, target) is { } left && Damage.DamageTo(player, SkillId.Meteor, target) is > 0 and var hit && (left > hit || !SoonByOthers(player, target, left));

    // Whether what flies straight at it has it dead before a Meteor would come down, what it heals meanwhile counted.
    // (At 11 % life, a Meteor's worth, an Oblivion Knight of Hell got twelve Fire Balls of 90 in 10 s while it healed 76 a second; run4293 01:28:11-01:28:22, 28 December 2026.)
    private bool SoonByOthers(MainPlayer player, Monster target, double left)
    {
        if (Damage is not { } damage)
            return true;
        var cast = player.CastingFrames / 25.0;
        var hit = player.Skills.Where(s => s.Value.Learned > 0 && damage.FamilyOf(s.Key) == SkillFamily.Flying && damage.CooldownOf(s.Key) == TimeSpan.Zero && _mana.CanCast(player, s.Key, false))
            .Select(s => damage.DamageTo(player, s.Key, target)).DefaultIfEmpty(0).Max() - damage.HealsPerSecond(player, target) * cast;
        return hit > 0 && Math.Ceiling(left / hit) * cast <= SkillCooldowns.FallOf(SkillId.Meteor).TotalSeconds;
    }

    // The mana, in hundredths, from which a second Meteor goes after the first.
    private const int ManaForTwo = 40;

    // How many others a Meteor on this one burns too.
    private int OthersInBlast(Monster target) =>
        _monsters.Enemies(target.Position, Blast).Count(m => m.Id != target.Id && _monsters.Resistance(m, StatId.FireResist) < Unburnt);

    // The fire resistance from which a monster hardly burns at all, or not.
    private const int Unburnt = 95;

    // How far from where it falls a Meteor counts as hitting, in subtiles.
    private const int Blast = 5;

    /// <summary>
    /// Meteor only at a pack standing still: three or more monsters within 5 of the target (it included), none of them
    /// moving much, or at a boss standing still. (It falls 2.4 s after the cast, where they were: monsters on the move walk out of it, and one
    /// alone is better hit by Fire Ball or Fire Bolt.)
    /// </summary>
    public bool MeteorFits(Monster? target)
    {
        if (target is null || Cooldowns?.FallingOn(SkillId.Meteor, target.Position, Blast) == true)
            return false;
        var pack = _monsters.Enemies(target.Position, Blast).ToList();
        if (pack.All(m => m.Id != target.Id))
            pack.Add(target);
        Observe(pack);
        // A boss standing still (Diablo casting, Mephisto in place) is a pack of its own: its life is worth the delay.
        if (target.Type is MonsterType.Unique or MonsterType.SuperUnique && StandsStill(target))
            return true;
        return pack.Count >= 3 && pack.All(StandsStill);
    }

    /// <inheritdoc/>
    /// <remarks>Nothing: the Meteor at their own feet and on their mercenary's spot are the <see cref="CrowdBlast"/>'s.</remarks>
    public Task<bool> BeforeAttackAsync(MainPlayer player, CancellationToken cancellationToken = default) => Task.FromResult(false);

    /// <inheritdoc/>
    /// <remarks>A Meteor at the spot (a pack where a teleport would land), when the character has it; false when none was cast.</remarks>
    public async Task<bool> OpenOnPackAsync(MainPlayer player, Point at, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (Cooldowns?.Cooling(SkillId.Meteor) == true || Cooldowns?.FallingOn(SkillId.Meteor, at, Blast) == true || Line?.Open(SkillId.Meteor, player.Position, at) == false || !CanCast(player, SkillId.Meteor)
            || !player.Skills.TryGetValue(SkillId.Meteor, out var meteor) || meteor.Learned < 10
            || (player.RightSkill != SkillId.Meteor && KeyFor(SkillId.Meteor) is null))
            return false;
        await CastMeteorAsync(player, at, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task CastMeteorAsync(MainPlayer player, Point at, CancellationToken cancellationToken)
    {
        await SkillTableAttack.SelectAsync(_caster, _keys, player, SkillId.Meteor, cancellationToken).ConfigureAwait(false);
        Aims?.Aimed(SkillId.Meteor, at);
        _aim.Aim(player.Position, at, 0);
        _input.RightClickStandingStill();
        // Until the cast is under way (at most 400 ms), so the next skill's key does not cut it short.
        // (Noted only then: a click the game did not take brings no Meteor down.)
        if (await _clock.UntilAsync(() => !_player.Player().IsIdle, TimeSpan.FromMilliseconds(400), "ClassCombat.CastMeteor", cancellationToken).ConfigureAwait(false))
            Cooldowns?.Cast(SkillId.Meteor, at);
    }
}
