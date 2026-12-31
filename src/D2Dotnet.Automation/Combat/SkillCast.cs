using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Stage 43 of the architecture's migration: one cast of a skill that is not the attack's burst (section 5.2's ISkillCaster
// CastAtSelfAsync, and a curse or a summon at a unit or a spot), for the new roles (ProfileBuffs, ProfileSummons, the
// immunity's curse, the traps). The same steps as the attack's burst: the skill made the right skill by its key
// (SkillTableAttack.Select's), a unit held as the game's hovered unit while the click goes (.claude/rules: units targeted
// through memory), the aim, a right click standing still, then the click's settle. Departure: a class here, not a member
// of ISkillCaster, as the aim and the hover were still the bot's then (the ILegacyAttack seam).
// (Stage 62: the casts are asynchronous, the select and the click's settle awaited, a token passed down.)
// (Stage 69, step 6: the ILegacyAttack seam retired: the aim and the height are the IScreenAim's, the hover the
// IUnitTargeter's Hold, the key that selected nothing the SkillKeyBinder's, as the bot forwarded them.)

/// <summary>One cast of a skill at themselves, a unit or a spot.</summary>
public sealed class SkillCast
{
    private readonly ISkillCaster _caster;
    private readonly IScreenAim _aim;
    private readonly IUnitTargeter _targeter;
    private readonly SkillKeyBinder _keys;
    private readonly IGameInput _input;
    private readonly IGameClock _clock;

    /// <summary>Casts through <paramref name="caster"/>'s keys, <paramref name="aim"/>'s aim, <paramref name="targeter"/>'s hover and <paramref name="input"/>'s clicks.</summary>
    /// <param name="caster">The skill made the right skill by its key.</param>
    /// <param name="aim">The aim, and the height above a monster's feet.</param>
    /// <param name="targeter">Holds the target as the game's hovered unit while the click goes.</param>
    /// <param name="keys">Binds the keys again when one did not select its skill.</param>
    /// <param name="input">The clicks.</param>
    /// <param name="clock">The click's settle.</param>
    public SkillCast(ISkillCaster caster, IScreenAim aim, IUnitTargeter targeter, SkillKeyBinder keys, IGameInput input, IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(caster);
        ArgumentNullException.ThrowIfNull(aim);
        ArgumentNullException.ThrowIfNull(targeter);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        (_caster, _aim, _targeter, _keys, _input, _clock) = (caster, aim, targeter, keys, input, clock);
    }

    /// <summary>Where a cast at a unit is aimed is told through it, when it is an attack (the overlay's lines to their targets); none: not told.</summary>
    public AttackAims? Aims { get; init; }

    /// <summary>
    /// Them, read afresh: a cast waits until the action the game finishes first (the cast before it, a hit recovery) is over, since a click in it is
    /// lost; none: clicked at once.
    /// </summary>
    public Func<MainPlayer>? Character { get; init; }

    /// <summary>The wait after the click: a click during a cast is ignored (the attack's burst's 40 ms plus 50 ms settle).</summary>
    public static readonly TimeSpan ClickSettle = TimeSpan.FromMilliseconds(90);

    // Cast during the Ancients' fight, Cloak of Shadows ends the game's process: https://almarsguides.com/computer/games/diablo2/quests/act5/5riteofpassage/ ("will crash the game").
    internal static bool CrashesTheGame(AreaId area, SkillId skill) => skill is SkillId.CloakOfShadows && area is AreaId.ArreatSummit;

    /// <summary>
    /// True when <paramref name="skill"/> is on a key, already the right skill, or lent a key by another (it can be cast). Never Cloak of Shadows on Arreat Summit, where it crashes the game.
    /// </summary>
    public bool CanSelect(MainPlayer player, SkillId skill)
    {
        ArgumentNullException.ThrowIfNull(player);
        return !CrashesTheGame(player.Area, skill) && (player.RightSkill == skill || _caster.KeyFor(skill) is not null || _keys.LenderFor(player, skill) is not null);
    }

    /// <summary>Casts <paramref name="skill"/> on themselves (a buff: aimed at their feet); false when it could not be selected.</summary>
    public Task<bool> AtSelfAsync(MainPlayer player, SkillId skill, string why, CancellationToken cancellationToken = default) =>
        AtSpotAsync(player, player.Position, skill, why, cancellationToken);

    /// <summary>Casts <paramref name="skill"/> at the ground at <paramref name="spot"/> (a summon, a trap); false when it could not be selected.</summary>
    public async Task<bool> AtSpotAsync(MainPlayer player, Point spot, SkillId skill, string why, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (!await SelectAsync(player, skill, cancellationToken).ConfigureAwait(false))
            return false;
        await HandsFreeAsync(why, cancellationToken).ConfigureAwait(false);
        _aim.Aim(player.Position, spot, 0);
        _input.RightClickStandingStill();
        await _clock.DelayAsync(ClickSettle, why, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Casts <paramref name="skill"/> at <paramref name="target"/>, held as the game's hovered unit while the click goes (a
    /// curse); false when it could not be selected.
    /// </summary>
    public async Task<bool> AtUnitAsync(MainPlayer player, Monster target, SkillId skill, string why, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        if (!await SelectAsync(player, skill, cancellationToken).ConfigureAwait(false))
            return false;
        await HandsFreeAsync(why, cancellationToken).ConfigureAwait(false);
        var height = _aim.AimHeightFor(target);
        Aims?.Aimed(skill, target.Position);
        using (SkillTableAttack.Hold(_targeter, target))
        {
            _aim.Aim(player.Position, target.Position, height);
            _input.RightClickStandingStill();
            await _clock.DelayAsync(ClickSettle, why, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>Casts <paramref name="skill"/> on a unit of the character's own, for a skill the game takes only with that unit under the cursor (Unsummon); false when it could not be selected.</summary>
    // (The click of AtUnitAsync, Shift held and sent the moment the unit is written in as hovered, was not taken: the character stood on with Unsummon in hand; run4595 14:09:43, 31 December 2026.)
    internal async Task<bool> OnOwnUnitAsync(MainPlayer player, Monster own, SkillId skill, string why, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(own);
        if (!await SelectAsync(player, skill, cancellationToken).ConfigureAwait(false))
            return false;
        await HandsFreeAsync(why, cancellationToken).ConfigureAwait(false);
        return await _targeter.InteractAsync(new UnitRef(UnitType.Monster, own.Id, own.Position), MouseButton.Right, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Makes <paramref name="skill"/> the right skill by its key, without a click (an aura, up while it is held there);
    /// false when it could not be selected. (Stage 44 of the architecture's migration.)
    /// </summary>
    public Task<bool> HoldAsync(MainPlayer player, SkillId skill, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        return SelectAsync(player, skill, cancellationToken);
    }

    // (58 times in 30 runs Bone Armor's click fell into the cast before it, 600 ms waited for an armour that never came: beside Diablo from
    // 100 % to 66 % of their life meanwhile, and dead a second later; run3927 15:56:51, 23 December 2026.)
    private async ValueTask HandsFreeAsync(string why, CancellationToken cancellationToken)
    {
        if (Character is { } character)
            await _clock.UntilAsync(() => !character().IsInAction, GameFrames.LongestAction, why, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> SelectAsync(MainPlayer player, SkillId skill, CancellationToken cancellationToken)
    {
        if (!CanSelect(player, skill))
            return false;
        if (player.RightSkill != skill && _caster.KeyFor(skill) is null && !await _keys.LendAsync(player, skill, cancellationToken).ConfigureAwait(false))
            return false;
        // (SkillTableAttack.Select's: a key that selected something else rebinds the keys.)
        var selected = await _caster.SelectRightAsync(player, skill, SkillSelectTiming.InFight, "SkillCast.Select", cancellationToken).ConfigureAwait(false);
        if (selected is RightSkillSelection.NotSelected)
            await _keys.KeyFailedAsync(skill, cancellationToken: cancellationToken).ConfigureAwait(false);
        return selected is RightSkillSelection.Selected;
    }
}
