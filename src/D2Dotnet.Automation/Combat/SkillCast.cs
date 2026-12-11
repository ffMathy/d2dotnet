using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Stage 43 of docs/architecture.md: one cast of a skill that is not the attack's burst (section 5.2's ISkillCaster
// CastAtSelfAsync, and a curse or a summon at a unit or a spot), for the new roles (ProfileBuffs, ProfileSummons, the
// immunity's curse, the traps). The same steps as the attack's burst: the skill made the right skill by its key
// (SkillTableAttack.Select's), a unit held as the game's hovered unit while the click goes (CLAUDE.md: units targeted
// through memory), the aim, a right click standing still, then the click's settle. Departure: a class here, not a member
// of ISkillCaster, as the aim and the hover are still the bot's (the ILegacyAttack seam).

/// <summary>One cast of a skill at herself, a unit or a spot.</summary>
public sealed class SkillCast
{
    private readonly ISkillCaster _caster;
    private readonly ILegacyAttack _legacy;
    private readonly IGameInput _input;
    private readonly IGameClock _clock;

    /// <summary>Casts through <paramref name="caster"/>'s keys, <paramref name="legacy"/>'s aim and hover, and <paramref name="input"/>'s clicks.</summary>
    public SkillCast(ISkillCaster caster, ILegacyAttack legacy, IGameInput input, IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(caster);
        ArgumentNullException.ThrowIfNull(legacy);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        (_caster, _legacy, _input, _clock) = (caster, legacy, input, clock);
    }

    /// <summary>The wait after the click: a click during a cast is ignored (the attack's burst's 40 ms plus 50 ms settle).</summary>
    public static readonly TimeSpan ClickSettle = TimeSpan.FromMilliseconds(90);

    /// <summary>True when <paramref name="skill"/> is on a key, or already the right skill (it can be cast).</summary>
    public bool CanSelect(MainPlayer player, SkillId skill)
    {
        ArgumentNullException.ThrowIfNull(player);
        return player.RightSkill == skill || _caster.KeyFor(skill) is not null;
    }

    /// <summary>Casts <paramref name="skill"/> on herself (a buff: aimed at her feet); false when it could not be selected.</summary>
    public bool AtSelf(MainPlayer player, SkillId skill, string why) => AtSpot(player, player.Position, skill, why);

    /// <summary>Casts <paramref name="skill"/> at the ground at <paramref name="spot"/> (a summon, a trap); false when it could not be selected.</summary>
    public bool AtSpot(MainPlayer player, Point spot, SkillId skill, string why)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (!Select(player, skill))
            return false;
        _legacy.Aim(player.Position, spot, 0);
        _input.RightClickStandingStill();
        _clock.Sleep(ClickSettle, why);
        return true;
    }

    /// <summary>
    /// Casts <paramref name="skill"/> at <paramref name="target"/>, held as the game's hovered unit while the click goes (a
    /// curse); false when it could not be selected.
    /// </summary>
    public bool AtUnit(MainPlayer player, Monster target, SkillId skill, string why)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        if (!Select(player, skill))
            return false;
        var height = _legacy.AimHeightFor(target);
        using (_legacy.HoldHover(target.Id))
        {
            _legacy.Aim(player.Position, target.Position, height);
            _input.RightClickStandingStill();
            _clock.Sleep(ClickSettle, why);
        }

        return true;
    }

    /// <summary>
    /// Makes <paramref name="skill"/> the right skill by its key, without a click (an aura, up while it is held there);
    /// false when it could not be selected. (Stage 44 of docs/architecture.md.)
    /// </summary>
    public bool Hold(MainPlayer player, SkillId skill)
    {
        ArgumentNullException.ThrowIfNull(player);
        return Select(player, skill);
    }

    private bool Select(MainPlayer player, SkillId skill)
    {
        if (!CanSelect(player, skill))
            return false;
        // (SkillTableAttack.Select's: a key that selected something else rebinds the keys.)
        var selected = SyncBridge.Run(() => _caster.SelectRightAsync(player, skill, SkillSelectTiming.InFight, "SkillCast.Select"));
        if (selected is RightSkillSelection.NotSelected)
            _legacy.SkillKeyFailed(skill);
        return selected is RightSkillSelection.Selected;
    }
}
