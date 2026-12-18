using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Session;

// Stage 26 of the architecture's migration: the SampleBot's GameSession.NewGame, moved verbatim, as the one new-game path. The
// six direct exits (the route's fallback, ExitAndRetry, Respawn, the corpse's recovery, the Countess's runs, gold
// farming, --new-game) and the quests' new games all call it; what each did around it is an IGameLifecycleHandler (the
// corpse picked up before leaving and after entering, the skill keys bound again, the portal forgotten).
// Stage 69 (step 5): the SampleBot's Bot.ExitAndRetryAsync (Bot.Retreat.cs) moved here verbatim, with its comment: the
// panels closed, the new game, and healed in town (the TownHealer, through Lazy: it walks through roles made after this).
// Stage 69 (step 6): the ILegacySession seam retired. Its dialog's close is the Steps.Panels.INpcDialogOpener's (the
// NpcInteractor, through Lazy: it travels, and the travel's last leg is this new game); its Screenshot was no longer
// called here (the trail's picture is the proof given), so nothing takes its place.

/// <summary>
/// Leaving the game and starting a new one with the same character (a new game brings the monsters back; a single-player
/// character keeps its map seed): through the pause menu (Save and Exit Game, 130 above the window's centre), the
/// character screen's Play and the difficulty choice (<see cref="GameEntry"/>). The one way the automation starts a new
/// game; the <see cref="IGameLifecycleHandler"/>s run around it.
/// </summary>
/// <remarks>
/// pauselayouthd.json: the buttons are a table at the window's centre from 340 above it, rows 140 high: Options, Save and
/// Exit Game (130 above the centre), Return to Game.
/// </remarks>
public sealed partial class GameSessionManager : INewGamesSteps
{
    private RoutineRunner? _runner;

    /// <summary>Runs the new games when they are not nested in another routine: the one runner from dependency injection; left unset, one of its own.</summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(); init => _runner = value; }

    private readonly GameEntry _entry;
    private readonly GameReader _reader;
    private readonly IGameInput _input;
    private readonly IGameClock _clock;
    private readonly IAreaTransitionWaiter _transitions;
    private readonly DeathRecovery _death;
    private readonly Lazy<INpcDialogOpener> _dialogs;
    private readonly IReadOnlyList<IGameLifecycleHandler> _handlers;
    private readonly PanelCloser _panels;
    private readonly Lazy<ITownHealer> _healer;
    private readonly Action<string> _proof;
    private readonly ILogger _logger;

    /// <summary>The new-game path over <paramref name="entry"/>, running <paramref name="handlers"/> around each new game.</summary>
    /// <param name="entry">Play, the difficulty, the waits.</param>
    /// <param name="reader">The game's memory.</param>
    /// <param name="input">The keys and clicks.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="transitions">The waits for the loading screen and for an area.</param>
    /// <param name="death">Brings her back to life when she dies as she leaves.</param>
    /// <param name="dialogs">Closes an NPC's dialog before leaving (the NpcInteractor; through Lazy, as it is made after this).</param>
    /// <param name="handlers">What is done before leaving and after entering, by their order.</param>
    /// <param name="panels">Closes the panels before leaving to try again.</param>
    /// <param name="healer">Heals her in town after leaving to try again.</param>
    /// <param name="proof">Pictures a key moment in the trail (leaving the game).</param>
    /// <param name="logger">The log lines.</param>
    public GameSessionManager(GameEntry entry, GameReader reader, IGameInput input, IGameClock clock, IAreaTransitionWaiter transitions,
        DeathRecovery death, Lazy<INpcDialogOpener> dialogs, IEnumerable<IGameLifecycleHandler> handlers, PanelCloser panels, Lazy<ITownHealer> healer,
        Action<string> proof, ILogger<GameSessionManager>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(panels);
        ArgumentNullException.ThrowIfNull(healer);
        ArgumentNullException.ThrowIfNull(proof);
        (_panels, _healer, _proof) = (panels, healer, proof);
        ArgumentNullException.ThrowIfNull(transitions);
        _transitions = transitions;
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(death);
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(handlers);
        (_entry, _reader, _input, _clock, _death, _dialogs) = (entry, reader, input, clock, death, dialogs);
        // (A stable sort: handlers of the same order run as registered.)
        _handlers = [.. handlers.OrderBy(h => h.Order)];
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>Getting into a game: Play, the difficulty, the character selection.</summary>
    public GameEntry Entry => _entry;

    /// <summary>The handlers run around a new game, in their order.</summary>
    public IReadOnlyList<IGameLifecycleHandler> Handlers => _handlers;

    /// <summary>
    /// Saves and exits, then starts a new game with the same character: on <paramref name="difficulty"/> when given, else
    /// on the difficulty of the game left. The handlers run before leaving and after entering.
    /// </summary>
    public async Task NewGameAsync(Difficulty? difficulty = null, CancellationToken cancellationToken = default) =>
        await StartNewGameAsync(difficulty, stillLeaving: null, cancellationToken).ConfigureAwait(false);

    // A new game; false when stillLeaving, asked with the menu open, called the leaving off.
    private async Task<bool> StartNewGameAsync(Difficulty? difficulty, Func<bool>? stillLeaving, CancellationToken cancellationToken)
    {
        var started = new StrongBox<bool>();
        await Runner.RunAsync(StartNewGame(difficulty, stillLeaving, started), cancellationToken: cancellationToken).ConfigureAwait(false);
        return started.Value;
    }

    /// <inheritdoc/>
    public Routine NewGame(Difficulty? difficulty = null) => StartNewGame(difficulty, stillLeaving: null, new StrongBox<bool>());

    // The new game as a routine (.claude/rules/flow-and-interrupts.md), the task "a new game": a mark at each phase.
    private Routine StartNewGame(Difficulty? difficulty, Func<bool>? stillLeaving, StrongBox<bool> started) =>
        Routines.Under("a new game", Routines.Do("", cancellationToken => StartNewGameCore(difficulty, stillLeaving, started, cancellationToken)));

    private async Task StartNewGameCore(Difficulty? difficulty, Func<bool>? stillLeaving, StrongBox<bool> started,
        CancellationToken cancellationToken)
    {
        var playOn = difficulty ?? _reader.ReadMapContext()?.Difficulty ?? _entry.HighestOpen();
        var context = new GameLifecycleContext(GameEntryKind.NewGame, playOn);
        // (Before leaving: her corpse lying in town picked up first.)
        await Runner.Scope.MarkAsync("before leaving the game", cancellationToken).ConfigureAwait(false);
        foreach (var handler in _handlers)
            await handler.BeforeLeavingAsync(context, cancellationToken).ConfigureAwait(false);

        Log(_logger, difficulty is null ? "Starting a new game, so the monsters come back." : $"Starting a new game on {playOn}.");
        var phases = new PhaseTimes(_clock.Time);
        await Runner.Scope.MarkAsync("leaving the game", cancellationToken).ConfigureAwait(false);
        if (!await LeaveGameAsync(stillLeaving, cancellationToken).ConfigureAwait(false))
            return;
        phases.Ended("leaving");
        await Runner.Scope.MarkAsync($"into a new game on {playOn}", cancellationToken).ConfigureAwait(false);
        await _entry.PlayAsync(playOn, cancellationToken: cancellationToken).ConfigureAwait(false);
        phases.Ended("the menus");
        if (!await _entry.WaitForGameAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
            throw new AutomationStoppedException("The new game did not start.");
        phases.Ended("until she is in memory");
        await Runner.Scope.MarkAsync("the new game loading", cancellationToken).ConfigureAwait(false);
        // The player is in memory before the loading screen goes: wait for it, and for the player to stand in town.
        await _entry.WaitForLoadAsync("GameSession.NewGame", cancellationToken: cancellationToken).ConfigureAwait(false);
        phases.Ended("the loading screen");
        Log(_logger, $"In a new game: seed 0x{_reader.ReadMapContext()!.Value.Seed:X8}.");
        await Runner.Scope.MarkAsync("settling into the new game", cancellationToken).ConfigureAwait(false);
        // (After entering: the skill keys bound again, a corpse brought to town picked up.)
        foreach (var handler in _handlers)
            await handler.AfterEnteringAsync(context, cancellationToken).ConfigureAwait(false);
        phases.Ended("settling in");
        Log(_logger, $"The new game took: {phases}.");
        started.Value = true;
    }

    /// <summary>
    /// Leaves the danger by leaving the game: Save and Exit (the single player menu stops the game at once), and a new
    /// game, where the character starts again in town with the monsters back; quicker and safer than a portal, and the
    /// next try is more experience.
    /// </summary>
    /// <param name="reason">Why, logged first.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task ExitAndRetryAsync(string reason, CancellationToken cancellationToken = default)
    {
        Log(_logger, $"{reason} Leaving the game to try again.");
        _proof("leaving the game");
        // (The portal of this game is forgotten by the new game itself: the PortalTracker, a lifecycle handler.)
        if (!_reader.ReadMenus().QuitMenu)
            _panels.ClosePanels();
        await NewGameAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        await _healer.Value.HealInTownAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Asked with the game's menu open before Save and Exit for her life: true while she must still leave (null: always).
    /// </summary>
    public Func<bool>? StillLeavingForLife { get; init; }

    /// <summary>
    /// <see cref="ExitAndRetryAsync"/> for her life: with the menu open (the game stopped), her life is looked at once more,
    /// and the leaving is called off when the potions have brought it back since (<see cref="StillLeavingForLife"/>).
    /// </summary>
    /// <param name="reason">Why, logged first.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    /// <returns>True when she left and is in a new game; false when the leaving was called off, the menu closed.</returns>
    // (2026-12-16: she left the game for her life, while the potions drunk before it had brought it back up already.)
    public async Task<bool> ExitForLifeAsync(string reason, CancellationToken cancellationToken = default)
    {
        Log(_logger, $"{reason} Leaving the game to try again.");
        _proof("leaving the game");
        // (The game's menu up already, opened by the survival watch: the game stands still, and is left through it.)
        if (!_reader.ReadMenus().QuitMenu)
            _panels.ClosePanels();
        if (!await StartNewGameAsync(null, StillLeavingForLife, cancellationToken).ConfigureAwait(false))
            return false;
        await _healer.Value.HealInTownAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>A new game on <paramref name="difficulty"/>; true once in it.</summary>
    public async Task<bool> NewGameOnAsync(Difficulty difficulty, CancellationToken cancellationToken = default)
    {
        await NewGameAsync(difficulty, cancellationToken: cancellationToken).ConfigureAwait(false);
        return _reader.ReadMapContext()?.Difficulty == difficulty;
    }

    /// <summary>
    /// From the character selection (after the end cinematic): Play on <paramref name="difficulty"/>, and waits until in
    /// the game; the handlers' <see cref="IGameLifecycleHandler.AfterEnteringAsync"/> run. False when the game did not start.
    /// </summary>
    public async Task<bool> StartFromCharacterSelectionAsync(Difficulty difficulty, CancellationToken cancellationToken = default)
    {
        Log(_logger, $"At the character selection: starting a game on {difficulty}.");
        await _entry.PlayAsync(difficulty, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!await _entry.WaitForGameAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
            return false;
        await _entry.WaitForLoadAsync("GameSession.StartFromCharacterSelection", cancellationToken: cancellationToken).ConfigureAwait(false);
        Log(_logger, $"In a new game on {_reader.ReadMapContext()?.Difficulty}.");
        var context = new GameLifecycleContext(GameEntryKind.FromCharacterSelection, difficulty);
        foreach (var handler in _handlers)
            await handler.AfterEnteringAsync(context, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// A test of <see cref="GameEntry.SelectOfflineCharacterAsync"/> (--test-character-selection): Save and Exit, then the
    /// Online tab and its first character, as when someone played online in between. True when an online character is
    /// selected.
    /// </summary>
    public async Task<bool> LeaveForOnlineSelectionAsync(CancellationToken cancellationToken = default)
    {
        await SaveAndExitAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        _entry.ClickFromRight(x: -566, y: 104);
        // (Kept: the tab's list is in nothing the reader has. A test's step, never in play.)
        await _clock.DelayAsync(TimeSpan.FromMilliseconds(1500), "GameSession.LeaveForOnlineSelection", cancellationToken: cancellationToken).ConfigureAwait(false);
        _entry.ClickFromRight(x: -418, y: 232);
        // (Until an online character is selected; a second caps a click that missed.)
        await _clock.UntilAsync(() => !SavedCharacters.IsOffline(_reader.ReadCharacterSelectionName()), TimeSpan.FromSeconds(1),
            "GameSession.LeaveForOnlineSelection", cancellationToken).ConfigureAwait(false);
        var selected = _reader.ReadCharacterSelectionName();
        Log(_logger, $"Test: the Online tab, its first character selected: \"{selected}\" (online flag {_reader.IsOnline()}).");
        return !SavedCharacters.IsOffline(selected);
    }

    /// <summary>Save and Exit Game from the pause menu, until at the character selection.</summary>
    public async Task SaveAndExitAsync(CancellationToken cancellationToken = default) =>
        await LeaveGameAsync(stillLeaving: null, cancellationToken).ConfigureAwait(false);

    // Save and Exit; false when stillLeaving, asked with the menu open, called it off (the menu closed again).
    private async Task<bool> LeaveGameAsync(Func<bool>? stillLeaving, CancellationToken cancellationToken)
    {
        // Tries for up to 45 s: dead as it leaves (a boss's last blow), Escape first brings her back in town; the menu's
        // button is clicked only once the menu is open. (Into town after a death is a loading screen of 10 s and more,
        // which takes no Escape: three quick tries all went into it, and the bot stopped, twice.)
        var until = Now().AddSeconds(45);
        var began = Now();
        var steps = new List<string>();
        void Took(string what) => steps.Add(FormattableString.Invariant($"{what} {(Now() - began).TotalMilliseconds:F0}"));
        while (Now() < until)
        {
            await _dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            if (_reader.ReadMainPlayer() is { } dead && (dead.GetStat(StatId.Life) ?? 0) == 0)
            {
                // (One Esc and an 8-second wait left her dead three times over, and the bot stopped.)
                Log(_logger, "Dead while leaving the game: back in town first.");
                await _death.ComeBackAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                // (Until she stands alive in town; 1.5 s, the fixed wait it was, caps it: the loading is waited out next.)
                await _clock.UntilAsync(() => _reader.ReadMainPlayer() is { } back && (back.GetStat(StatId.Life) ?? 0) > 0,
                    TimeSpan.FromMilliseconds(1500), "GameSession.SaveAndExit", cancellationToken).ConfigureAwait(false);
            }

            Took("dialog closed");
            await _transitions.WaitWhileLoadingAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            Took("no loading");
            // (Not when the menu is up already: the survival watch opens it for a flight, and a second Escape would close it.)
            if (!_reader.ReadMenus().QuitMenu)
                _input.PressKey(VirtualKeys.Escape);
            if (!await _entry.WaitUntilAsync(() => _reader.ReadMenus().QuitMenu, seconds: 2, cancellationToken: cancellationToken).ConfigureAwait(false))
                continue;
            Took("menu open");
            if (stillLeaving is not null && !stillLeaving())
            {
                Log(_logger, "Her life came back before the menu's Save and Exit: the leaving called off, on with the game.");
                _input.PressKey(VirtualKeys.Escape);
                await _entry.WaitUntilAsync(() => !_reader.ReadMenus().QuitMenu, seconds: 2, cancellationToken: cancellationToken).ConfigureAwait(false);
                return false;
            }

            // (The menu's flag is seen up; its buttons take a click once drawn, and the click is tried again below.)
            await _clock.DelayAsync(GameFrames.ClickTaken, "GameSession.SaveAndExit", cancellationToken: cancellationToken).ConfigureAwait(false);
            _entry.Click(x: 0, y: -130, anchorY: 0.5);
            if (await _entry.WaitUntilAsync(() => !_reader.IsInGame(), seconds: 15, cancellationToken: cancellationToken).ConfigureAwait(false))
                break;
        }

        if (_reader.IsInGame())
            throw new AutomationStoppedException("Save and Exit did not leave the game.");
        Took("out of the game");
        await _entry.WaitUntilAsync(() => _reader.IsInCharacterSelection(), seconds: 15, cancellationToken: cancellationToken).ConfigureAwait(false);
        Took("character selection");
        // (Where the seconds of leaving go: 300 ms to 8.1 s, run2871 to run2873, 16 December 2026.)
        Log(_logger, $"Save and Exit, ms from its start: {string.Join(", ", steps)}.");
        // (What clicks there is tried again until it takes: no wait first; it was 200 ms.)
        return true;
    }

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
