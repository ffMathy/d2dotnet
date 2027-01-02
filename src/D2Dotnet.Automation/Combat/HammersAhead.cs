using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Throws hammers where monsters are about to come out (Baal's waves), one after the other until they are there: each flies round the character for near five seconds, so they come out
/// into all of those thrown meanwhile.
/// </summary>
// (The user, 2 January 2027: hammers stacked up some time before the waves come, where they come out. Icy Veins' Blessed Hammer guide calls it a minefield of hammers, cast before the monsters come:
// icy-veins.com/d2/blessed-hammer-paladin-hammerdin-build. missiles.txt: blessedhammer lives 120 frames.)
public sealed class HammersAhead
{
    // So near the spot the hammers pass over it: their first turn goes some four off.
    private const double Beside = 4;

    // The caps on one round of it, for monsters that do not come: so long, and never below half of their mana, which the fight needs. (The game does not tell when a wave comes but a second before.)
    private static readonly TimeSpan AtMost = TimeSpan.FromSeconds(14);

    private readonly HeartbeatPlayer _player;
    private readonly SkillMana _mana;
    private readonly ISkillCaster _caster;
    private readonly SkillCast _cast;
    private readonly IScreenAim _aim;
    private readonly IGameInput _input;
    private readonly IGameClock _clock;
    private readonly ICharacterProfileProvider _profiles;
    private readonly StepScope _steps;
    private readonly ILogger _logger;

    /// <summary>Throws from the left button, their aura held on the right one.</summary>
    /// <param name="player">The character.</param>
    /// <param name="mana">What a hammer costs.</param>
    /// <param name="caster">Puts the hammers on the left button.</param>
    /// <param name="cast">Holds the aura.</param>
    /// <param name="aim">Where a click goes.</param>
    /// <param name="input">The clicks.</param>
    /// <param name="clock">The waits between them.</param>
    /// <param name="profiles">Whether the character fights with hammers, and under which aura.</param>
    /// <param name="steps">The step told.</param>
    /// <param name="logger">The log lines.</param>
    public HammersAhead(HeartbeatPlayer player, SkillMana mana, ISkillCaster caster, SkillCast cast, IScreenAim aim, IGameInput input, IGameClock clock, ICharacterProfileProvider profiles,
        StepScope steps, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(caster);
        ArgumentNullException.ThrowIfNull(cast);
        ArgumentNullException.ThrowIfNull(aim);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(steps);
        (_player, _mana, _caster, _cast, _aim, _input, _clock, _profiles, _steps) = (player, mana, caster, cast, aim, input, clock, profiles, steps);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>Whether the character fights with hammers and has the mana to throw some ahead.</summary>
    public bool CanThrow => Hammers(_player.Player());

    /// <summary>Throws hammers until <paramref name="until"/>; false when none went (no hammers, too far off, too little mana).</summary>
    /// <param name="at">Where they will come: the character stands there already.</param>
    /// <param name="why">What for, in a player's words.</param>
    /// <param name="until">They are there.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<bool> ThrowAsync(Point at, string why, Func<bool> until, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(until);
        var player = _player.Player();
        if (!Hammers(player) || player.Position.DistanceTo(at) > Beside
            || !await _caster.SelectLeftAsync(SkillId.BlessedHammer, SkillSelectTiming.InFight, "HammersAhead.Select", cancellationToken).ConfigureAwait(false))
            return false;
        await _steps.MarkAsync($"throwing hammers {why}", cancellationToken).ConfigureAwait(false);
        if (_profiles.For(player).AuraFor(player) is { } aura)
            await _cast.HoldAsync(player, aura, cancellationToken).ConfigureAwait(false);
        var (thrown, casting, began) = (0, false, _clock.Time.GetUtcNow());
        while (!until() && Hammers(player) && _clock.Time.GetUtcNow() - began < AtMost)
        {
            _aim.Aim(player.Position, at, 0);
            _input.ShiftLeftClick();
            // (A frame of the game between clicks: a click during a cast is ignored.)
            await _clock.DelayAsync(GameFrames.One, "HammersAhead", cancellationToken).ConfigureAwait(false);
            player = _player.Player();
            thrown += player.Mode == CastSign.Casting && !casting ? 1 : 0;
            casting = player.Mode == CastSign.Casting;
        }

        CombatLog.Line(_logger, $"Hammers thrown ahead for {(_clock.Time.GetUtcNow() - began).TotalSeconds:F1} s, {thrown} or more, {why}; mana {player.GetStat(StatId.Mana) ?? 0}.");
        return true;
    }

    private bool Hammers(MainPlayer player) =>
        _profiles.For(player) is { Style.Kind: CombatKind.Stationary } profile && profile.Skills.Attacks.Contains(SkillId.BlessedHammer)
        && player.Skills.TryGetValue(SkillId.BlessedHammer, out var points) && points.Learned > 0 && _mana.CanCast(player, SkillId.BlessedHammer, false)
        && player.GetStat(StatId.Mana) >= player.GetStat(StatId.MaxMana) / 2;
}
