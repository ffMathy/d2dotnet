using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Session;

// Stage 26 of the architecture's migration (.claude/rules/flow-and-interrupts.md, step 2): getting into a game, moved verbatim from the SampleBot's
// GameSession (Play, the clicks, the waits, the offline character's selection, the start from the character selection)
// and Program.cs (the title screen). The new game itself (Save and Exit, then Play) is GameSessionManager's.

/// <summary>
/// Getting into a game (.claude/rules/flow-and-interrupts.md): past the title screen, the offline character selected, Play
/// and the difficulty chosen, and the waits until the character stands in the game. Positions are from the HD layouts (a
/// 2160-pixel reference); each step is checked through memory, and where a layout leaves the position open the points
/// are tried until the step works. In a running game the first points tried worked: Play at x -730, Normal at (-32, -170).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>mainmenupanelhd.json: QuickPlayButton ("Play") at the window's horizontal centre plus x -1010, y 1865 (its
/// width is the image's, not given: the points along it are tried).</item>
/// <item>characterdifficultymodalhd.json: a modal at the window's centre; Normal, Nightmare and Hell are its first
/// buttons, 131 apart (where inside the frame is tried).</item>
/// <item>characterselectpanelhd.json: the panel is anchored at the window's right edge, its background 801 to the left.
/// The tabs (Online, Offline; 332 by 71, overlapping by 1) start at x 145 - 75 and y 29 + 40 of the background, so the
/// Offline tab's centre is 234 left of the right edge and 104 down. The list starts at x 77, y 140 of the background,
/// items 612 by 184: item i's centre is 418 left of the right edge and 232 + 184 i down. A click selects an item (a
/// double click would start the game).</item>
/// </list>
/// </remarks>
public sealed partial class GameEntry
{
    private const double ReferenceHeight = 2160;

    // The space bar: a key past the title screen.
    private const int Space = 0x20;

    private readonly GameReader _reader;
    private readonly IGameInput _input;
    private readonly IClientArea _window;
    private readonly IGameClock _clock;
    private readonly IChosenDifficultyStore _difficulties;
    private readonly Action<string> _screenshot;
    private readonly ILogger _logger;

    /// <summary>Getting into a game through <paramref name="input"/> on <paramref name="window"/>.</summary>
    /// <param name="reader">The game's memory: each step is checked there.</param>
    /// <param name="input">The keys and clicks.</param>
    /// <param name="window">Where the game window's client area is (the clicks are placed in it).</param>
    /// <param name="clock">The waits.</param>
    /// <param name="difficulties">The difficulty chosen last (a start from the character selection plays on it).</param>
    /// <param name="screenshot">A screenshot of a moment (the difficulty choice), or null for none.</param>
    /// <param name="logger">The log lines.</param>
    public GameEntry(GameReader reader, IGameInput input, IClientArea window, IGameClock clock, IChosenDifficultyStore difficulties,
        Action<string>? screenshot = null, ILogger<GameEntry>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(difficulties);
        (_reader, _input, _window, _clock, _difficulties) = (reader, input, window, clock, difficulties);
        _screenshot = screenshot ?? (_ => { });
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The difficulty last chosen with each character; none: <see cref="IChosenDifficultyStore"/>'s alone, for all.</summary>
    public ICharacterDifficultyStore? Characters { get; init; }

    /// <summary>
    /// The difficulty last chosen (kept in a file, for a run that starts at the character selection); Normal at first.
    /// (Not the save's progression byte: the game's version 105 saves hold 255 there.)
    /// </summary>
    public Difficulty HighestOpen() =>
        Characters is { } each && _reader.ReadCharacterSelectionName() is { Length: > 0 } name
            ? each.Load(name) // (each character's own: a new one starts on Normal while another plays Hell)
            : _difficulties.Load(); // (difficulty.txt)

    // Keeps the difficulty chosen, for the character selected or in the game when the store keeps one per character.
    private void Chose(Difficulty difficulty)
    {
        _difficulties.Save(difficulty);
        if (Characters is { } each && (_reader.ReadMainPlayer()?.Name ?? _reader.ReadCharacterSelectionName()) is { Length: > 0 } name)
            each.Save(name, difficulty);
    }

    /// <summary>
    /// On the title screen ("Press any key to begin", a game just started): a key every second until the character
    /// selection, for <paramref name="timeout"/> at most. True when at the character selection (then after a 4 s wait:
    /// a character screen just past the title takes no clicks for a while).
    /// </summary>
    public async Task<bool> PassTitleScreenAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        var titleDeadline = Now() + timeout;
        var presses = 0;
        while (Now() < titleDeadline && _reader.ReadMapContext() is null && !_reader.IsInCharacterSelection())
        {
            // Space and Escape in turn: either passes the title, and Escape also backs out of a character creation left
            // open, which the reader may not see (run3605, 19 December 2026: the panels read were the last game's, and two
            // minutes of Space went into the name's box).
            _input.PressKey(presses++ % 2 == 0 ? Space : VirtualKeys.Escape);
            // (Until past it; a second caps a key the title did not take yet, and the next one goes.)
            await _clock.UntilAsync(() => _reader.ReadMapContext() is not null || _reader.IsInCharacterSelection(), TimeSpan.FromSeconds(1), "Main",
                cancellationToken).ConfigureAwait(false);
        }

        if (!_reader.IsInCharacterSelection())
            return false;
        Log(_logger, "Past the title screen: at the character selection.");
        // (Kept: the screen just past the title takes no clicks for a while, and nothing the reader has says when it
        // does; the clicks after it are tried again, but the tab's are not.)
        await _clock.DelayAsync(TimeSpan.FromMilliseconds(4000), "Main", cancellationToken: cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// At the character selection, selects the offline character <paramref name="name"/> (any offline character of
    /// this computer when null): the Offline tab, then the characters of its list one by one until the selection is
    /// the one wanted. True when it is selected.
    /// </summary>
    public async Task<bool> SelectOfflineCharacterAsync(string? name, CancellationToken cancellationToken = default)
    {
        bool Wanted() => _reader.ReadCharacterSelectionName() is var selected
                         && (name is null ? SavedCharacters.IsOffline(selected) : selected == name);

        if (!_reader.IsInCharacterSelection())
            return false;
        if (Wanted())
            return true;

        Log(_logger, $"The character selection shows \"{_reader.ReadCharacterSelectionName()}\": choosing the Offline tab and {(name is null ? "an offline character" : $"\"{name}\"")}.");
        foreach (var y in new[] { 104, 90, 118 })
        {
            ClickFromRight(x: -234, y);
            // (Kept: the tab's list of characters is in nothing the reader has, only the one selected; a list not shown
            // yet costs a second a click below.)
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(700), "GameSession.SelectOfflineCharacter", cancellationToken: cancellationToken).ConfigureAwait(false);
            for (var item = 0; item < 8; item++)
            {
                ClickFromRight(x: -418, y: 232 + 184 * item);
                if (await WaitUntilAsync(Wanted, seconds: 1, cancellationToken: cancellationToken).ConfigureAwait(false))
                {
                    // (No pause after it: Play is clicked until the difficulty's choice shows.)
                    Log(_logger, $"Selected \"{_reader.ReadCharacterSelectionName()}\" in the Offline tab (item {item + 1} of its list).");
                    return true;
                }
            }
        }

        Log(_logger, $"Could not select {(name is null ? "an offline character" : $"\"{name}\"")}: \"{_reader.ReadCharacterSelectionName()}\" is selected.");
        return false;
    }

    /// <summary>
    /// From the character selection (a run stopped between Save and Exit and Play): Play on <see cref="HighestOpen"/>,
    /// and waits until in the game. False when not at the character selection, or online.
    /// </summary>
    public Task<bool> EnterFromCharacterSelectionAsync(CancellationToken cancellationToken = default) =>
        EnterOnAsync(HighestOpen(), cancellationToken);

    /// <summary>
    /// From the character selection: Play on <paramref name="difficulty"/>, and waits until in the game. False when not at the
    /// character selection, or online.
    /// </summary>
    internal async Task<bool> EnterOnAsync(Difficulty difficulty, CancellationToken cancellationToken = default)
    {
        if (!_reader.IsInCharacterSelection() || _reader.IsOnline())
            return false;
        Log(_logger, $"At the character selection: starting a game on {difficulty}.");
        await PlayAsync(difficulty, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (!await WaitForGameAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
            return false;
        await WaitForLoadAsync("GameSession.EnterFromCharacterSelection", cancellationToken: cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Play, then the difficulty when the character can choose one (Normal, Nightmare and Hell 131 apart); the
    /// difficulty chosen is kept. Stops (<see cref="AutomationStoppedException"/>) when Play opens no difficulty choice
    /// or the difficulty cannot be chosen.
    /// </summary>
    public async Task PlayAsync(Difficulty difficulty, CancellationToken cancellationToken = default)
    {
        // Up to five rounds: a character screen just past the title (a game just started) takes no clicks for a while.
        // Play stands in the middle of the screen, some 300 to either side. (Four spots left of it were tried first, 3 s
        // each: 12 s of every new game, 25 s of the character selection and the loads about it.)
        for (var round = 0; round < 5 && !_reader.IsWidgetShown("CharacterDifficultyModal") && !_reader.IsInGame(); round++)
        {
            foreach (var x in new[] { 0, 0, -200, 200, -730 })
            {
                Click(x, y: 1865 + 70, anchorY: 0);
                if (await WaitUntilAsync(() => _reader.IsWidgetShown("CharacterDifficultyModal") || _reader.IsInGame(), seconds: 2, cancellationToken: cancellationToken).ConfigureAwait(false))
                    break;
            }
        }

        if (_reader.IsInGame())
            return; // a character with Normal only goes straight in
        if (!_reader.IsWidgetShown("CharacterDifficultyModal"))
            throw new AutomationStoppedException("Play did not open the difficulty choice.");

        _screenshot($"choosing-{difficulty}");
        var row = 131 * (int)difficulty;
        foreach (var y in new[] { -170, -200, -140, -110, -230 })
        {
            Click(x: -32, y + row, anchorY: 0.5);
            if (await WaitUntilAsync(() => !_reader.IsWidgetShown("CharacterDifficultyModal"), seconds: 3, cancellationToken: cancellationToken).ConfigureAwait(false))
            {
                Chose(difficulty);
                return;
            }
        }

        throw new AutomationStoppedException($"Could not choose {difficulty}.");
    }

    /// <summary>Waits up to 30 s for the game and its map; true once in it.</summary>
    public async Task<bool> WaitForGameAsync(CancellationToken cancellationToken = default) => await WaitUntilAsync(() => _reader.IsInGame() && _reader.ReadMapContext() is not null, seconds: 30, cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// The player is in memory before the loading screen goes: waits for it, and for the player to stand in an area,
    /// and for the loading screen to be gone; when none was seen yet, it may still be to come: 1.5 s for it first.
    /// <paramref name="why"/> names the wait.
    /// </summary>
    public async Task WaitForLoadAsync(string why, CancellationToken cancellationToken = default)
    {
        var loadingSeen = false;
        bool Loading()
        {
            var loading = _reader.ReadMenus().LoadingScreen;
            loadingSeen |= loading;
            return loading;
        }

        await WaitUntilAsync(() => !Loading() && _reader.ReadMainPlayer() is { Area: not AreaId.None }, seconds: 30, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (loadingSeen)
            return;
        // (Until it shows, 1.5 s capping one that never comes; then until it is gone.)
        if (await _clock.UntilAsync(() => _reader.ReadMenus().LoadingScreen, TimeSpan.FromMilliseconds(1500), why, cancellationToken).ConfigureAwait(false))
            await WaitUntilAsync(() => !_reader.ReadMenus().LoadingScreen, seconds: 15, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A click at the window's horizontal centre plus x, and anchorY of its height plus y (reference pixels).</summary>
    public void Click(int x, int y, double anchorY)
    {
        var (left, top, width, height) = _window.ClientArea();
        var s = height / ReferenceHeight;
        _input.AimAt(((int)Math.Round(left + width / 2.0 + x * s), (int)Math.Round(top + height * anchorY + y * s)));
        _input.LeftClick();
    }

    /// <summary>A click x from the window's right edge and y from its top (reference pixels).</summary>
    public void ClickFromRight(int x, int y)
    {
        var (left, top, width, height) = _window.ClientArea();
        var s = height / ReferenceHeight;
        _input.AimAt(((int)Math.Round(left + width + x * s), (int)Math.Round(top + y * s)));
        _input.LeftClick();
    }

    /// <summary>Checks <paramref name="condition"/> as the clock polls, for <paramref name="seconds"/> at most; true once it holds.</summary>
    // (Every 250 ms before: up to a quarter of a second lost on each screen of the way in.)
    public async Task<bool> WaitUntilAsync(Func<bool> condition, int seconds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(condition);
        return await _clock.UntilAsync(condition, TimeSpan.FromSeconds(seconds), "GameSession.WaitUntil", cancellationToken).ConfigureAwait(false)
               || condition();
    }

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
