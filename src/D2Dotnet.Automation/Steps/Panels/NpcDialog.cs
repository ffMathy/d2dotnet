using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Steps.Panels;

// Moved verbatim from the SampleBot's Shop.ChooseOption and Shop.ChooseOptionByKeys (Shop.cs:43-133) at stage 22 of
// .claude/rules/design.md: the reader, input, player, clock and the learned heights (BotStores.Clicks) given to it; opening
// and closing the dialog and the aim through the ILegacyNpcDialog seam (the bot's OpenDialog, CloseDialog and Aim) until
// stage 69; its log line in the same words through [LoggerMessage]; the deadlines read the clock's time (DateTime.UtcNow
// on the system clock, as before). Each wait keeps its old name ("Shop.ChooseOption", "Shop.ChooseOptionByKeys"), so the
// idle log reads as before.
// At stage 60 the members that wait became asynchronous (named ...Async, each wait awaited on the clock, a token
// passed to them); nothing else changed. At stage 63 the dialog's opening and closing (then the seam's walk, click and Esc)
// became asynchronous too: OpenAsync, CloseAsync, and awaited in the options' picks.
// Stage 69 (step 6): the seam retired. The dialog is opened and closed through INpcDialogOpener (the NpcInteractor's, L3,
// handed down through Lazy: it travels, and the travel's new game closes a dialog), the aim is the IScreenAim's (the
// bot's Aim forwarded to it); the same calls in the same order.

/// <summary>
/// An NPC's dialog menu (npcdialogpanelhd.json): Talk, Trade, Go East, Hire... An option is picked with the keys, as on a
/// controller, else clicked at heights up the NPC (the menu floats above them).
/// </summary>
public sealed partial class NpcDialog
{
    private readonly GameReader _reader;
    private readonly IGameInput _input;
    private readonly Func<MainPlayer> _player;
    private readonly IGameClock _clock;
    private readonly ILearnedClickStore _heights;
    private readonly Lazy<INpcDialogOpener> _opener;
    private readonly IScreenAim _aim;
    private readonly ILogger _logger;

    /// <summary>The NPC menu, picked through <paramref name="input"/>.</summary>
    /// <param name="reader">Reads the open menus and the NPCs.</param>
    /// <param name="input">The keys and the clicks.</param>
    /// <param name="player">Reads the player afresh (where the character stands).</param>
    /// <param name="clock">The waits.</param>
    /// <param name="heights">The height of each NPC's option learned in earlier runs (trade-heights.txt).</param>
    /// <param name="opener">Opens and closes the dialog (the NpcInteractor; through Lazy, as it is made after this).</param>
    /// <param name="aim">Aims the clicks and keys.</param>
    /// <param name="logger">Where a menu the keys could not pick is logged.</param>
    public NpcDialog(GameReader reader, IGameInput input, Func<MainPlayer> player, IGameClock clock, ILearnedClickStore heights,
        Lazy<INpcDialogOpener> opener, IScreenAim aim, ILogger<NpcDialog>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(heights);
        ArgumentNullException.ThrowIfNull(opener);
        ArgumentNullException.ThrowIfNull(aim);
        (_reader, _input, _player, _clock, _heights, _opener, _aim) = (reader, input, player, clock, heights, opener, aim);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>Walks up to the NPC and clicks them, leaving their dialog open; false when it did not open.</summary>
    // (Stage 63: asynchronous, as the walk and the click are; stage 69: the opener's.)
    public Task<bool> OpenAsync(MonsterId npc, CancellationToken cancellationToken = default) => _opener.Value.OpenDialogAsync(npc, cancellationToken);

    /// <summary>Closes an NPC dialog and anything it opened (a speech, a shop) with Esc.</summary>
    public Task CloseAsync(CancellationToken cancellationToken = default) => _opener.Value.CloseDialogAsync(cancellationToken);

    /// <summary>
    /// Picks an option of the NPC's dialog menu (the trade, Warriv's "Go East"): the menu floats above the NPC, so its
    /// options are clicked at heights up the NPC until <paramref name="done"/> holds; the height that worked is kept
    /// (per NPC: only one option is wanted of each) and tried first next time.
    /// </summary>
    /// <param name="npc">The NPC whose menu it is.</param>
    /// <param name="done">True once the option did what it does (the shop open, the act changed...).</param>
    /// <param name="settle">How long, in seconds, the option is given to do it.</param>
    /// <param name="option">The option's row, 0 the first.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public Task<bool> ChooseOptionAsync(MonsterId npc, Func<bool> done, double settle, int option = 1,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(done);
        return ChooseOptionUntilAsync(npc, _ => Task.FromResult(done()), settle, option, cancellationToken);
    }

    /// <summary>
    /// <see cref="ChooseOptionAsync(MonsterId, Func{bool}, double, int, CancellationToken)"/> with a check that waits (Warriv's
    /// way east: done once the character stands in the next act, the closing cinematic skipped while it is looked at), awaited.
    /// </summary>
    /// <param name="npc">The NPC whose menu it is.</param>
    /// <param name="done">True once the option did what it does, awaited.</param>
    /// <param name="settle">How long, in seconds, the option is given to do it.</param>
    /// <param name="option">The option's row, 0 the first.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    // (Stage 64: the check that waits was the SampleBot's synchronous one, which the sync-over-async bridge let it be.)
    public async Task<bool> ChooseOptionUntilAsync(MonsterId npc, Func<CancellationToken, Task<bool>> done, double settle, int option,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(done);
        var (picked, opened) = await PickByKeysAsync(npc, done, settle, option, cancellationToken).ConfigureAwait(false);
        if (picked)
            return true;
        // (A menu that never opened says nothing of its rows: Meshif's speech after Duriel kept it shut, the row above was
        // taken for "Sail East" and Talk picked, run3914 12:13:24-12:13:38, 23 December 2026; run3752 and run3863 likewise.)
        if (!opened)
            return false;
        // A menu with no Talk row (Act 4's: Halbu's reads Trade/Repair, Cancel; Jamella's Trade, Gamble, Cancel): the row
        // above, by the keys too, before the clicks.
        if (option > 0 && await ChooseOptionByKeysUntilAsync(npc, done, settle, option - 1, cancellationToken).ConfigureAwait(false))
            return true;

        // Only the height a click once worked at for this NPC, and round it (the dialog grows with its options: Akara
        // gains "Reset Stat/Skill Points" after the Den of Evil). No scan of every height: when the keys find no such
        // row, the menu has none (Meshif before Jerhyn is talked to), and the scan of twenty heights, settle seconds
        // each, never picked one in the logs, only stood at the NPC for minutes (run2974, 12:15-12:17).
        if (!_heights.TryGetTradeHeight(npc, out var known))
            return false;
        foreach (var height in new[] { 0, 8, -8, 16, -16, 24, -24 }.Select(d => known + d))
        {
            if (!await _opener.Value.OpenDialogAsync(npc, cancellationToken).ConfigureAwait(false))
                return false;
            // (The menu's flag is seen up; its rows take a click once drawn.)
            await _clock.DelayAsync(GameFrames.ClickTaken, "Shop.ChooseOption", cancellationToken).ConfigureAwait(false);
            if (_reader.ReadMonsters().FirstOrDefault(m => m.Class == npc) is not { } who)
                return false;
            _aim.Aim(_player().Position, who.Position, height);
            _input.LeftClick();
            var deadline = Now().AddSeconds(settle);
            while (Now() < deadline && !await done(cancellationToken).ConfigureAwait(false))
                await _clock.DelayAsync(TimeSpan.FromMilliseconds(30), "Shop.ChooseOption", cancellationToken).ConfigureAwait(false);
            if (await done(cancellationToken).ConfigureAwait(false))
            {
                if (!_heights.TryGetTradeHeight(npc, out var before) || before != height)
                    _heights.SetTradeHeight(npc, height);
                LogPickedByClick(_logger, option, npc, height);

                return true;
            }

            // (No pause after it: the close waits for the menu's and the shop's flags to go down.)
            await _opener.Value.CloseDialogAsync(cancellationToken).ConfigureAwait(false);
        }

        return false;
    }

    /// <summary>
    /// Picks the menu's option at <paramref name="option"/> (0 is the first) with the keys, as on a controller: Home to
    /// the first, Down to the option, Enter. The menu (npcdialogpanelhd.json) is a list sized by its texts and placed
    /// over the NPC, so its rows have no fixed place on screen; the keys need none. The options the bot wants are the
    /// second of each menu: Trade (or Trade/Repair), Warriv's Go East, Meshif's Sail East.
    /// </summary>
    /// <param name="npc">The NPC whose menu it is.</param>
    /// <param name="done">True once the option did what it does.</param>
    /// <param name="settle">How long, in seconds, the option is given to do it.</param>
    /// <param name="option">The option's row, 0 the first.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public Task<bool> ChooseOptionByKeysAsync(MonsterId npc, Func<bool> done, double settle, int option,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(done);
        return ChooseOptionByKeysUntilAsync(npc, _ => Task.FromResult(done()), settle, option, cancellationToken);
    }

    /// <summary><see cref="ChooseOptionByKeysAsync(MonsterId, Func{bool}, double, int, CancellationToken)"/> with a check that waits, awaited.</summary>
    /// <param name="npc">The NPC whose menu it is.</param>
    /// <param name="done">True once the option did what it does, awaited.</param>
    /// <param name="settle">How long, in seconds, the option is given to do it.</param>
    /// <param name="option">The option's row, 0 the first.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<bool> ChooseOptionByKeysUntilAsync(MonsterId npc, Func<CancellationToken, Task<bool>> done, double settle, int option,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(done);
        return (await PickByKeysAsync(npc, done, settle, option, cancellationToken).ConfigureAwait(false)).Picked;
    }

    // (Opened: whether the menu came up at all, for one who would try another row of it.)
    private async Task<(bool Picked, bool Opened)> PickByKeysAsync(MonsterId npc, Func<CancellationToken, Task<bool>> done, double settle, int option,
        CancellationToken cancellationToken)
    {
        var opened = false;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            // (Not opened: tried once more, for the same row. An NPC with a speech to give keeps their menu shut until it is over.)
            if (!await _opener.Value.OpenDialogAsync(npc, cancellationToken).ConfigureAwait(false))
                continue;
            // (Until the menu's flag is up; 2 s caps a speech begun in its place.)
            if (!await _clock.UntilAsync(() => _reader.ReadMenus().NpcInteract, TimeSpan.FromSeconds(2), "Shop.ChooseOptionByKeys", cancellationToken).ConfigureAwait(false))
            {
                await _opener.Value.CloseDialogAsync(cancellationToken).ConfigureAwait(false);
                continue;
            }

            opened = true;
            // (The row chosen is in no flag the reader has: each key is given the frames the game takes it in.)
            await _clock.DelayAsync(GameFrames.ClickTaken, "Shop.ChooseOptionByKeys", cancellationToken).ConfigureAwait(false);
            // The cursor away from the menu (a hovered row would take the selection) while the keys pick.
            var me = _player();
            _aim.Aim(me.Position, me.Position, 0);
            _input.PressKey(VirtualKeys.Home);
            for (var i = 0; i < option; i++)
            {
                await _clock.DelayAsync(GameFrames.ClickTaken, "Shop.ChooseOptionByKeys", cancellationToken).ConfigureAwait(false);
                _input.PressKey(VirtualKeys.Down);
            }

            await _clock.DelayAsync(GameFrames.ClickTaken, "Shop.ChooseOptionByKeys", cancellationToken).ConfigureAwait(false);
            _input.PressKey(VirtualKeys.Return);
            var deadline = Now().AddSeconds(settle);
            while (Now() < deadline && !await done(cancellationToken).ConfigureAwait(false))
                await _clock.DelayAsync(TimeSpan.FromMilliseconds(30), "Shop.ChooseOptionByKeys", cancellationToken).ConfigureAwait(false);
            if (await done(cancellationToken).ConfigureAwait(false))
                return (true, true);
            await _opener.Value.CloseDialogAsync(cancellationToken).ConfigureAwait(false);
        }

        LogKeysFailed(_logger, option, npc);
        return (false, opened);
    }

    private DateTimeOffset Now() => _clock.Time.GetUtcNow();

    [LoggerMessage(Level = LogLevel.Information, Message = "Picked option {Option} of {Npc}'s menu by a click {Height} pixels up.")]
    private static partial void LogPickedByClick(ILogger logger, int option, MonsterId npc, int height);

    [LoggerMessage(Level = LogLevel.Information, Message = "Could not pick option {Option} of {Npc}'s menu with the keys; trying clicks.")]
    private static partial void LogKeysFailed(ILogger logger, int option, MonsterId npc);
}
