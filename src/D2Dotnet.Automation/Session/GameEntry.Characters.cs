using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Session;

/// <summary>
/// Which character a run plays: the offline character <see cref="Name"/>, made first as a new offline character of the class
/// <see cref="CreateAs"/> when this computer has no save of that name. Null name: the offline character played last.
/// </summary>
/// <param name="Name">Their name (2 to 15 letters, as the game allows), or null for the one played last.</param>
/// <param name="CreateAs">The class the character is made as when there is no save of <paramref name="Name"/>; null: never made.</param>
public sealed record CharacterChoice(string? Name = null, CharacterClass? CreateAs = null)
{
    /// <summary>
    /// The difficulty the run starts on: a game the character is in on another one is left for it, and a game begun at the
    /// character selection is on it. Null: the game they are in, or the difficulty chosen last.
    /// </summary>
    public Difficulty? Difficulty { get; init; }
}

// The character's choice and making: the character creation screen (charactercreatepanelhd.json) and the selection's Create
// New button (characterselectpanelhd.json), from the game's HD layouts in its 2160-high units, as the rest of GameEntry.
public sealed partial class GameEntry
{
    /// <summary>
    /// At the character selection, makes a new offline character <paramref name="name"/> of <paramref name="class"/>: the
    /// Offline tab, Create New, the class, the name typed, Create; true once the character stands in their first game (a new character has
    /// Normal only, and Create takes them straight in).
    /// </summary>
    /// <remarks>
    /// The positions are the HD layouts': Create New 636 left of the right edge and 1815 down (the selection's background 801
    /// in from the right, its cover at 75 left and 40 down, the button at 240, 1775 of it); on the creation screen each class's
    /// figure is a rect 1300 high from 400 down, centred on the window (<see cref="ClassFigureX"/>), the name's box is at 1796
    /// down (the input container 50 up, the box at 1806 to 1886), and Create is 712 left of the right edge and 220 above the
    /// bottom (the right anchor's ToGame button).
    /// </remarks>
    public async Task<bool> CreateOfflineCharacterAsync(string name, CharacterClass @class, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!_reader.IsInCharacterSelection() && !_reader.IsInCharacterCreation())
            return false;
        Log(_logger, $"Making a new offline {@class}, \"{name}\".");
        if (!_reader.IsInCharacterCreation())
        {
            await ChooseOfflineTabAsync(cancellationToken).ConfigureAwait(false);
            // (The button's width is its picture's, not in the layout: points along it are tried.)
            foreach (var x in new[] { -471, -540, -400, -600 })
            {
                ClickFromRight(x, y: 1865);
                if (await WaitUntilAsync(_reader.IsInCharacterCreation, seconds: 2, cancellationToken: cancellationToken).ConfigureAwait(false))
                    break;
            }

            if (!_reader.IsInCharacterCreation())
            {
                _screenshot("no-character-creation");
                Log(_logger, "Create New did not open the character creation.");
                return false;
            }
        }

        // The class (a click on their figure), the name and Create, as one round tried again whole until the game leaves the
        // screen: the screen's camera moves in for its first seconds and drops what is sent meanwhile (run3603, 19 December
        // 2026: the class's click went unseen and "Velmora" came out "mora", and Create alone was tried again: "Choose a
        // class and set a name"). Nothing the reader has says which class is chosen or what the box holds; the game the character
        // enters says it.
        for (var round = 0; round < 6 && _reader.IsInCharacterCreation() && !_reader.IsInGame(); round++)
        {
            Click(ClassFigureX(@class), y: 1050, anchorY: 0);
            await _clock.DelayAsync(GameFrames.ClickTaken, "GameEntry.CreateCharacter", cancellationToken: cancellationToken).ConfigureAwait(false);
            Click(x: 0, y: 1796, anchorY: 0);
            // Whatever the box holds (a name of an earlier round) goes first: at most its 15 letters, taken before the name.
            for (var i = 0; i < 16; i++)
                _input.PressKey(VirtualKeys.Back);
            await _clock.DelayAsync(GameFrames.ClickTaken, "GameEntry.CreateCharacter", cancellationToken: cancellationToken).ConfigureAwait(false);
            _input.TypeText(name);
            if (round == 0)
                _screenshot($"creating-{name}");
            ClickFromRight(x: -412, y: 2010);
            if (await WaitUntilAsync(() => !_reader.IsInCharacterCreation() || _reader.IsInGame(), seconds: 3, cancellationToken: cancellationToken).ConfigureAwait(false))
                break;
            Log(_logger, $"Still at the character creation after round {round + 1}: the class, the name and Create again.");
        }

        if (!await WaitForGameAsync(cancellationToken).ConfigureAwait(false))
        {
            _screenshot($"not-created-{name}");
            Log(_logger, $"\"{name}\" was not made: {(_reader.IsInCharacterCreation() ? "still at the character creation (a name taken or not allowed?)" : "no game after Create")}.");
            return false;
        }

        await WaitForLoadAsync("GameEntry.CreateCharacter", cancellationToken).ConfigureAwait(false);
        // (A new character has Normal only: kept as theirs, not the difficulty another character played last.)
        Chose(Difficulty.Normal);
        var made = _reader.ReadMainPlayer();
        Log(_logger, $"Made \"{made?.Name}\", {(made?.Class is CharacterClass.Amazon or CharacterClass.Assassin ? "an" : "a")} {made?.Class}, and in their first game.");
        return made?.Name == name;
    }

    // Where the class's figure stands on the creation screen, from the window's centre (its rect's middle; the rects overlap
    // a little, the middles do not): charactercreatepanelhd.json's HDCharacterSelectorWidgets.
    internal static int ClassFigureX(CharacterClass @class) => @class switch
    {
        CharacterClass.Amazon => -1280,
        CharacterClass.Assassin => -940,
        CharacterClass.Necromancer => -590,
        CharacterClass.Barbarian => -200,
        CharacterClass.Paladin => 215,
        CharacterClass.Sorceress => 585,
        CharacterClass.Warlock => 915,
        CharacterClass.Druid => 1385,
        _ => throw new ArgumentOutOfRangeException(nameof(@class), @class, "No figure of this class on the creation screen."),
    };

    // The Offline tab (its centre 234 left of the right edge and 104 down; tried a little above and below).
    private async Task ChooseOfflineTabAsync(CancellationToken cancellationToken)
    {
        ClickFromRight(x: -234, y: 104);
        // (Kept: the tab's list is in nothing the reader has; a list not shown yet costs a second a click after it.)
        await _clock.DelayAsync(TimeSpan.FromMilliseconds(700), "GameEntry.OfflineTab", cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>From the character creation back to the character selection (Escape, as its Back button); true once there.</summary>
    public async Task<bool> BackToCharacterSelectionAsync(CancellationToken cancellationToken = default)
    {
        for (var i = 0; i < 3 && _reader.IsInCharacterCreation(); i++)
        {
            _input.PressKey(VirtualKeys.Escape);
            if (await WaitUntilAsync(_reader.IsInCharacterSelection, seconds: 3, cancellationToken: cancellationToken).ConfigureAwait(false))
                return true;
        }

        return _reader.IsInCharacterSelection();
    }

    /// <summary>
    /// One go at Save and Exit from the game's menu (Escape until it is up, then its button 130 above the centre): true once out
    /// of the game, false when <paramref name="stillLeaving"/>, asked with the menu up, called it off (the menu closed again),
    /// null when the menu did not open.
    /// </summary>
    internal async Task<bool?> SaveAndExitOnceAsync(Func<bool>? stillLeaving, CancellationToken cancellationToken)
    {
        // (Not when the menu is up already: the survival watch opens it for a flight, and a second Escape would close it.)
        if (!_reader.ReadMenus().QuitMenu)
            _input.PressKey(VirtualKeys.Escape);
        if (!await WaitUntilAsync(() => _reader.ReadMenus().QuitMenu, seconds: 2, cancellationToken: cancellationToken).ConfigureAwait(false))
            return null;
        if (stillLeaving is not null && !stillLeaving())
        {
            _input.PressKey(VirtualKeys.Escape);
            await WaitUntilAsync(() => !_reader.ReadMenus().QuitMenu, seconds: 2, cancellationToken: cancellationToken).ConfigureAwait(false);
            return false;
        }

        // (The menu's flag is seen up; its buttons take a click once drawn, and the click is tried again by the caller.)
        await _clock.DelayAsync(GameFrames.ClickTaken, "GameSession.SaveAndExit", cancellationToken: cancellationToken).ConfigureAwait(false);
        Click(x: 0, y: -130, anchorY: 0.5);
        return await WaitUntilAsync(() => !_reader.IsInGame(), seconds: 15, cancellationToken: cancellationToken).ConfigureAwait(false) ? true : null;
    }

    /// <summary>
    /// Out of the game the character is in, to the character selection (Save and Exit, tried for up to 45 s); true once there. For a run
    /// that wants another character than the one in the game; a game's own leaving (with their death and dialogs seen to) is
    /// <see cref="GameSessionManager.SaveAndExitAsync"/>.
    /// </summary>
    public async Task<bool> LeaveToCharacterSelectionAsync(CancellationToken cancellationToken = default)
    {
        var until = Now().AddSeconds(45);
        while (_reader.IsInGame() && Now() < until)
            await SaveAndExitOnceAsync(null, cancellationToken).ConfigureAwait(false);
        return await WaitUntilAsync(_reader.IsInCharacterSelection, seconds: 15, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
