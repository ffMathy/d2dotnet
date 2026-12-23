using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Combat;

// Stage 43 of the architecture's migration (.claude/rules/class-profiles.md): a melee build's swing. Today's melee is a bare left click and 250 ms
// (SkillTableAttack.Attack's staff, a caster's fallback), kept as it is for the builds whose melee is a fallback; a melee
// build swings through this instead: the target held as the game's hovered unit for the swing (.claude/rules: never aimed by
// screen position), the click not standing still so the game walks them into reach of it, the skill on the right button
// when the table chose one (Zeal, Bash), else the left one. Proven live on the Paladin first (stage 44).
// (Stage 62: the swings are asynchronous, SwingAsync, the select and the click's wait awaited, a token passed down.)
// (Stage 69, step 6: the ILegacyAttack seam retired: the aim and the height are the IScreenAim's, the hover the
// IUnitTargeter's Hold, the key that selected nothing the SkillKeyBinder's, as the bot forwarded them.)

/// <summary>A melee build's swings at one target: walks into reach and swings, the target held as the hovered unit.</summary>
public sealed class MeleeSwing
{
    private readonly GameReader _reader;
    private readonly HeartbeatPlayer _player;
    private readonly IScreenAim _aim;
    private readonly IUnitTargeter _targeter;
    private readonly SkillKeyBinder _keys;
    private readonly ISkillCaster _caster;
    private readonly IGameInput _input;
    private readonly IGameClock _clock;
    private readonly TimeProvider _time;

    /// <summary>Swings through <paramref name="input"/>, the target held by <paramref name="targeter"/>.</summary>
    /// <param name="reader">The target's life between swings.</param>
    /// <param name="player">Them, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="aim">The aim, and the height above a monster's feet.</param>
    /// <param name="targeter">Holds the target as the game's hovered unit for the round.</param>
    /// <param name="keys">Binds the keys again when one did not select its skill.</param>
    /// <param name="caster">The skill on the right button by its key.</param>
    /// <param name="input">The clicks.</param>
    /// <param name="clock">The waits.</param>
    public MeleeSwing(GameReader reader, HeartbeatPlayer player, IScreenAim aim, IUnitTargeter targeter, SkillKeyBinder keys,
        ISkillCaster caster, IGameInput input, IGameClock clock)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(aim);
        ArgumentNullException.ThrowIfNull(targeter);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(caster);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        (_reader, _player, _aim, _targeter, _keys, _caster, _input, _clock, _time) =
            (reader, player, aim, targeter, keys, caster, input, clock, clock.Time);
    }

    /// <summary>How long a round of swings lasts at most (the attack's burst's 0.9 s): the fight's checks between rounds.</summary>
    public static readonly TimeSpan Round = TimeSpan.FromMilliseconds(900);

    /// <summary>How often a swing is clicked again while the character stands (a click during a swing is ignored).</summary>
    public static readonly TimeSpan ClickEvery = TimeSpan.FromMilliseconds(120);

    /// <summary>The swings made in the last round.</summary>
    public int Swings { get; private set; }

    /// <summary>
    /// The attacks the game made in the last round: each time their mode turned to an attack (Attack1, Attack2, Throw or
    /// Kick). A slow weapon makes one or two in a round of six clicks.
    /// </summary>
    // (Clicks were counted as blows: "Swung at BurningDead for nothing: 6 clicks", their modes 7 1 7, two bolts of a Light
    // Crossbow at a 50% chance, both missed a quarter of the time; 496 such lines at Fallen, run3732-3742.)
    public int Attacks { get; private set; }

    /// <summary>
    /// What the last round saw, in words: their modes in it, how far off the target was at its start and end, and its life
    /// then and now. Read when a round took nothing off it.
    /// </summary>
    public string LastRound { get; private set; } = "";

    /// <summary>
    /// Swings at <paramref name="target"/> for a round: with <paramref name="skill"/> on the right button (made so by its
    /// key) or, without one, the left button; each click walks them into reach first. Ends when it dies or leaves, or the
    /// round is over. A skill whose key puts it on the left button (<see cref="ISkillCaster.OnLeft"/>) swings from there. With the
    /// left button, <paramref name="aura"/> is made the right skill first, so it is up while the character swings (a Paladin's
    /// Might or Holy Fire).
    /// </summary>
    public async Task SwingAsync(MainPlayer player, Monster target, SkillId? skill, SkillId? aura = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        // (A build that holds an aura has its attacks, the plain one too, on the left button, and the aura stays up on the right one.)
        var left = await _caster.SelectLeftAsync(skill ?? SkillId.AttackSkill, SkillSelectTiming.InFight, "MeleeSwing.Select", cancellationToken).ConfigureAwait(false);
        var right = !left && skill is { } chosen && await SelectAsync(player, chosen, cancellationToken).ConfigureAwait(false);
        if (!right && aura is { } auraSkill)
            await SelectAsync(player, auraSkill, cancellationToken).ConfigureAwait(false);
        var height = _aim.AimHeightFor(target);
        var deadline = _time.GetUtcNow().AddTicks(Round.Ticks);
        Swings = 0;
        Attacks = 0;
        // The target held as the game's hovered unit for the round: each click goes at it by its id, wherever it stands.
        using var held = SkillTableAttack.Hold(_targeter, target);
        var aim = target;
        var me = player;
        // (Diagnostics: twelve swings at an Apparition with mana for Bash took nothing off it, run3691 01:36:23-35; whether
        // the character swung at all, or stood out of reach while the game would not walk them there, was not known.)
        var modes = new List<int>();
        var startOff = player.Position.DistanceTo(target.Position);
        while (true)
        {
            if (modes.Count == 0 || modes[^1] != (int)me.Mode)
            {
                modes.Add((int)me.Mode);
                if ((int)me.Mode is 7 or 8 or 11 or 12)
                    Attacks++;
            }

            LastRound = $"{Swings} clicks, {Attacks} attacks, {startOff:F1} off at first and {me.Position.DistanceTo(aim.Position):F1} last, their modes {string.Join(" ", modes)}, its life {target.LifePercent}% -> {aim.LifePercent}%";
            _aim.Aim(me.Position, aim.Position, height);
            if (right)
                _input.RightClick();
            else
                _input.LeftClick();
            Swings++;
            await _clock.DelayAsync(ClickEvery, "MeleeSwing.Swing", cancellationToken).ConfigureAwait(false);
            if (_time.GetUtcNow() >= deadline)
                return;
            if (_reader.ReadMonsters().FirstOrDefault(m => m.Id == aim.Id) is not { } now || now.LifePercent == 0)
                return;
            aim = now;
            me = _player.Player();
        }
    }

    private async Task<bool> SelectAsync(MainPlayer player, SkillId skill, CancellationToken cancellationToken)
    {
        if (player.RightSkill != skill && _caster.KeyFor(skill) is null)
            return false;
        var selected = await _caster.SelectRightAsync(player, skill, SkillSelectTiming.InFight, "MeleeSwing.Select", cancellationToken).ConfigureAwait(false);
        if (selected is RightSkillSelection.NotSelected)
            await _keys.KeyFailedAsync(skill, cancellationToken: cancellationToken).ConfigureAwait(false);
        return selected is RightSkillSelection.Selected;
    }
}
