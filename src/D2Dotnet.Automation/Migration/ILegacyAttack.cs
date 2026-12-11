using D2Dotnet.Game;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the class's attack (the SampleBot's ClassCombat, now
// Combat.SkillTableAttack with the Sorceress's Combat.SorceressMeteorTactics) moved at stage 36, before what it still asks
// of the SampleBot: the aim of a cast on the screen (Bot.Aim, the window's projection, and the height above a monster's
// feet: Bot.AimHeightFor without the hook, the window's own with it), the hover held on the target for a burst (the
// MemoryUnitTargeter's HoveredUnitOverride, which the Windows side holds), a skill's mana cost at her level of it
// (Bot.ManaCostOf, with the skills' table) and the skill key that did not select its skill (Bot.SkillKeyFailed, which
// binds the keys again). The SampleBot's Bot implements it; it goes when the last of these moves.

/// <summary>What the class's attack still borrows from the SampleBot's bot.</summary>
public interface ILegacyAttack
{
    /// <summary>Aims the next click at <paramref name="target"/> (pulled in when off the screen); where that is on the screen.</summary>
    (int X, int Y) Aim(Point player, Point target, int aimHeight);

    /// <summary>
    /// The height above its feet to aim at <paramref name="target"/>: found on the screen without the hook, the window's
    /// own with it (the cast goes at the hovered unit held, wherever the cursor is).
    /// </summary>
    int AimHeightFor(Monster target);

    /// <summary>Holds <paramref name="target"/> as the game's hovered unit until disposed; null without the hook.</summary>
    IDisposable? HoldHover(UnitId target);

    /// <summary>The skill's mana cost at her level of it (0 when unknown).</summary>
    double ManaCostOf(MainPlayer player, SkillId skill);

    /// <summary>A skill key that did not select its skill: the keys are read again and bound anew.</summary>
    Task SkillKeyFailedAsync(SkillId skill, CancellationToken cancellationToken = default);
}
