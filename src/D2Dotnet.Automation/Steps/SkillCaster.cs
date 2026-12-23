using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Steps;

// Stage 20 of the architecture's migration: the select-and-cast that the SampleBot wrote three times, behind one role. From
// ClassCombat.Select and ClassCombat.KeyFor (Combat.cs:186-203, 351), the right skill made Teleport in Bot.TeleportTo
// (Bot.Teleport.cs, 1878-1942 of the old Bot.cs) and the key-or-click step of Bot.CastTownPortal (Bot.Portals.cs,
// 3480-3529 of the old Bot.cs), moved verbatim: the bot's input, key bindings, player and clock given to it. The two
// selections keep their own timings (SkillSelectTiming.InFight and .Travel). A key that selected nothing is told to the
// caller (RightSkillSelection.NotSelected), which logs it and rebinds as before (Bot.SkillKeyFailed), so the lines keep
// their order. Asynchronous from stage 60 (SelectRightAsync and PressOrCastAsync: the polls and waits awaited on the
// clock). The aim of a cast stays with the caller, which projects the world on the screen.
//
// One departure, and why: the polls read the time before the player (ClassCombat.Select read the player first), so in
// a fight's 150 ms the player is read once a poll instead of twice before the last 75 ms. The reads have no effect but
// the heartbeat's guards, which run as often as before within a few milliseconds.

/// <summary>What became of making a skill the right skill.</summary>
public enum RightSkillSelection
{
    /// <summary>It is the right skill (it was already, or its key made it so).</summary>
    Selected,

    /// <summary>It has no key: nothing was pressed.</summary>
    NoKey,

    /// <summary>Its key was pressed but the right skill is another: the game's hotkeys changed under the bot.</summary>
    NotSelected,
}

/// <summary>How long a skill key is given to make its skill the right skill, and when it is pressed again.</summary>
/// <param name="Window">How long the right skill is polled for (every 15 ms) after the first press.</param>
/// <param name="PressAgainAbove">The key is pressed again while more than this is left of the window...</param>
/// <param name="PressAgainBelow">...and less than this.</param>
/// <param name="FromPress">True when the window starts once the key is sent (else before it is sent).</param>
public readonly record struct SkillSelectTiming(TimeSpan Window, TimeSpan PressAgainAbove, TimeSpan PressAgainBelow, bool FromPress)
{
    /// <summary>
    /// In a fight (ClassCombat.Select): pressed until it is, polled every 15 ms for at most 150 ms, the key again at each
    /// poll of the last 75 ms.
    /// </summary>
    public static SkillSelectTiming InFight { get; } = new(TimeSpan.FromMilliseconds(150), TimeSpan.MinValue, TimeSpan.FromMilliseconds(75), FromPress: false);

    /// <summary>
    /// Travelling (Bot.TeleportTo): up to 500 ms from the press, the key again once in a while (300 to 330 ms left):
    /// one lost to a stun or a frame changed nothing.
    /// </summary>
    public static SkillSelectTiming Travel { get; } = new(TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(330), FromPress: true);
}

/// <summary>Selecting skills by their hotkeys, and casting them with the right mouse button.</summary>
/// <remarks>
/// Default <see cref="SkillCaster"/>. Register one of your own before <c>AddD2Automation</c>, and every consumer
/// takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/StepRoles.cs" region="ISkillCaster"/></example>
public interface ISkillCaster
{
    /// <summary>The virtual key that selects <paramref name="skill"/>, or null when no hotkey holds it or its hotkey has no key.</summary>
    int? KeyFor(SkillId skill);

    /// <summary>
    /// Makes <paramref name="skill"/> the right skill by its key, as <paramref name="timing"/> says. Nothing is pressed
    /// when it is the right skill already, as the game has it now, or when it has no key.
    /// </summary>
    /// <param name="player">The player as the caller read it, maybe a cast ago: its right skill is read again.</param>
    /// <param name="skill">The skill.</param>
    /// <param name="timing">How long the key is given.</param>
    /// <param name="why">The waits' reason, for the idle log (the method that selects).</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task<RightSkillSelection> SelectRightAsync(MainPlayer player, SkillId skill, SkillSelectTiming timing, string why,
        CancellationToken cancellationToken = default);

    /// <summary>True when the key of <paramref name="skill"/> puts it on the left button, so an aura can stay on the right one.</summary>
    bool OnLeft(SkillId skill) => false;

    /// <summary>
    /// Makes <paramref name="skill"/> the left skill by its key, for one bound to that button (<see cref="OnLeft"/>), as
    /// <paramref name="timing"/> says. True when it is.
    /// </summary>
    /// <param name="skill">The skill.</param>
    /// <param name="timing">How long the key is given.</param>
    /// <param name="why">The waits' reason, for the idle log (the method that selects).</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    Task<bool> SelectLeftAsync(SkillId skill, SkillSelectTiming timing, string why, CancellationToken cancellationToken = default) => Task.FromResult(false);

    /// <summary>
    /// One step of a cast spammed until it takes (Bot.CastTownPortal): the key when <paramref name="skill"/> is not the
    /// right skill (then 20 ms), else the aim and a right click (then 40 ms). True when the click went.
    /// </summary>
    /// <param name="player">The player as read just before (its right skill).</param>
    /// <param name="skill">The skill.</param>
    /// <param name="key">Its key (<see cref="KeyFor"/>).</param>
    /// <param name="aim">Puts the cursor where the cast goes.</param>
    /// <param name="why">The waits' reason, for the idle log.</param>
    /// <param name="cancellationToken">Ends the wait early.</param>
    Task<bool> PressOrCastAsync(MainPlayer player, SkillId skill, int key, Action aim, string why,
        CancellationToken cancellationToken = default);
}

/// <summary>The skill caster over the window-message input and the game's key bindings.</summary>
/// <param name="input">The input the keys and clicks go through.</param>
/// <param name="keys">The game's key bindings (the bot's cached read; read again after a rebind).</param>
/// <param name="readPlayer">Reads the player afresh (the bot's heartbeat read).</param>
/// <param name="clock">The waits.</param>
public sealed class SkillCaster(IGameInput input, Func<KeyBindings> keys, Func<MainPlayer> readPlayer, IGameClock clock) : ISkillCaster
{
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(15);

    /// <inheritdoc/>
    public int? KeyFor(SkillId skill) =>
        keys().Skills.FirstOrDefault(b => b.Skill == skill) is { Skill: not SkillId.None } binding ? binding.Keys.VirtualKey() : null;

    /// <inheritdoc/>
    public async Task<RightSkillSelection> SelectRightAsync(MainPlayer player, SkillId skill, SkillSelectTiming timing, string why,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        return await SelectAsync(skill, p => p.RightSkill, timing, why, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public bool OnLeft(SkillId skill) => keys().Skills.FirstOrDefault(b => b.Skill == skill) is { Skill: not SkillId.None, Left: true };

    /// <inheritdoc/>
    public async Task<bool> SelectLeftAsync(SkillId skill, SkillSelectTiming timing, string why, CancellationToken cancellationToken = default) =>
        OnLeft(skill) && await SelectAsync(skill, p => p.LeftSkill, timing, why, cancellationToken).ConfigureAwait(false) is RightSkillSelection.Selected;

    // The key pressed until the button it is for has the skill.
    private async Task<RightSkillSelection> SelectAsync(SkillId skill, Func<MainPlayer, SkillId?> button, SkillSelectTiming timing, string why,
        CancellationToken cancellationToken)
    {
        // (As the game has it now, not as the caller read the character: a Corpse Explosion cast in the same round had taken the right button,
        // Bone Spear counted as selected still, and two bursts of 1.5 s clicked the explosion at a living Diablo; run3931 16:42:12 and
        // 16:42:16, 23 December 2026.)
        if (button(readPlayer()) == skill)
            return RightSkillSelection.Selected;
        if (KeyFor(skill) is not { } key)
            return RightSkillSelection.NoKey;
        var until = timing.FromPress ? DateTimeOffset.MinValue : Now() + timing.Window;
        input.PressKey(key);
        if (timing.FromPress)
            until = Now() + timing.Window;
        while (Now() < until && button(readPlayer()) != skill)
        {
            await clock.DelayAsync(Poll, why, cancellationToken).ConfigureAwait(false);
            var left = until - Now();
            if (left > timing.PressAgainAbove && left < timing.PressAgainBelow && button(readPlayer()) != skill)
                input.PressKey(key);
        }

        // The key selected something else: the game's hotkeys changed under the bot (a new game loads the saved ones).
        return button(readPlayer()) == skill ? RightSkillSelection.Selected : RightSkillSelection.NotSelected;
    }

    /// <inheritdoc/>
    public async Task<bool> PressOrCastAsync(MainPlayer player, SkillId skill, int key, Action aim, string why,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(aim);
        if (player.RightSkill != skill)
        {
            input.PressKey(key);
            await clock.DelayAsync(TimeSpan.FromMilliseconds(20), why, cancellationToken).ConfigureAwait(false);
            return false;
        }

        aim();
        input.RightClick();
        // (A frame of the game before the caller looks again: a click during a cast is ignored, so none is wasted.)
        await clock.DelayAsync(GameFrames.One, why, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private DateTimeOffset Now() => clock.Time.GetUtcNow();
}
