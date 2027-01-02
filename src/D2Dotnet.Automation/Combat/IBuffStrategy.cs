using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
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

    /// <summary>The character is about to step out of a town, by their portal or a waypoint: what the game lets them cast there goes on first.</summary>
    LeavingTown,

    /// <summary>A run past what stands about begins or goes on: the buff meant for one is worn (<see cref="Characters.BuffSpec.ForRuns"/>).</summary>
    Running,

    /// <summary>Such a run in a level the character was driven out of on one before: the buffs of a fight stay on, the aura is that of the way.</summary>
    RunningOnGuard,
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
    /// for those that come at them. On a run past what stands about it is held whoever is near.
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

    // The aura to hold now that is not their right skill: that of the way with nothing near, and on a run past whoever is near, else that of the fight.
    // (Of 274 readings at a heavy blow or low life over 34 runs not one had Vigor on, which is some 45 % of Aldren's speed: it went with the first of them within 12, and the run past Temple Guards and
    // Blood Lords in the Halls of Pain was caught up with by ten of them, none killed, and out of the game at 43 %; run4674 12:25:17-12:25:46, 2 January 2027.)
    private SkillId? AuraWanted(CharacterProfile profile, MainPlayer player, BuffMoment moment)
    {
        // (Before that of the way: the dead are taken with those that raise them farther off than this.)
        if (moment is not (BuffMoment.Running or BuffMoment.RunningOnGuard) && profile.RestAura is { } takes && FightAura.For(profile, player, Monsters, Bodies) == takes)
            return player.RightSkill == takes || !CanSelectNow(player, takes) ? null : takes;
        if (moment != BuffMoment.BeforeBoss && Monsters is { } monsters && TravelAuraOf(profile, player, s => CanSelectNow(player, s)) is { } travel
            && (moment is BuffMoment.Running or BuffMoment.RunningOnGuard || !monsters.Enemies(player.Position, TravelQuiet).Any()))
            return player.RightSkill == travel ? null : travel;
        return AuraDue(profile, player, s => CanSelectNow(player, s));
    }

    /// <summary>The bodies about them, for the aura after a fight (<see cref="CharacterProfile.RestAura"/>); none: it is not held.</summary>
    public GameReader? Bodies { get; init; }

    // Redemption's reach (skills.txt's aurarangecalc, 16 at every level); so many bodies are worth standing still for, at a chance each every two seconds
    // (its perdelay, 50 frames); below so much of their life or mana, and until so much of both.
    internal const int RestReach = 16, BodiesWorthIt = 4, RestLife = 75, RestMana = 40, RestedLife = 90, RestedMana = 60;

    // Three of its beats: what it has not taken by then it is let have without them.
    private static readonly TimeSpan LongestRest = TimeSpan.FromSeconds(6.5);

    private int BodiesAbout(Point at) =>
        Bodies is { } reader ? FightAura.About(reader, at) : 0;

    // The aura to rest with now: life or mana low, nobody near, and bodies enough about them.
    private SkillId? RestWanted(CharacterProfile profile, MainPlayer player) =>
        profile.RestAura is { } aura && !player.Area.IsTown() && (player.LifePercent < RestLife || player.ManaPercent < RestMana)
        && player.Skills.TryGetValue(aura, out var points) && points.Learned > 0 && CanSelectNow(player, aura)
        && Monsters?.Enemies(player.Position, TravelQuiet).Any() != true && BodiesAbout(player.Position) >= BodiesWorthIt ? aura : null;

    private async Task RestAsync(CharacterProfile profile, CancellationToken cancellationToken)
    {
        var before = _player.Player();
        if (RestWanted(profile, before) is not { } aura)
            return;
        var (name, bodies, start) = (SkillWords.Of(aura), BodiesAbout(before.Position), _time.GetUtcNow());
        await Steps.StepAsync($"holding {name} among {bodies} bodies", async ct =>
        {
            if (await _cast.HoldAsync(before, aura, ct).ConfigureAwait(false))
                await _clock.UntilAsync(() => _player.Player() is var now && (now.LifePercent >= RestedLife && now.ManaPercent >= RestedMana
                    || Monsters?.Enemies(now.Position, TravelQuiet).Any() == true || BodiesAbout(now.Position) == 0), LongestRest, "ProfileBuffs.Rest", ct).ConfigureAwait(false);
        }, "it gives life and mana for the dead about them", cancellationToken).ConfigureAwait(false);
        // (Not again among the same ones at the next step.)
        _notBefore[aura] = _time.GetUtcNow() + RetryAfter;
        var after = _player.Player();
        CombatLog.Line(_logger, $"{name} among {bodies} bodies for {(_time.GetUtcNow() - start).TotalSeconds:0.0} s: {BodiesAbout(after.Position)} left, life {before.LifePercent}% to {after.LifePercent}%, mana {before.ManaPercent}% to {after.ManaPercent}%.");
    }

    /// <summary>How long a cast's state is waited for.</summary>
    public static readonly TimeSpan TakeHold = TimeSpan.FromMilliseconds(600);

    /// <summary>How long a buff whose cast did not take is left before it is tried again.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(10);

    /// <summary>How long a cast of a skill lasts on them (<see cref="D2Dotnet.Data.SkillLengths"/>); null, or null for a skill: it is cast anew only once it is gone.</summary>
    public Func<MainPlayer, SkillId, TimeSpan?>? Lasts { get; init; }

    /// <summary>How long before its end a buff is cast anew on the way, a quarter of its length at most: Battle Orders takes 40 % of their life with it when it runs out.</summary>
    public static readonly TimeSpan RenewWithin = TimeSpan.FromSeconds(15);

    // When each buff cast here ends, and how long it lasts.
    private readonly Dictionary<SkillId, (DateTimeOffset At, TimeSpan Length)> _ends = [];

    // (Brakka's Battle Orders ran out in the Den of Evil, 1152 life down to 686, and was put back a moment later, run4145 04:38:55, 26 December
    // 2026. Before a boss from half its length on: nobody stops there to shout again. One past its end and still up was cast by the fight.)
    private bool RunsOut(BuffSpec buff, BuffMoment moment) =>
        buff.Soaks is null && _ends.TryGetValue(buff.Skill, out var end) && end.At - _time.GetUtcNow() is var left && left > TimeSpan.Zero && left <= RenewedWithin(end.Length, moment);

    /// <summary>How long before its end a buff that lasts <paramref name="length"/> is cast anew at <paramref name="moment"/>.</summary>
    // (In town from half its length on too: the cast costs nothing there, and the fight outside may be a boss's, begun at once on coming out of the portal. Kessra left town with 36 s of
    // their Fade, it ran out two seconds before Hephasto, at 5 % of its life, struck them from 88 % to 29 %, and the fight was lost; run4560 01:56:20-01:56:58, 31 December 2026.)
    internal static TimeSpan RenewedWithin(TimeSpan length, BuffMoment moment) =>
        moment is BuffMoment.BeforeBoss or BuffMoment.LeavingTown ? length / 2 : length / 4 < RenewWithin ? length / 4 : RenewWithin;

    /// <summary>Whether the game lets a skill be cast in a town (<see cref="D2Dotnet.Data.SkillTrait.InTown"/>); null: none is cast there.</summary>
    public Func<SkillId, bool>? CastInTown { get; init; }

    /// <summary>The part of a buff that soaks damage below which it is cast anew, on the way and before a boss.</summary>
    public const double WornBelow = 0.5;

    /// <summary>
    /// The buffs of <paramref name="profile"/> that are due on <paramref name="player"/>: from their level, a skill the character has,
    /// not on them or worn thin (<see cref="WornBelow"/>), out of town, and one the character can cast now (<paramref name="canCast"/>: its mana and its key).
    /// </summary>
    public static IReadOnlyList<BuffSpec> Due(CharacterProfile profile, MainPlayer player, Func<SkillId, bool> canCast) =>
        Due(profile, player, canCast, _ => false);

    internal static IReadOnlyList<BuffSpec> Due(CharacterProfile profile, MainPlayer player, Func<SkillId, bool> canCast, Func<BuffSpec, bool> runsOut, Func<SkillId, bool>? inTown = null,
        bool running = false)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(canCast);
        if (profile.Buffs.Count == 0 || player.Area.IsTown() && inTown is null)
            return [];
        // (Whichever of two that cannot stand together is not for now: that of the run while the character runs, the other else.)
        var forRun = running ? profile.Buffs.FirstOrDefault(b => b.ForRuns && b.IsReplacedFor(player) && player.Level >= b.From
            && player.Skills.TryGetValue(b.Skill, out var own) && own.Learned > 0 && (b.IsUpOn(player) || canCast(b.Skill))) : null;
        return profile.Buffs
            .Where(b => player.Level >= b.From && (forRun is null ? !b.IsReplacedFor(player) : b == forRun || !b.IsReplacedFor(player) && b.Skill != forRun.Until) && player.Skills.TryGetValue(b.Skill, out var points) && points.Learned > 0
                        && (!b.IsUpOn(player, WornBelow) || runsOut(b)) && canCast(b.Skill)
                        && (!player.Area.IsTown() || inTown?.Invoke(b.Skill) == true))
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
        return (profile.Buffs.Count > 0 && Due(profile, player, s => CanCastNow(player, s), b => RunsOut(b, BuffMoment.Lapsed)).Count > 0)
               || AuraWanted(profile, player, BuffMoment.Lapsed) is not null || RestWanted(profile, player) is not null;
    }

    /// <inheritdoc/>
    public async Task KeepUpAsync(BuffMoment moment, CancellationToken cancellationToken = default)
    {
        var player = _player.Player();
        var profile = _profiles.For(player);
        foreach (var buff in Due(profile, player, s => CanCastNow(player, s), b => RunsOut(b, moment), moment == BuffMoment.LeavingTown ? CastInTown : null, moment == BuffMoment.Running))
        {
            var name = SkillWords.Of(buff.Skill);
            var renewed = buff.IsUpOn(player, WornBelow);
            var why = moment switch
            {
                _ when renewed => $"{name} is about to run out",
                BuffMoment.Arrival => $"{name} is not on them, here in a new area",
                BuffMoment.BeforeBoss => $"{name} is not on them, and a boss is next",
                BuffMoment.Running => $"{name} is not on them, for a run past what stands about",
                BuffMoment.LeavingTown => $"{name} is not on them, and out of town monsters may stand at once",
                _ => $"{name} wore off",
            };
            // (As it is before the cast: Battle Command adds a level to the next one, not to itself.)
            var lasts = Lasts?.Invoke(_player.Player(), buff.Skill);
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
                if (lasts is { } length)
                    _ends[buff.Skill] = (_time.GetUtcNow() + length, length);
                else
                    _ends.Remove(buff.Skill);
                CombatLog.Line(_logger, $"{name} put on ({(renewed ? "it was about to run out" : Words(moment))}{(lasts is { } l ? $"; it lasts {l.TotalSeconds:0} s" : "")}).");
            }
            else
            {
                _notBefore[buff.Skill] = _time.GetUtcNow() + RetryAfter;
                CombatLog.Line(_logger, $"{name} cast ({Words(moment)}) but it did not show on them within {TakeHold.TotalMilliseconds:0} ms: not tried again for {RetryAfter.TotalSeconds:0} s.");
            }
        }

        if (moment is BuffMoment.Lapsed or BuffMoment.Arrival or BuffMoment.RunningOnGuard)
            await RestAsync(profile, cancellationToken).ConfigureAwait(false);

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
        BuffMoment.LeavingTown => "before leaving town",
        BuffMoment.Running or BuffMoment.RunningOnGuard => "for a run past what stands about",
        _ => "it had worn off",
    };
}
