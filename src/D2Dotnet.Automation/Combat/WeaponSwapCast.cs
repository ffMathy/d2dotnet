using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 47 of the architecture's migration: the Lower Resist wand rule. The Amazon carries a Wand of Lower Resistance on their
// weapon swap (the research: bought from Akara or Drognan in Nightmare at levels 30 to 35) and curses with its charges a
// monster their javelins do not hurt: the swap key pressed (a window message, as every key), the charges' skill read in their
// skill list once the wand is in their hands, bound to a free key through the game's memory if it has none, cast at the
// monster held as the hovered unit (SkillCast.AtUnit), and the swap key pressed again until it is gone from the list.
// (Stage 62: the swap's cast is asynchronous, AtUnitAsync, the waits for the hands, the binding and the cast awaited.)

/// <summary>A skill cast from the weapon swap's charges: the hands swapped, the cast, the hands swapped back.</summary>
public sealed partial class WeaponSwapCast
{
    // How long a swap is waited for (the game shows the other hands within a few frames).
    private static readonly TimeSpan SwapWait = TimeSpan.FromSeconds(1);

    private readonly GameReader _reader;
    private readonly HeartbeatPlayer _player;
    private readonly IGameInput _input;
    private readonly ISkillHotkeys _hotkeys;
    private readonly ISkillCaster _caster;
    private readonly SkillCast _cast;
    private readonly IGameClock _clock;
    private readonly ILogger _logger;

    /// <summary>The swap's casts.</summary>
    /// <param name="reader">The swap key's binding.</param>
    /// <param name="player">Them, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="input">The swap key.</param>
    /// <param name="hotkeys">A key for the charges' skill, when it has none.</param>
    /// <param name="caster">The skills' keys.</param>
    /// <param name="cast">The cast at the monster.</param>
    /// <param name="clock">The waits for the swap.</param>
    /// <param name="logger">The log lines.</param>
    public WeaponSwapCast(GameReader reader, HeartbeatPlayer player, IGameInput input, ISkillHotkeys hotkeys, ISkillCaster caster, SkillCast cast,
        IGameClock clock, ILogger<WeaponSwapCast>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(hotkeys);
        ArgumentNullException.ThrowIfNull(caster);
        ArgumentNullException.ThrowIfNull(cast);
        ArgumentNullException.ThrowIfNull(clock);
        (_reader, _player, _input, _hotkeys, _caster, _cast, _clock) = (reader, player, input, hotkeys, caster, cast, clock);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>True when an item on the weapon swap holds charges of <paramref name="skill"/> (a Wand of Lower Resistance).</summary>
    public static bool OnSwap(IEnumerable<Item> items, SkillId skill)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items.Any(i => WeaponSkills.IsOnSwap(i) && WeaponSkills.ChargesOf(i, skill) is { Charges: > 0 });
    }

    /// <summary>True when the weapon swap holds charges of <paramref name="skill"/> now.</summary>
    public bool OnSwap(SkillId skill) => OnSwap(_reader.ReadInventory().Items, skill);

    /// <summary>
    /// <paramref name="skill"/> cast at <paramref name="target"/> from the weapon swap: the level it was cast at, or null
    /// when it was not (the swap showed no such skill, or it could not be selected). Their own hands are back either way.
    /// </summary>
    public async Task<int?> AtUnitAsync(Monster target, SkillId skill, string why, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        var swap = _reader.ReadKeyBindings().SwapWeapons;
        _input.Press(swap);
        if (!await WaitForAsync(p => Level(p, skill) > 0, cancellationToken).ConfigureAwait(false))
        {
            // The swap showed no such skill: their hands are swapped back if they were swapped (nothing the character had is missing).
            LogNoSkill(_logger, SkillWords.Of(skill));
            _input.Press(swap);
            return null;
        }

        try
        {
            var swapped = _player.Player();
            if (_caster.KeyFor(skill) is null)
                await _hotkeys.EnsureBoundAsync([skill], cancellationToken).ConfigureAwait(false);
            return await _cast.AtUnitAsync(_player.Player(), target, skill, why, cancellationToken).ConfigureAwait(false) ? Level(swapped, skill) : null;
        }
        finally
        {
            _input.Press(swap);
            if (!await WaitForAsync(p => Level(p, skill) == 0, cancellationToken).ConfigureAwait(false))
                LogNotBack(_logger, SkillWords.Of(skill));
        }
    }

    private static int Level(MainPlayer player, SkillId skill) => player.Skills.TryGetValue(skill, out var points) ? points.Level : 0;

    private async Task<bool> WaitForAsync(Func<MainPlayer, bool> done, CancellationToken cancellationToken)
    {
        var deadline = _clock.Time.GetUtcNow() + SwapWait;
        while (true)
        {
            if (done(_player.Player()))
                return true;
            if (_clock.Time.GetUtcNow() >= deadline)
                return false;
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(30), "WeaponSwapCast", cancellationToken).ConfigureAwait(false);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The weapon swap gave no {Skill}: their own weapon back.")]
    private static partial void LogNoSkill(ILogger logger, string skill);

    [LoggerMessage(Level = LogLevel.Information, Message = "After the {Skill} from the weapon swap, their own weapon did not show back within a second.")]
    private static partial void LogNotBack(ILogger logger, string skill);
}
