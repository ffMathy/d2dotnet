using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 48 of the architecture's migration (.claude/rules/class-profiles.md): the Wind Druid's Hurricane. New: no build cast a buff in a fight
// before. Hurricane is a storm round them that lasts seconds (skills.txt's aurastate "hurricane") and costs much mana, so it
// is not one of ProfileBuffs' (cast on arrival and whenever it wears off on the way, where nothing is there to hurt): it is
// cast before an attack, when its state is missing. A hook of SkillTableAttack (IAttackTactics, first in the chain beside
// the Sorceress's Meteor and the Necromancer's Corpse Explosion; each does nothing for a build without its skill), as the
// corpse's was (stage 45's departure). The cast is not waited for (a wait in a fight is a stand): a cast whose state has
// not shown is not tried again for a moment, by which time the attack's burst has given it time to show.
// Stage 69 (step 10) of the architecture's migration: the ILegacyFight seam retired; whether the character has a skill's mana is the
// SkillMana's CanCast (Bot.CanCast forwarded to it), the same call.

/// <summary>
/// Casts the profile's <see cref="CharacterProfile.FightBuffs"/> on themselves before an attack when their state is missing
/// (the Druid's Hurricane), and one of their <see cref="CharacterProfile.Buffs"/> that soaks damage once nothing is left of it
/// (<see cref="BuffSpec.Soaks"/>: Bone Armor, Cyclone Armor) or that a fight is not fought without (<see cref="BuffSpec.InFight"/>: Battle Orders, Holy Shield).
/// </summary>
public sealed class FightBuffs : IAttackTactics
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly SkillMana _mana;
    private readonly SkillCast _cast;
    private readonly TimeProvider _time;
    private readonly IActivityReporter? _reporter;
    private readonly ICharacterProfileProvider _profiles;
    private readonly ILogger _logger;
    private readonly Dictionary<SkillId, DateTimeOffset> _notBefore = [];

    // When each buff was last seen up after its last cast, for the log alone: one cast again and again may be soaked up at once, or never
    // have come up, its cast broken off by a blow. (Cyclone Armor beside Duriel, every 2 to 3 s: run4079 09:56:58-09:57:06.)
    private readonly Dictionary<SkillId, DateTimeOffset> _seenUp = [];

    /// <summary>Casts the fight buffs of their profile through <paramref name="cast"/>.</summary>
    /// <param name="mana">Whether the character has a skill's mana.</param>
    /// <param name="cast">The cast on themselves.</param>
    /// <param name="time">The time a cast is not tried again before.</param>
    /// <param name="reporter">The step on the panel (none: not shown).</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="profiles">Their fight buffs (the built-in profiles when none is given).</param>
    public FightBuffs(SkillMana mana, SkillCast cast, TimeProvider time, IActivityReporter? reporter = null, ILogger? logger = null,
        ICharacterProfileProvider? profiles = null)
    {
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(cast);
        ArgumentNullException.ThrowIfNull(time);
        (_mana, _cast, _time, _reporter) = (mana, cast, time, reporter);
        _logger = logger ?? NullLogger.Instance;
        _profiles = profiles ?? CharacterProfileProvider.Default;
    }

    /// <summary>Whether what comes at the character is to be shot before it is there, so that no cast is spent on anything else (null: never).</summary>
    public Func<MainPlayer, bool>? EachShotCounts { get; init; }

    /// <summary>How long a cast is left before it is tried again while its state has not shown (an attack's burst and more).</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(2);

    // The part left of a buff that soaks damage at which it is cast anew in a fight.
    // (At nothing left it came too late: one breath of Diablo's lightning took the last of Cyclone Armor and half of the character's life with it. The cast takes half a
    // second and puts some 1,600 of what it soaks before them again at 24 points; run4396 02:51:12, 29 December 2026.)
    private const double WornThin = 1.0 / 3;

    /// <summary>
    /// The fight buff of <paramref name="profile"/> due on <paramref name="player"/>: the first from its level, of a skill
    /// the character has points in, its state missing, out of town, and one the character can cast now (<paramref name="canCast"/>: its mana and
    /// its key); null when none is.
    /// </summary>
    public static BuffSpec? Due(CharacterProfile profile, MainPlayer player, Func<SkillId, bool> canCast)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(canCast);
        if (player.Area.IsTown())
            return null;
        return profile.FightBuffs.Concat(profile.Buffs.Where(b => b.Soaks is not null || b.InFight)).FirstOrDefault(b => player.Level >= b.From && !b.IsReplacedFor(player) && player.Skills.TryGetValue(b.Skill, out var points)
                                                       && points.Learned > 0 && !b.IsUpOn(player, WornThin) && canCast(b.Skill));
    }

    /// <inheritdoc/>
    /// <remarks>Every skill of the table is allowed: a fight buff is not one of their attacks.</remarks>
    public bool Allows(SkillId skill, Monster? target) => true;

    /// <inheritdoc/>
    /// <remarks>The first fight buff due cast on themselves; the attack's own skill is selected again after it.</remarks>
    public Task<bool> BeforeAttackAsync(MainPlayer player, CancellationToken cancellationToken = default) => CastAsync(player, static _ => true, cancellationToken);

    /// <summary>One that soaks damage cast on themselves when it is due; true when it was cast.</summary>
    /// <param name="player">The character.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public Task<bool> RenewArmourAsync(MainPlayer player, CancellationToken cancellationToken = default) => CastAsync(player, static b => b.Soaks is not null, cancellationToken);

    /// <summary>Whether <see cref="RenewArmourAsync"/> would cast now: little is left of what soaks damage, or nothing, and the character can cast it.</summary>
    /// <param name="player">The character.</param>
    public bool IsArmourDue(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return EachShotCounts?.Invoke(player) != true && DueNow(_profiles.For(player), player, static b => b.Soaks is not null, _time.GetUtcNow()) is not null;
    }

    private BuffSpec? DueNow(CharacterProfile profile, MainPlayer player, Func<BuffSpec, bool> which, DateTimeOffset now) =>
        Due(profile, player, s => profile.FightBuffs.Concat(profile.Buffs).Any(b => b.Skill == s && which(b)) && (!_notBefore.TryGetValue(s, out var at) || now >= at)
                                  && _mana.CanCast(player, s, false) && _cast.CanSelect(player, s));

    private async Task<bool> CastAsync(MainPlayer player, Func<BuffSpec, bool> which, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(player);
        var profile = _profiles.For(player);
        // (Hurricane first, 0.4 s, with undead Stygian Dolls running up: the first shot at them was cast at 7, and three blew up beside the
        // character for 614 life; run4084 11:22:29, 25 December 2026.)
        if (EachShotCounts?.Invoke(player) == true)
            return false;
        var now = _time.GetUtcNow();
        foreach (var skill in _notBefore.Keys)
            if (profile.FightBuffs.Concat(profile.Buffs).Any(b => b.Skill == skill && b.IsUpOn(player)))
                _seenUp[skill] = now;
        if (DueNow(profile, player, which, now) is not { } buff)
            return false;
        var name = SkillWords.Of(buff.Skill);
        var last = _notBefore.TryGetValue(buff.Skill, out var retry) ? now - (retry - RetryAfter) : (TimeSpan?)null;
        var held = _seenUp.Remove(buff.Skill, out var seen) ? $"seen up until {(now - seen).TotalSeconds:F1} s ago" : "never seen up";
        _notBefore[buff.Skill] = now + RetryAfter;
        var cast = false;
        await Steps.StepAsync($"putting on {name}", async ct => cast = await _cast.AtSelfAsync(player, buff.Skill, "FightBuffs.BeforeAttack", ct).ConfigureAwait(false),
            $"{name} is not round them, and the fight is on", cancellationToken).ConfigureAwait(false);
        if (!cast)
            return false;
        CombatLog.Line(_logger, $"{name} cast as the fight is on{(last is { } ago && ago < RetryAfter * 5 ? $" (the last cast {ago.TotalSeconds:F1} s ago, {held})" : "")}.");
        return true;
    }
}
