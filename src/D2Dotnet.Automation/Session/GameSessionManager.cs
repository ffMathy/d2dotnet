using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Session;

// Stage 26 of docs/architecture.md: the SampleBot's GameSession.NewGame, moved verbatim, as the one new-game path. The
// six direct exits (the route's fallback, ExitAndRetry, Respawn, the corpse's recovery, the Countess's runs, gold
// farming, --new-game) and the quests' new games all call it; what each did around it is an IGameLifecycleHandler (the
// corpse picked up before leaving and after entering, the skill keys bound again, the portal forgotten).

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
public sealed partial class GameSessionManager
{
    private readonly GameEntry _entry;
    private readonly GameReader _reader;
    private readonly IGameInput _input;
    private readonly IGameClock _clock;
    private readonly IAreaTransitionWaiter _transitions;
    private readonly DeathRecovery _death;
    private readonly ILegacySession _legacy;
    private readonly IReadOnlyList<IGameLifecycleHandler> _handlers;
    private readonly ILogger _logger;

    /// <summary>The new-game path over <paramref name="entry"/>, running <paramref name="handlers"/> around each new game.</summary>
    /// <param name="entry">Play, the difficulty, the waits.</param>
    /// <param name="reader">The game's memory.</param>
    /// <param name="input">The keys and clicks.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="transitions">The waits for the loading screen and for an area.</param>
    /// <param name="death">Brings her back to life when she dies as she leaves.</param>
    /// <param name="legacy">What is still done through the SampleBot's bot.</param>
    /// <param name="handlers">What is done before leaving and after entering, by their order.</param>
    /// <param name="logger">The log lines.</param>
    public GameSessionManager(GameEntry entry, GameReader reader, IGameInput input, IGameClock clock, IAreaTransitionWaiter transitions,
        DeathRecovery death, ILegacySession legacy, IEnumerable<IGameLifecycleHandler> handlers, ILogger<GameSessionManager>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(transitions);
        _transitions = transitions;
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(death);
        ArgumentNullException.ThrowIfNull(legacy);
        ArgumentNullException.ThrowIfNull(handlers);
        (_entry, _reader, _input, _clock, _death, _legacy) = (entry, reader, input, clock, death, legacy);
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
    public void NewGame(Difficulty? difficulty = null)
    {
        var playOn = difficulty ?? _reader.ReadMapContext()?.Difficulty ?? _entry.HighestOpen();
        var context = new GameLifecycleContext(GameEntryKind.NewGame, playOn);
        // (Before leaving: her corpse lying in town picked up first.)
        foreach (var handler in _handlers)
            handler.BeforeLeaving(context);

        Log(_logger, difficulty is null ? "Starting a new game, so the monsters come back." : $"Starting a new game on {playOn}.");
        SaveAndExit();
        _entry.Play(playOn);
        if (!_entry.WaitForGame())
            throw new AutomationStoppedException("The new game did not start.");
        // The player is in memory before the loading screen goes: wait for it, and for the player to stand in town.
        _entry.WaitForLoad("GameSession.NewGame");
        Log(_logger, $"In a new game: seed 0x{_reader.ReadMapContext()!.Value.Seed:X8}.");
        // (After entering: the skill keys bound again, a corpse brought to town picked up.)
        foreach (var handler in _handlers)
            handler.AfterEntering(context);
    }

    /// <summary>A new game on <paramref name="difficulty"/>; true once in it.</summary>
    public bool NewGameOn(Difficulty difficulty)
    {
        NewGame(difficulty);
        return _reader.ReadMapContext()?.Difficulty == difficulty;
    }

    /// <summary>
    /// From the character selection (after the end cinematic): Play on <paramref name="difficulty"/>, and waits until in
    /// the game; the handlers' <see cref="IGameLifecycleHandler.AfterEntering"/> run. False when the game did not start.
    /// </summary>
    public bool StartFromCharacterSelection(Difficulty difficulty)
    {
        Log(_logger, $"At the character selection: starting a game on {difficulty}.");
        _entry.Play(difficulty);
        if (!_entry.WaitForGame())
            return false;
        _entry.WaitForLoad("GameSession.StartFromCharacterSelection");
        Log(_logger, $"In a new game on {_reader.ReadMapContext()?.Difficulty}.");
        var context = new GameLifecycleContext(GameEntryKind.FromCharacterSelection, difficulty);
        foreach (var handler in _handlers)
            handler.AfterEntering(context);
        return true;
    }

    /// <summary>
    /// A test of <see cref="GameEntry.SelectOfflineCharacter"/> (--test-character-selection): Save and Exit, then the
    /// Online tab and its first character, as when someone played online in between. True when an online character is
    /// selected.
    /// </summary>
    public bool LeaveForOnlineSelection()
    {
        SaveAndExit();
        _entry.ClickFromRight(x: -566, y: 104);
        _clock.Sleep(TimeSpan.FromMilliseconds(1500), "GameSession.LeaveForOnlineSelection");
        _entry.ClickFromRight(x: -418, y: 232);
        _clock.Sleep(TimeSpan.FromMilliseconds(1000), "GameSession.LeaveForOnlineSelection");
        var selected = _reader.ReadCharacterSelectionName();
        Log(_logger, $"Test: the Online tab, its first character selected: \"{selected}\" (online flag {_reader.IsOnline()}).");
        return !SavedCharacters.IsOffline(selected);
    }

    /// <summary>Save and Exit Game from the pause menu, until at the character selection.</summary>
    public void SaveAndExit()
    {
        // Tries for up to 45 s: dead as it leaves (a boss's last blow), Escape first brings her back in town; the menu's
        // button is clicked only once the menu is open. (Into town after a death is a loading screen of 10 s and more,
        // which takes no Escape: three quick tries all went into it, and the bot stopped, twice.)
        var until = Now().AddSeconds(45);
        while (Now() < until)
        {
            _legacy.CloseDialog();
            if (_reader.ReadMainPlayer() is { } dead && (dead.GetStat(StatId.Life) ?? 0) == 0)
            {
                // (One Esc and an 8-second wait left her dead three times over, and the bot stopped.)
                Log(_logger, "Dead while leaving the game: back in town first.");
                SyncBridge.Run(() => _death.ComeBackAsync());
                _clock.Sleep(TimeSpan.FromMilliseconds(1500), "GameSession.SaveAndExit");
            }

            SyncBridge.Run(() => _transitions.WaitWhileLoadingAsync());
            _input.PressKey(VirtualKeys.Escape);
            if (!_entry.WaitUntil(() => _reader.ReadMenus().QuitMenu, seconds: 2))
                continue;
            _clock.Sleep(TimeSpan.FromMilliseconds(300), "GameSession.SaveAndExit");
            _entry.Click(x: 0, y: -130, anchorY: 0.5);
            if (_entry.WaitUntil(() => !_reader.IsInGame(), seconds: 15))
                break;
        }

        if (_reader.IsInGame())
            throw new AutomationStoppedException("Save and Exit did not leave the game.");
        _entry.WaitUntil(() => _reader.IsInCharacterSelection(), seconds: 15);
        _clock.Sleep(TimeSpan.FromMilliseconds(1500), "GameSession.SaveAndExit");
    }

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
