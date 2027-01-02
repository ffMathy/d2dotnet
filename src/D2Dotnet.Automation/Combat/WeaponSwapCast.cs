using System.Globalization;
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
    // Caps the wait for the skill of the weapon taken in hand to be in the character's list, and for a cast or blow of theirs to end (the game takes no swap in the midst of one).
    private static readonly TimeSpan SwapWait = TimeSpan.FromSeconds(1);

    // Caps the wait for the other hands after one press: they show within a few frames, or the press was not taken.
    // (Half of all presses are not, 60 of 126 in 63 curses, and none that was showed later than 200 ms after it; with 400 here a curse took close to half a second longer than
    // it need. The second press at 536 ms had the hands changed at 566; run4553 23:55:05, 30 December 2026.)
    // (And with 200 a hop past a pack with the staff stood that long beside it each time: the press as the cast ends is lost, the next one shows after 33 ms in the middle, 42 in nine
    // of ten, and 63 once, with one reading of 283, in 30 swaps of two presses each; 2 January 2027.)
    private static readonly TimeSpan PressTaken = TimeSpan.FromMilliseconds(100);

    // Presses until the hands wanted are in use, the last look deciding.
    private const int Presses = 8;

    private readonly GameReader _reader;
    private readonly HeartbeatPlayer _player;
    private readonly IGameInput _input;
    private readonly ISkillHotkeys _hotkeys;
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
        (_reader, _player, _input, _hotkeys, _cast, _clock) = (reader, player, input, hotkeys, cast, clock);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>True when an item on the weapon swap holds charges of <paramref name="skill"/> (a Wand of Lower Resistance).</summary>
    public static bool OnSwap(IEnumerable<Item> items, SkillId skill)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items.Any(i => WeaponSkills.IsOnSwap(i) && WeaponSkills.ChargesOf(i, skill) is { Charges: > 0 });
    }

    // So many charges are kept for what is reached once (a quest's item, a waypoint) and for a character shut in.
    private const int Kept = 5;

    /// <summary>True when the weapon swap holds more charges of <paramref name="skill"/> than are kept for what is reached once.</summary>
    internal static bool HasToSpare(IEnumerable<Item> items, SkillId skill) =>
        items.Any(i => WeaponSkills.IsOnSwap(i) && WeaponSkills.ChargesOf(i, skill) is { Charges: > Kept });

    /// <summary>True when the weapon swap holds charges of <paramref name="skill"/> for a way that is gone again and again: more than the five kept for what is reached once.</summary>
    public bool HasToSpare(SkillId skill) => HasToSpare(_reader.ReadInventory().Items, skill);

    /// <summary>True when the weapon swap holds charges of <paramref name="skill"/> now.</summary>
    public bool OnSwap(SkillId skill) => OnSwap(_reader.ReadInventory().Items, skill);

    /// <summary>
    /// <paramref name="skill"/> cast at <paramref name="target"/> from the weapon swap: the level it was cast at, or null
    /// when it was not (the swap showed no such skill, or it could not be selected). Their own hands are back either way.
    /// </summary>
    public async Task<int?> AtUnitAsync(Monster target, SkillId skill, string why, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        int? level = null;
        return await WithAsync(skill, async token =>
        {
            level = Level(_player.Player(), skill);
            return await _cast.AtUnitAsync(_player.Player(), target, skill, why, token).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false) ? level : null;
    }

    /// <summary>
    /// <paramref name="cast"/> done with the weapon swap in hand and <paramref name="skill"/> of its charges on a key (a hop with a Staff of Teleportation); false when it was not, or
    /// the swap showed no such skill. Their own hands are back either way.
    /// </summary>
    public async Task<bool> WithAsync(SkillId skill, Func<CancellationToken, Task<bool>> cast, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cast);
        // (By which hands the weapon is in, not by a press each way: one press lost in the midst of a cast, the one meant to undo it put the wand in Kessra's hands, and the
        // character fought on without sword and shield; run4541 20:14:53, 30 December 2026.)
        if (!await HandsAsync(() => InHands(_reader.ReadInventory().Items, skill), cancellationToken).ConfigureAwait(false))
        {
            LogNotTaken(_logger, SkillWords.Of(skill));
            return false;
        }

        try
        {
            if (!await WaitForAsync(p => Level(p, skill) > 0, cancellationToken).ConfigureAwait(false))
            {
                LogNoSkill(_logger, SkillWords.Of(skill));
                return false;
            }

            var bound = Bound(_reader.ReadKeyBindings());
            await _hotkeys.EnsureBoundAsync(WithKeyFor(skill, bound), cancellationToken).ConfigureAwait(false);
            try
            {
                return await cast(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                // (The key goes back at once to the skill that lent it.)
                await _hotkeys.EnsureBoundAsync(bound, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            if (!await HandsAsync(() => !InHands(_reader.ReadInventory().Items, skill), cancellationToken).ConfigureAwait(false))
                LogNotBack(_logger, SkillWords.Of(skill));
        }
    }

    /// <summary>
    /// Their own weapon taken in hand again when the one with charges of <paramref name="skill"/>, meant for the swap, is in their hands: a flight or a restart came between
    /// the two swaps. True when it was.
    /// </summary>
    public async Task<bool> OwnHandsAsync(SkillId skill, CancellationToken cancellationToken = default)
    {
        if (!WrongHands(_reader.ReadInventory().Items, skill))
            return false;
        LogWrongHands(_logger, SkillWords.Of(skill));
        return await HandsAsync(() => !InHands(_reader.ReadInventory().Items, skill), cancellationToken).ConfigureAwait(false);
    }

    // The skills on a key, in the keys' order.
    internal static IReadOnlyList<SkillId> Bound(KeyBindings keys) =>
        keys.Skills.Where(b => b.Skill != SkillId.None && b.Keys.VirtualKey() is not null).Select(b => b.Skill).Distinct().ToList();

    // Those with a key for the charges among them: the last one lends its own, never the way home. (The first key was taken before, the Tome of Town Portal's as it comes, in the midst of
    // a fight with a boss; 30 December 2026.)
    internal static IReadOnlyList<SkillId> WithKeyFor(SkillId skill, IReadOnlyList<SkillId> bound)
    {
        if (bound.Contains(skill))
            return bound;
        var lender = bound.LastOrDefault(s => s != SkillId.TomeOfTownPortal);
        return [.. bound.Where(s => s != lender), skill];
    }

    // The weapon with the charges is in the hands the character fights with, spent or not.
    // (Only with charges left it counted: the wand's last one cast, it was no longer "in hand", so their sword and shield were not taken back, nor by any look at the hands after it,
    // and Kessra fought the High Council on with an empty wand, 1,332 life for 1,398 and two levels less in every skill; run4557 01:01:23, 31 December 2026.)
    internal static bool InHands(IEnumerable<Item> items, SkillId skill) =>
        items.Any(i => i.Location == ItemLocation.Equipped && !WeaponSkills.IsOnSwap(i) && WeaponSkills.ChargesOf(i, skill) is not null);

    // And another weapon, their own, is on the swap.
    internal static bool WrongHands(IReadOnlyList<Item> items, SkillId skill) =>
        InHands(items, skill) && items.Any(i => WeaponSkills.IsOnSwap(i) && i.Position.X == WeaponSkills.SwapWeaponHand) && !OnSwap(items, skill);

    private async Task<bool> HandsAsync(Func<bool> there, CancellationToken cancellationToken)
    {
        var swap = _reader.ReadKeyBindings().SwapWeapons;
        var began = _clock.Time.GetUtcNow();
        List<string> pressed = [];
        double Since() => (_clock.Time.GetUtcNow() - began).TotalMilliseconds;
        void Press()
        {
            pressed.Add(string.Create(CultureInfo.InvariantCulture, $"{Since():F0} ms (mode {_player.Player().Mode})"));
            _input.Press(swap);
        }

        var done = await HandsAsync(there, Press, () => _player.Player().IsInAction, _clock, cancellationToken).ConfigureAwait(false);
        // (Told when one press was not enough: which was taken, and what the character did as each was sent.)
        if (pressed.Count > 1)
            LogPresses(_logger, string.Join(", ", pressed), Math.Round(Since()));
        return done;
    }

    // The swap key pressed until the hands wanted are in use.
    internal static async Task<bool> HandsAsync(Func<bool> there, Action press, Func<bool> acting, IGameClock clock, CancellationToken cancellationToken)
    {
        for (var presses = 0; !there(); presses++)
        {
            if (presses == Presses)
                return false;
            await clock.UntilAsync(() => !acting(), SwapWait, "WeaponSwapCast.Acting", cancellationToken).ConfigureAwait(false);
            // (A press before it may have been taken meanwhile: another one would undo it.)
            if (there())
                return true;
            press();
            await clock.UntilAsync(there, PressTaken, "WeaponSwapCast.Hands", cancellationToken).ConfigureAwait(false);
        }

        return true;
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

    [LoggerMessage(Level = LogLevel.Information, Message = "The weapon swap's key was pressed at {Pressed}; over after {Ms} ms.")]
    private static partial void LogPresses(ILogger logger, string pressed, double ms);

    [LoggerMessage(Level = LogLevel.Information, Message = "The weapon with {Skill} was not taken in hand: the game took none of the swap key's presses.")]
    private static partial void LogNotTaken(ILogger logger, string skill);

    [LoggerMessage(Level = LogLevel.Information, Message = "The weapon with {Skill} is in their hands, not on the swap: their own weapon taken in hand again.")]
    private static partial void LogWrongHands(ILogger logger, string skill);

    [LoggerMessage(Level = LogLevel.Information, Message = "The weapon swap gave no {Skill}: their own weapon back.")]
    private static partial void LogNoSkill(ILogger logger, string skill);

    [LoggerMessage(Level = LogLevel.Information, Message = "After the {Skill} from the weapon swap, their own weapon did not show back.")]
    private static partial void LogNotBack(ILogger logger, string skill);
}
