using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 43 of the architecture's migration (.claude/rules/roles-and-registration.md): the buffs kept up. New: nothing cast a buff before. ProfileBuffs
// casts each of the profile's BuffSpecs on themselves (SkillCast.AtSelf) when its state is missing, at their arrival in an
// area, before a boss, and when one lapsed (the Buffs interjection asks at each step of a walk). Departures, and why:
// synchronous like every step round it (stage 28's departure), so KeepUp, not KeepUpAsync; Wants beside it, for the
// interjection's question at each step without a cast. A cast whose state does not show is not tried again for 10
// seconds (a skill the game refuses where the character stands is not clicked at every step).
// (Stage 62: KeepUpAsync, as section 5.3 has it: the casts and the wait for the state awaited, a token passed down.)
// Stage 69 (step 10) of the architecture's migration: the ILegacyFight seam retired; whether the character has a skill's mana is the
// SkillMana's CanCast (Bot.CanCast forwarded to it), the same call.

/// <summary>When the buffs are looked at.</summary>
public enum BuffMoment
{
    /// <summary>The character arrived in an area.</summary>
    Arrival,

    /// <summary>A boss is next.</summary>
    BeforeBoss,

    /// <summary>One wore off on the way.</summary>
    Lapsed,
}

/// <summary>Keeps the profile's buffs up (Frozen Armor, Holy Shield, Bone Armor, Battle Orders...) by watching their states.</summary>
/// <remarks>
/// Default <see cref="ProfileBuffs"/>: the profile's buffs, cast when their state is missing. Register one of your
/// own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/CombatRoles.cs" region="IBuffStrategy"/></example>
public interface IBuffStrategy
{
    /// <summary>True when a buff is missing that the character can cast now.</summary>
    bool Wants(MainPlayer player);

    /// <summary>Casts each buff that is missing and can be cast now.</summary>
    Task KeepUpAsync(BuffMoment moment, CancellationToken cancellationToken = default);
}

/// <summary>The profile's buffs, each cast on themselves when its state is missing.</summary>
public sealed class ProfileBuffs : IBuffStrategy
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly HeartbeatPlayer _player;
    private readonly SkillMana _mana;
    private readonly SkillCast _cast;
    private readonly IGameClock _clock;
    private readonly TimeProvider _time;
    private readonly IActivityReporter? _reporter;
    private readonly ICharacterProfileProvider _profiles;
    private readonly ILogger _logger;
    private readonly Dictionary<SkillId, DateTimeOffset> _notBefore = [];

    /// <summary>Casts the buffs of their profile through <paramref name="cast"/>.</summary>
    /// <param name="player">Them, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="mana">Whether the character has a skill's mana.</param>
    /// <param name="cast">The casts on themselves.</param>
    /// <param name="clock">The wait for the state to show.</param>
    /// <param name="reporter">The step on the panel (none: not shown).</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="profiles">Their buffs (the built-in profiles when none is given).</param>
    public ProfileBuffs(HeartbeatPlayer player, SkillMana mana, SkillCast cast, IGameClock clock, IActivityReporter? reporter = null,
        ILogger? logger = null, ICharacterProfileProvider? profiles = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(cast);
        ArgumentNullException.ThrowIfNull(clock);
        (_player, _mana, _cast, _clock, _time, _reporter) = (player, mana, cast, clock, clock.Time, reporter);
        _logger = logger ?? NullLogger.Instance;
        _profiles = profiles ?? CharacterProfileProvider.Default;
    }

    /// <summary>The monsters near them, for the aura of the way (<see cref="CharacterProfile.TravelAura"/>); none: that of the fight is held.</summary>
    public MonsterQueries? Monsters { get; init; }

    /// <summary>
    /// How near (subtiles) an enemy ends the aura of the way: what the character attacks has the fight's aura by the attack itself; this is
    /// for those that come at them.
    /// </summary>
    public const int TravelQuiet = 12;

    /// <summary>
    /// The aura <paramref name="profile"/> holds on the way with no enemy near: its <see cref="CharacterProfile.TravelAura"/> once the
    /// character has points in it, out of town, and one they can select now; null when there is none, or it is held.
    /// </summary>
    public static SkillId? TravelAuraOf(CharacterProfile profile, MainPlayer player, Func<SkillId, bool> canSelect)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(canSelect);
        return profile.TravelAura is { } aura && !player.Area.IsTown() && player.Skills.TryGetValue(aura, out var points) && points.Learned > 0
            && canSelect(aura) ? aura : null;
    }

    // The aura to hold now that is not their right skill: that of the way with nothing near, else that of the fight.
    private SkillId? AuraWanted(CharacterProfile profile, MainPlayer player, BuffMoment moment)
    {
        if (moment != BuffMoment.BeforeBoss && Monsters is { } monsters && TravelAuraOf(profile, player, s => CanSelectNow(player, s)) is { } travel
            && !monsters.Enemies(player.Position, TravelQuiet).Any())
            return player.RightSkill == travel ? null : travel;
        return AuraDue(profile, player, s => CanSelectNow(player, s));
    }

    /// <summary>How long a cast's state is waited for.</summary>
    public static readonly TimeSpan TakeHold = TimeSpan.FromMilliseconds(600);

    /// <summary>How long a buff whose cast did not take is left before it is tried again.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(10);

    /// <summary>The part of a buff that soaks damage below which it is cast anew, on the way and before a boss.</summary>
    public const double WornBelow = 0.5;

    /// <summary>
    /// The buffs of <paramref name="profile"/> that are due on <paramref name="player"/>: from their level, a skill the character has,
    /// not on them or worn thin (<see cref="WornBelow"/>), out of town, and one the character can cast now (<paramref name="canCast"/>: its mana and its key).
    /// </summary>
    public static IReadOnlyList<BuffSpec> Due(CharacterProfile profile, MainPlayer player, Func<SkillId, bool> canCast)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(canCast);
        if (profile.Buffs.Count == 0 || player.Area.IsTown())
            return [];
        return profile.Buffs
            .Where(b => player.Level >= b.From && player.Skills.TryGetValue(b.Skill, out var points) && points.Learned > 0
                        && !b.IsUpOn(player, WornBelow) && canCast(b.Skill))
            .ToList();
    }

    /// <summary>
    /// The aura <paramref name="profile"/> holds that is not held on <paramref name="player"/>: the best the character has points in
    /// (<see cref="CharacterProfile.AuraFor"/>), out of town, not their right skill now, and one the character can select now
    /// (<paramref name="canSelect"/>: its key). Null when there is none to hold. (Stage 44 of the architecture's migration: a
    /// Paladin's aura is up only while it is the right skill, so it is held again after an attack took the button.)
    /// </summary>
    public static SkillId? AuraDue(CharacterProfile profile, MainPlayer player, Func<SkillId, bool> canSelect)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(canSelect);
        if (profile.Auras.Count == 0 || player.Area.IsTown())
            return null;
        return profile.AuraFor(player) is { } aura && player.RightSkill != aura && canSelect(aura) ? aura : null;
    }

    private bool CanSelectNow(MainPlayer player, SkillId skill) =>
        (!_notBefore.TryGetValue(skill, out var at) || _time.GetUtcNow() >= at) && _cast.CanSelect(player, skill);

    private bool CanCastNow(MainPlayer player, SkillId skill) =>
        (!_notBefore.TryGetValue(skill, out var at) || _time.GetUtcNow() >= at)
        && _mana.CanCast(player, skill, false) && _cast.CanSelect(player, skill);

    /// <inheritdoc/>
    public bool Wants(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var profile = _profiles.For(player);
        return (profile.Buffs.Count > 0 && Due(profile, player, s => CanCastNow(player, s)).Count > 0)
               || AuraWanted(profile, player, BuffMoment.Lapsed) is not null;
    }

    /// <inheritdoc/>
    public async Task KeepUpAsync(BuffMoment moment, CancellationToken cancellationToken = default)
    {
        var player = _player.Player();
        var profile = _profiles.For(player);
        foreach (var buff in Due(profile, player, s => CanCastNow(player, s)))
        {
            var name = SkillWords.Of(buff.Skill);
            var why = moment switch
            {
                BuffMoment.Arrival => $"{name} is not on them, here in a new area",
                BuffMoment.BeforeBoss => $"{name} is not on them, and a boss is next",
                _ => $"{name} wore off",
            };
            var cast = false;
            await Steps.StepAsync($"putting on {name}", async ct =>
            {
                if (cast = await _cast.AtSelfAsync(_player.Player(), buff.Skill, "ProfileBuffs.KeepUp", ct).ConfigureAwait(false))
                    await _clock.UntilAsync(() => buff.IsUpOn(_player.Player(), WornBelow), TakeHold, "ProfileBuffs.KeepUp", ct).ConfigureAwait(false);
            }, why, cancellationToken).ConfigureAwait(false);
            if (!cast)
                continue;
            var me = _player.Player();
            if (buff.IsUpOn(me, WornBelow))
            {
                CombatLog.Line(_logger, $"{name} put on ({Words(moment)}).");
            }
            else
            {
                _notBefore[buff.Skill] = _time.GetUtcNow() + RetryAfter;
                CombatLog.Line(_logger, $"{name} cast ({Words(moment)}) but it did not show on them within {TakeHold.TotalMilliseconds:0} ms: not tried again for {RetryAfter.TotalSeconds:0} s.");
            }
        }

        // (Stage 44: the aura held last, after the buffs' casts took the right button.)
        await HoldAuraAsync(profile, moment, cancellationToken).ConfigureAwait(false);
    }

    // The auras held so far, for one log line each (not at every pack, nor after every attack that took the button).
    private readonly HashSet<SkillId> _aurasHeld = [];

    private async Task HoldAuraAsync(CharacterProfile profile, BuffMoment moment, CancellationToken cancellationToken)
    {
        var me = _player.Player();
        if (AuraWanted(profile, me, moment) is not { } aura)
            return;
        var name = SkillWords.Of(aura);
        var held = false;
        await Steps.StepAsync($"holding {name}", async ct => held = await _cast.HoldAsync(me, aura, ct).ConfigureAwait(false),
            $"{name} is their aura, up only while it is their right skill", cancellationToken).ConfigureAwait(false);
        if (held)
        {
            if (_aurasHeld.Add(aura))
                CombatLog.Line(_logger, $"{name} held as their aura ({(moment == BuffMoment.Lapsed ? "it was off their right button" : Words(moment))}).");
        }
        else
        {
            _notBefore[aura] = _time.GetUtcNow() + RetryAfter;
            CombatLog.Line(_logger, $"{name} could not be made their right skill: not tried again for {RetryAfter.TotalSeconds:0} s.");
        }
    }

    private static string Words(BuffMoment moment) => moment switch
    {
        BuffMoment.Arrival => "on arrival",
        BuffMoment.BeforeBoss => "before the boss",
        _ => "it had worn off",
    };
}
