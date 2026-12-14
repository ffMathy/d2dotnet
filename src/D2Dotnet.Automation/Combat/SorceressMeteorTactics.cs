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
/// The Sorceress's Meteor round the skill table's attack: only at a pack standing still, at her own feet when monsters
/// are at arm's length, at her mercenary's pack, and at a pack where a teleport lands.
/// </summary>
public sealed class SorceressMeteorTactics : IAttackTactics, IPackOpener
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

    private DateTime _lastSelfMeteor = DateTime.MinValue;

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
    /// Meteor at one that has stood still for more than two seconds (it stands there a second later too, when the Meteor
    /// falls), and at one that raises the others, standing, with one of them in the line to it: a Meteor falls on it over
    /// their heads, a bolt or a ball bursts on the first of them.
    /// </remarks>
    public SkillId? Prefers(MainPlayer player, Monster target)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        if (_motion.StillFor(target) > LongStill)
            return SkillId.Meteor;
        return _monsters.IsSummoner(target) && _motion.StillFor(target) > TimeSpan.FromMilliseconds(400)
               && MonsterQueries.InTheWay(player.Position, target, _monsters.Enemies(player.Position, RangedPositioning.CastRange + 5)) is not null
            ? SkillId.Meteor
            : null;
    }

    /// <summary>
    /// Meteor only at a pack standing still: three or more monsters within 5 of the target (it included), none of them
    /// moving much, or at a boss standing still. (It falls a second after the cast, where they were: monsters on the move walk out of it, and one
    /// alone is better hit by Fire Ball or Fire Bolt.)
    /// </summary>
    public bool MeteorFits(Monster? target)
    {
        if (target is null || MeteorBurning())
            return false;
        var pack = _monsters.Enemies(target.Position, 5).ToList();
        if (pack.All(m => m.Id != target.Id))
            pack.Add(target);
        Observe(pack);
        // A boss standing still (Diablo casting, Mephisto in place) is a pack of its own: its life is worth the delay.
        if (target.Type is MonsterType.Unique or MonsterType.SuperUnique && StandsStill(target))
            return true;
        return pack.Count >= 3 && pack.All(StandsStill);
    }

    /// <inheritdoc/>
    /// <remarks>A Meteor at her own feet, else at her mercenary's pack.</remarks>
    public async Task<bool> BeforeAttackAsync(MainPlayer player, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        return await MeteorOnHerselfAsync(player, cancellationToken).ConfigureAwait(false)
               || await MeteorAtMercenaryAsync(player, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Monsters at arm's length (within 3, one not resisting fire almost fully): a Meteor at her own feet, at most one
    /// every 3 s. Her own Meteor does not hurt her, and those hitting her stand where it lands a second later.
    /// </summary>
    private async Task<bool> MeteorOnHerselfAsync(MainPlayer player, CancellationToken cancellationToken)
    {
        if (Now() - _lastSelfMeteor < TimeSpan.FromSeconds(3)
            || MeteorBurning()
            || !CanCast(player, SkillId.Meteor)
            // Not at a point or two: a level 1 Meteor hurts next to nothing, and its long cast stood her still beside
            // Blood Lords in the Worldstone Keep (100% to 24% in two seconds, again and again).
            || !player.Skills.TryGetValue(SkillId.Meteor, out var meteor) || meteor.Level < 10
            // Not with a boss about: the fight steps away from those beside her instead (a Meteor's long cast beside a
            // Doom Knight, Infector of Souls on his way, was her last).
            || _monsters.Enemies(player.Position, 30).Any(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique)
            || (player.RightSkill != SkillId.Meteor && KeyFor(SkillId.Meteor) is null)
            || _monsters.Enemies(player.Position, 3).Where(m => _monsters.Resistance(m, StatId.FireResist) < 95).ToList() is not { Count: > 0 } close)
            return false;
        await CastMeteorAsync(player, player.Position, cancellationToken).ConfigureAwait(false);
        Log($"Meteor at her own feet: {string.Join(", ", close.Select(m => m.Class))} at arm's length.");
        return true;
    }

    /// <summary>
    /// A pack round her mercenary (three or more within 4 of him, not resisting fire almost fully, within 25 of her): a
    /// Meteor in their midst, as at her own feet (it does not hurt him). At most one every 3 s, shared with hers.
    /// </summary>
    private async Task<bool> MeteorAtMercenaryAsync(MainPlayer player, CancellationToken cancellationToken)
    {
        if (Now() - _lastSelfMeteor < TimeSpan.FromSeconds(3)
            || MeteorBurning()
            || !CanCast(player, SkillId.Meteor)
            || !player.Skills.TryGetValue(SkillId.Meteor, out var meteor) || meteor.Level < 10
            || (player.RightSkill != SkillId.Meteor && KeyFor(SkillId.Meteor) is null)
            || _reader.ReadMonsters().Where(m => m.IsMercenary && m.GetStat(StatId.Life) > 0 && m.Position.DistanceTo(player.Position) <= 25)
                .MinBy(m => m.Position.DistanceTo(player.Position)) is not { } mercenary
            || _monsters.Enemies(mercenary.Position, 4).Where(m => _monsters.Resistance(m, StatId.FireResist) < 95).ToList() is not { Count: >= 3 } pack)
            return false;
        var centre = new Point((int)Math.Round(pack.Average(m => m.Position.X)), (int)Math.Round(pack.Average(m => m.Position.Y)));
        await CastMeteorAsync(player, centre, cancellationToken).ConfigureAwait(false);
        Log($"Meteor at the mercenary's pack: {string.Join(", ", pack.Select(m => m.Class))} round him.");
        return true;
    }

    /// <inheritdoc/>
    /// <remarks>A Meteor at the spot (a pack where a teleport would land), when she has it; false when none was cast.</remarks>
    public async Task<bool> OpenOnPackAsync(MainPlayer player, Point at, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (MeteorBurning() || !CanCast(player, SkillId.Meteor)
            || !player.Skills.TryGetValue(SkillId.Meteor, out var meteor) || meteor.Level < 10
            || (player.RightSkill != SkillId.Meteor && KeyFor(SkillId.Meteor) is null))
            return false;
        await CastMeteorAsync(player, at, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task CastMeteorAsync(MainPlayer player, Point at, CancellationToken cancellationToken)
    {
        _lastSelfMeteor = Now();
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
