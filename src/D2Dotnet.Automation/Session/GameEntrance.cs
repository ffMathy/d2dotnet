using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Session;

// Stage 69 (step 22) of the architecture's migration: the run's way into a game, moved verbatim from the SampleBot's
// GoalHost.Run.cs (Program.cs's until stage 65) with its comments: the title screen, the offline character selected with
// its pictures, the start from the character selection, the not-in-a-game and the online checks. What it plays on (the
// window, its input) is asked of the IGameEntryWindows, so that it is OS-neutral; its console lines go through a writer.

/// <summary>
/// The attached game brought to where the bot can play: past the title screen, an offline character of this computer
/// selected, a game entered; and refused when the character is in no game, or in an online one.
/// </summary>
public sealed class GameEntrance
{
    private readonly GameReader _reader;
    private readonly IGameEntryWindows _windows;
    private readonly IGameClock _clock;
    private readonly ChosenDifficulties _difficulties;
    private readonly ActivityLog _log;
    private readonly string _pictures;
    private readonly TextWriter _output;
    private readonly string _characters;
    private readonly ILogger<GameEntry>? _logger;

    /// <summary>The entrance of the game <paramref name="reader"/> reads, through <paramref name="windows"/>.</summary>
    /// <param name="reader">The game's memory.</param>
    /// <param name="windows">The game's window, its input and its pictures.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="difficulties">The difficulty each character plays.</param>
    /// <param name="log">The bot's log (the entry's pictures).</param>
    /// <param name="data">The bot's folder: the pictures go in its <c>screenshots</c> folder.</param>
    /// <param name="output">Where the run's own lines go (the console).</param>
    /// <param name="logger">The entry's log lines.</param>
    /// <param name="characters">The folder of the saved characters (<see cref="SavedCharacters.Folder"/> when null).</param>
    public GameEntrance(GameReader reader, IGameEntryWindows windows, IGameClock clock, ChosenDifficulties difficulties, ActivityLog log,
        DataFolder data, TextWriter output, ILogger<GameEntry>? logger = null, string? characters = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(windows);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(difficulties);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(output);
        (_reader, _windows, _clock, _difficulties, _log, _output, _logger) = (reader, windows, clock, difficulties, log, output, logger);
        _pictures = Path.Combine(data.Path, "screenshots");
        _characters = characters ?? SavedCharacters.Folder;
    }

    /// <summary>
    /// Which character to play, and the class to make them as when there is none of that name (null: the offline character
    /// played last, as before).
    /// </summary>
    public CharacterChoice? Character { get; init; }

    /// <summary>
    /// Gets them into an offline game (a read-only look only checks that the character is in one): the game the character is in, or null when
    /// there is none to play, said on the output with why.
    /// </summary>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<MapContext?> EnterAsync(CancellationToken cancellationToken = default)
    {
        // On the title screen ("Press any key to begin", a game just started): a key until the character selection.
        var justStarted = !_windows.IsReadOnly && _reader.ReadMapContext() is null && !_reader.IsInCharacterSelection() && !_reader.IsInCharacterCreation();
        if (justStarted)
        {
            // (Stage 26: the library's GameEntry, a key a second for up to two minutes.)
            var titleWindow = _windows.Open();
            var title = new GameEntry(_reader, titleWindow.Input, titleWindow.Area, _clock, _difficulties, logger: _logger);
            await title.PassTitleScreenAsync(TimeSpan.FromMinutes(2), cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        // Another character than the one wanted in the game: out to the character selection, to choose them.
        if (!_windows.IsReadOnly && Character?.Name is { } wanted && _reader.IsInGame() && _reader.ReadMainPlayer()?.Name is { } playing && playing != wanted)
        {
            var leaveWindow = _windows.Open();
            var leave = new GameEntry(_reader, leaveWindow.Input, leaveWindow.Area, _clock, _difficulties, logger: _logger);
            _output.WriteLine($"[{DateTime.Now:HH:mm:ss}] In a game with \"{playing}\", \"{wanted}\" wanted: Save and Exit.");
            await leave.LeaveToCharacterSelectionAsync(cancellationToken).ConfigureAwait(false);
        }

        // The right character in a game on another difficulty than the one wanted: out of it too, to begin one there.
        if (!_windows.IsReadOnly && Character?.Difficulty is { } difficulty && _reader.ReadMapContext() is { } current && current.Difficulty != difficulty)
        {
            var leaveWindow = _windows.Open();
            var leave = new GameEntry(_reader, leaveWindow.Input, leaveWindow.Area, _clock, _difficulties, logger: _logger);
            _output.WriteLine($"[{DateTime.Now:HH:mm:ss}] In a game on {current.Difficulty}, {difficulty} wanted: Save and Exit.");
            await leave.LeaveToCharacterSelectionAsync(cancellationToken).ConfigureAwait(false);
        }

        // The character wanted, chosen at the character selection, or made when this computer has no save of them.
        if (!_windows.IsReadOnly && Character?.Name is { } name && _reader.ReadMapContext() is null
            && (_reader.IsInCharacterSelection() || _reader.IsInCharacterCreation()))
        {
            var chooseWindow = _windows.Open();
            var choose = new GameEntry(_reader, chooseWindow.Input, chooseWindow.Area, _clock, _difficulties,
                reason => EntryShot(chooseWindow, reason), _logger);
            if (SavedCharacters.IsOffline(name, _characters))
            {
                // (Left at the character creation by an earlier run: back to the selection first.)
                if (_reader.IsInCharacterCreation())
                    await choose.BackToCharacterSelectionAsync(cancellationToken).ConfigureAwait(false);
                if (!await choose.SelectOfflineCharacterAsync(name, cancellationToken).ConfigureAwait(false))
                {
                    _output.WriteLine($"[{DateTime.Now:HH:mm:ss}] \"{name}\" could not be selected: not starting a game.");
                    return null;
                }
            }
            else if (Character.CreateAs is { } @class)
            {
                if (!await choose.CreateOfflineCharacterAsync(name, @class, cancellationToken).ConfigureAwait(false))
                {
                    _output.WriteLine($"[{DateTime.Now:HH:mm:ss}] \"{name}\", a new {@class}, could not be made: not starting a game.");
                    return null;
                }
            }
            else
            {
                _output.WriteLine($"[{DateTime.Now:HH:mm:ss}] No offline character \"{name}\" on this computer, and no class to make them as: not starting a game.");
                return null;
            }
        }

        // At the character selection (a run stopped between Save and Exit and Play, or the game just started): into a game
        // first, with an offline character of this computer only (its .d2s saved here): the Online tab after a fresh
        // Battle.net sign-in had the bot start a game with an online character, the memory flag reading offline. Another
        // selection (an online character) is changed to the offline character played last; failing that, nothing starts.
        if (!_windows.IsReadOnly && _reader.ReadMapContext() is null && _reader.IsInCharacterSelection())
        {
            var startWindow = _windows.Open();
            var entry = new GameEntry(_reader, startWindow.Input, startWindow.Area, _clock, _difficulties,
                reason => EntryShot(startWindow, reason), _logger);
            if (!SavedCharacters.IsOffline(_reader.ReadCharacterSelectionName(), _characters))
            {
                if (!await entry.SelectOfflineCharacterAsync(SavedCharacters.LastPlayed(_characters), cancellationToken: cancellationToken).ConfigureAwait(false)
                    && !await entry.SelectOfflineCharacterAsync(null, cancellationToken: cancellationToken).ConfigureAwait(false))
                {
                    StartShot("no-offline-character-selected");
                    _output.WriteLine($"[{DateTime.Now:HH:mm:ss}] The selected character \"{_reader.ReadCharacterSelectionName()}\" is not an offline character of this computer, and no offline one could be selected: not starting a game. Choose the Offline tab and an offline character.");
                    return null;
                }

                StartShot("offline-character-selected");
            }

            try
            {
                var on = Character?.Difficulty ?? entry.HighestOpen();
                await entry.EnterOnAsync(on, cancellationToken).ConfigureAwait(false);
                // (A game just started holds no save until it first writes one, and every waypoint the character has looks missing until then: four minutes of journeys to waypoints long
                // theirs, and the Summoner done before gone for again; run4681 14:03:46-14:07:51, 2 January 2027. It writes one as the character leaves.)
                if (justStarted && _reader.ReadMapContext() is not null && _reader.ReadSaveOf(_reader.ReadMainPlayer()?.Name) is null)
                {
                    _output.WriteLine($"[{DateTime.Now:HH:mm:ss}] The game was just started and has written no save yet, so the character's waypoints are not known: out and in again, as it writes one then.");
                    if (await entry.LeaveToCharacterSelectionAsync(cancellationToken).ConfigureAwait(false))
                        await entry.EnterOnAsync(on, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (AutomationStoppedException e)
            {
                _output.WriteLine($"[{DateTime.Now:HH:mm:ss}] No game from the character selection: {e.Message}");
            }
        }

        if (_reader.ReadMapContext() is not { } context)
        {
            // A picture of what the game shows instead (a menu, an error), for seeing why.
            if (Picture("not-in-a-game") is { } outside)
                _output.WriteLine($"Screenshot: {outside}");
            _output.WriteLine("Not in a game: start one with the character first.");
            return null;
        }

        if (_reader.IsOnline() || !SavedCharacters.IsOffline(_reader.ReadMainPlayer()?.Name, _characters))
        {
            _output.WriteLine($"This bot is for offline games only (\"{_reader.ReadMainPlayer()?.Name}\" has no offline save here).");
            return null;
        }

        return context;
    }

    // Pictures of the character selection (the trail starts only in a game), for checking the steps above.
    private void StartShot(string moment)
    {
        if (Picture(moment) is { } path)
            _output.WriteLine($"[{DateTime.Now:HH:mm:ss}] Screenshot: {path}");
    }

    // A picture of the game saved under its moment: its path, or null when none could be taken.
    private string? Picture(string moment)
    {
        var path = Path.Combine(_pictures, $"{DateTime.Now:yyyyMMdd-HHmmss}-{moment}.jpg");
        try
        {
            _windows.Capture().SaveJpeg(path, quality: 80);
            return path;
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    // (Stage 69: the library's GameEntry over this window; its failure screenshots are taken here at once, named and logged
    // as the GameScreenshots name them: no play waits on them.)
    private void EntryShot(GameEntryWindow window, string reason)
    {
        var name = string.Concat(reason.Select(c => char.IsLetterOrDigit(c) ? c : '-')).Trim('-');
        var prefix = $"{DateTime.Now:yyyyMMdd-HHmmss}";
        var path = Path.Combine(_pictures, name.Length == 0 ? $"{prefix}.jpg" : $"{prefix}-{name[..Math.Min(name.Length, 60)]}.jpg");
        // (The lines as the GameScreenshots write them: "Screenshot: path" once the picture is captured, "No screenshot saved
        // at path" when the file could not be written, "No screenshot" when the capture failed.)
        Screenshot shot;
        try
        {
            Directory.CreateDirectory(_pictures);
            shot = window.Capture();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _log.Write($"No screenshot: {e.Message}");
            return;
        }

        _log.Write($"Screenshot: {path}");
        try
        {
            shot.SaveJpeg(path, quality: 80);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.Write($"No screenshot saved at {path}: {e.Message}");
        }
    }
}
