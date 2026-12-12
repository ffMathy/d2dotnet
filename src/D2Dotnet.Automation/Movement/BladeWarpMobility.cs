using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Movement;

// Stage 50 of docs/architecture.md (sections 5.9 and 6.4): the Warlock's Blade Warp as a way of moving. New: nothing
// warped before. The skill (skills.txt's row 390, read from the installed game) throws a blade (missiles.txt's bladewarp:
// lobbed, 20 frames at a speed of 36, so about three quarters of a Fire Ball's 50 at 20) and warps her to where it lands,
// as a Teleport does to the spot clicked: so it is a Blink, cast as Teleport is (CastBlinkMobility), and the walk's hops,
// the curse's, the beam's and the kite's take it as they take Teleport. What is its own: it needs a melee weapon in her
// hand (requiresweapon, itypea1 mele: a dagger, a sword, a staff, not a bow), costs 15 mana at every level, and has a
// cooldown of 20 frames (localdelay: 0.8 s at 25 frames a second), waited out before a cast; the blade flies before she
// warps, so a cast that has not moved her is waited on longer than a teleport (1.3 s travelling, else 2 s). Whether the
// blade crosses a wall the map holds closed (a hidden wall, the moat) is unproven: it does not count as one that does, so
// the hidden walls and the moat are left to Teleport, and the walk hops along its own path, not the teleport path over
// walls. Below Teleport's score, so a character with both teleports.

/// <summary>
/// Blade Warp (a Warlock's, from level 18): a blade thrown at the spot, and she warps to where it lands. A blink cast as
/// Teleport is, with a melee weapon in her hand and the skill's cooldown between casts.
/// </summary>
public sealed class BladeWarpMobility : CastBlinkMobility
{
    private readonly Func<SkillId, bool> _weaponCasts;

    /// <summary>Blade Warp cast through <paramref name="caster"/>, the click through <paramref name="input"/>.</summary>
    /// <param name="player">Her, read afresh at a safe point.</param>
    /// <param name="mana">The mana rule of the casts.</param>
    /// <param name="skillKeys">The skill keys, bound again when a key did not select its skill.</param>
    /// <param name="aim">The aim at the window.</param>
    /// <param name="arrival">The first move after an arrival, logged once an area.</param>
    /// <param name="caster">Selects Blade Warp as the right skill by its key.</param>
    /// <param name="input">The aim and the right click.</param>
    /// <param name="reader">What was hovered when a cast went.</param>
    /// <param name="clock">The waits and the times.</param>
    /// <param name="timing">How long a cast's animation lasts.</param>
    /// <param name="weaponCasts">
    /// Whether the weapon in her hand casts a skill (<see cref="Items.WeaponSkills.CanCast(SkillId)"/>: Blade Warp needs a melee
    /// weapon); none: any weapon does.
    /// </param>
    /// <param name="logger">The log lines.</param>
    public BladeWarpMobility(HeartbeatPlayer player, SkillMana mana, SkillKeyBinder skillKeys, IScreenAim aim, AreaArrivalGuard arrival,
        ISkillCaster caster, IGameInput input, GameReader reader, IGameClock clock,
        CastTiming timing, Func<SkillId, bool>? weaponCasts = null, ILogger<BladeWarpMobility>? logger = null)
        : base(player, mana, skillKeys, aim, arrival, caster, input, reader, clock, timing, logger)
    {
        _weaponCasts = weaponCasts ?? (_ => true);
    }

    /// <summary>The skill's cooldown: skills.txt's localdelay of 20 frames, at 25 frames a second.</summary>
    public static readonly TimeSpan SkillCooldown = TimeSpan.FromMilliseconds(20 * 40);

    /// <inheritdoc/>
    public override SkillId Skill => SkillId.BladeWarp;

    /// <inheritdoc/>
    protected override string Name => "Blade Warp";

    /// <inheritdoc/>
    protected override string Moving => "warping";

    /// <inheritdoc/>
    protected override string Moved => "Warped";

    /// <inheritdoc/>
    public override TimeSpan Cooldown => SkillCooldown;

    /// <summary>False: whether the blade flies over a wall the map holds closed is unproven (Teleport's to cross).</summary>
    public override bool CanCrossHiddenWalls => false;

    /// <summary>The blade flies before she warps: 1.3 s travelling, else 2 s (Teleport's 0.8 and 1.5, and the flight's 0.8 at most).</summary>
    protected override TimeSpan MoveWait(bool quick) => TimeSpan.FromMilliseconds(quick ? 1300 : 2000);

    /// <summary>Out of town with Blade Warp, the mana for a cast and a melee weapon in her hand.</summary>
    public override bool CanUse(MoveContext context) => base.CanUse(context) && _weaponCasts(SkillId.BladeWarp);

    /// <summary>Blade Warp, the mana for a cast and a melee weapon in her hand (in a town too: asked ahead of a trip).</summary>
    public override bool Has(MainPlayer player) => base.Has(player) && _weaponCasts(SkillId.BladeWarp);

    /// <summary>Above the walk and a leap, below Teleport (which crosses walls and has no cooldown): 1.9.</summary>
    public override double Score(MoveContext context, Point to) => 1.9;
}
