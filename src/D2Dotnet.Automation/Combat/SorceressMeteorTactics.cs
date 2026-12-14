using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 36 of docs/architecture.md: the Meteor of the SampleBot's ClassCombat (Combat.cs), moved verbatim with its
// comments: MeteorFits (the choice's rule, here Allows), MeteorOnHerself and MeteorAtMercenary (before the aim of each
// attack, here BeforeAttack), MeteorAt (ICombat.MeteorAt, the walk's Meteor where a teleport lands: here the IPackOpener),
// CastMeteor and MeteorBurning. The motion tracker is the attack's (SkillTableAttack.Motion), as ClassCombat held one for
// both. The times are the clock's (the system's in the bot, so the same as DateTime.UtcNow).
// (Stage 62: BeforeAttackAsync and OpenOnPackAsync, the Meteor's select and its wait for the cast awaited.)
// (Stage 69, step 6: the ILegacyAttack seam retired: the aim is the IScreenAim's, the key that selected nothing the
// SkillKeyBinder's, as the bot forwarded them.)
// Stage 69 (step 10) of docs/architecture.md: the ILegacyFight seam retired; whether she has a skill's mana is the
// SkillMana's CanCast (Bot.CanCast forwarded to it), the same call.

/// <summary>
/// The Sorceress's Meteor round the skill table's attack: at what stands still, at a pack standing still,
/// and at a pack where a teleport lands.
/// </summary>
public sealed class SorceressMeteorTactics : IAttackTactics, IAttackPreference, IPackOpener
{
    private readonly GameReader _reader;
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

    /// <summary>The Meteor's rules.</summary>
    /// <param name="reader">The missiles (a Meteor still burning) and the mercenary.</param>
    /// <param name="monsters">The monsters near her and their fire resistance.</param>
    /// <param name="player">Her, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="mana">Whether she has a skill's mana.</param>
    /// <param name="aim">The aim.</param>
    /// <param name="keys">Binds the keys again when one did not select its skill.</param>
    /// <param name="caster">The Meteor selected by its key.</param>
    /// <param name="input">The click.</param>
    /// <param name="clock">The wait for the cast, and the 3 s between Meteors.</param>
    /// <param name="motion">Where the monsters were seen lately (the attack's).</param>
    /// <param name="logger">The log lines.</param>
    public SorceressMeteorTactics(GameReader reader, MonsterQueries monsters, HeartbeatPlayer player, SkillMana mana, IScreenAim aim, SkillKeyBinder keys,
        ISkillCaster caster, IGameInput input, IGameClock clock, MonsterMotionTracker motion, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(aim);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(caster);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(motion);
        (_reader, _monsters, _player, _mana, _aim, _keys, _caster, _input, _clock, _time, _motion) =
            (reader, monsters, player, mana, aim, keys, caster, input, clock, clock.Time, motion);
        _logger = logger ?? NullLogger.Instance;
    }

    private DateTime Now() => _time.GetUtcNow().UtcDateTime;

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
    /// Meteor at one that has stood still for more than two seconds (it stands there when the Meteor comes down too) with at least two others it can burn within its blast (for fewer it is not worth its mana: the cheaper Fire
    /// Ball or Fire Bolt), and at one that raises the others, standing, with one of them in the line to it: a Meteor falls on it over
    /// their heads, a bolt or a ball bursts on the first of them.
    /// </remarks>
    public SkillId? Prefers(MainPlayer player, Monster target)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        if (Cooldowns?.FallingOn(SkillId.Meteor, target.Position, Blast) == true)
            return null; // (one is on its way down on it)
        if (_motion.StillFor(target) > LongStill && OthersInBlast(target) >= 2)
            return SkillId.Meteor;
        return _monsters.IsSummoner(target) && _motion.StillFor(target) > TimeSpan.FromMilliseconds(400)
               && MonsterQueries.InTheWay(player.Position, target, _monsters.Enemies(player.Position, RangedPositioning.CastRange + 5)) is not null
            ? SkillId.Meteor
            : null;
    }

    // How many others a Meteor on this one burns too.
    private int OthersInBlast(Monster target) =>
        _monsters.Enemies(target.Position, Blast).Count(m => m.Id != target.Id && _monsters.Resistance(m, StatId.FireResist) < 95);

    // How far from where it falls a Meteor counts as hitting, in subtiles.
    private const int Blast = 5;

    /// <summary>
    /// Meteor only at a pack standing still: three or more monsters within 5 of the target (it included), none of them
    /// moving much, or at a boss standing still. (It falls 2.4 s after the cast, where they were: monsters on the move walk out of it, and one
    /// alone is better hit by Fire Ball or Fire Bolt.)
    /// </summary>
    public bool MeteorFits(Monster? target)
    {
        if (target is null || MeteorBurning() || Cooldowns?.FallingOn(SkillId.Meteor, target.Position, Blast) == true)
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
    /// <remarks>Nothing: the Meteor at her own feet and on her mercenary's spot are the <see cref="CrowdBlast"/>'s.</remarks>
    public Task<bool> BeforeAttackAsync(MainPlayer player, CancellationToken cancellationToken = default) => Task.FromResult(false);

    /// <inheritdoc/>
    /// <remarks>A Meteor at the spot (a pack where a teleport would land), when she has it; false when none was cast.</remarks>
    public async Task<bool> OpenOnPackAsync(MainPlayer player, Point at, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (MeteorBurning() || Cooldowns?.Cooling(SkillId.Meteor) == true || !CanCast(player, SkillId.Meteor)
            || !player.Skills.TryGetValue(SkillId.Meteor, out var meteor) || meteor.Level < 10
            || (player.RightSkill != SkillId.Meteor && KeyFor(SkillId.Meteor) is null))
            return false;
        await CastMeteorAsync(player, at, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task CastMeteorAsync(MainPlayer player, Point at, CancellationToken cancellationToken)
    {
        Cooldowns?.Cast(SkillId.Meteor, at);
        await SkillTableAttack.SelectAsync(_caster, _keys, player, SkillId.Meteor, cancellationToken).ConfigureAwait(false);
        _aim.Aim(player.Position, at, 0);
        _input.RightClickStandingStill();
        // Until the cast is under way (at most 400 ms), so the next skill's key does not cut it short.
        var castBy = Now().AddMilliseconds(400);
        while (Now() < castBy && _player.Player().IsIdle)
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(15), "ClassCombat.CastMeteor", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A Meteor of hers still falling or burning on the ground (missiles.txt meteor, meteorcenter, meteorfire...; only
    /// hers offline): one at a time, the next cast when its fire is out.
    /// </summary>
    private bool MeteorBurning() =>
        _reader.ReadMissiles().Any(m => m.Name is { } name && name.StartsWith("meteor", StringComparison.OrdinalIgnoreCase));
}
