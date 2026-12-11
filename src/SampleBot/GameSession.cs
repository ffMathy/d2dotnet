using D2Dotnet;
using D2Dotnet.Game;

/// <summary>
/// Leaving the game and starting a new one with the same character (a new game brings the monsters back; a
/// single-player character keeps its map seed), through the
/// pause menu, the character screen's Play and the difficulty choice. Positions are from the HD layouts (a 2160-pixel
/// reference); each step is checked through memory, and where a layout leaves the position open the bot tries
/// points until the step works. In a running game the first points tried worked: Save and Exit 130 above the centre,
/// Play at x -730, Normal at (-32, -170).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>pauselayouthd.json: the buttons are a table at the window's centre from 340 above it, rows 140 high: Options,
/// Save and Exit Game (130 above the centre), Return to Game.</item>
/// <item>mainmenupanelhd.json: QuickPlayButton ("Play") at the window's horizontal centre plus x -1010, y 1865 (its
/// width is the image's, not given: the points along it are tried).</item>
/// <item>characterdifficultymodalhd.json: a modal at the window's centre; Normal, Nightmare and Hell are its first
/// buttons, 131 apart (where inside the frame is tried).</item>
/// </list>
/// </remarks>
internal static class GameSession
{
    private const double ReferenceHeight = 2160;

    /// <summary>
    /// Saves and exits, then starts a new game with the same character: on <paramref name="difficulty"/> when given, else
    /// on the difficulty of the game left.
    /// </summary>
    public static void NewGame(Bot bot, Difficulty? difficulty = null)
    {
        var playOn = difficulty ?? bot.Reader.ReadMapContext()?.Difficulty ?? HighestOpen();
        // Never out of a game with her corpse lying in town unclaimed (another death could cost it): picked up first.
        if (bot.Reader.ReadMainPlayer() is { } alive && (alive.GetStat(StatId.Life) ?? 0) > 0 && alive.Area == bot.Town
            && bot.Reader.ReadPlayers().Any(p => p.IsCorpse))
        {
            Bot.Log("Her corpse lies in town: picked up before leaving the game.");
            bot.PickUpCorpse();
        }

        Bot.Log(difficulty is null ? "Starting a new game, so the monsters come back." : $"Starting a new game on {playOn}.");
        SaveAndExit(bot);
        Play(bot, playOn);
        if (!WaitUntil(() => bot.Reader.IsInGame() && bot.Reader.ReadMapContext() is not null, seconds: 30))
            throw new BotStopped("The new game did not start.");
        // The player is in memory before the loading screen goes: wait for it, and for the player to stand in town.
        WaitUntil(() => !bot.Reader.ReadMenus().LoadingScreen && bot.Reader.ReadMainPlayer() is { Area: not AreaId.None }, seconds: 30);
        Clock.Sleep(TimeSpan.FromMilliseconds(1500), "GameSession.NewGame");
        WaitUntil(() => !bot.Reader.ReadMenus().LoadingScreen, seconds: 15);
        Bot.Log($"In a new game: seed 0x{bot.Reader.ReadMapContext()!.Value.Seed:X8}.");
        // The game loads the character's saved hotkeys with a new game: the bot's own bound again.
        bot.BindSkillKeys();
        // A corpse comes to town with a new game: picked up at once, whatever led here (a death while leaving too).
        if (bot.Reader.ReadPlayers().Any(p => p.IsCorpse) || CorpseGuard.Pending)
            bot.PickUpCorpse();
    }

    /// <summary>
    /// From the character selection (a run stopped between Save and Exit and Play): Play, and waits until in the game.
    /// False when not at the character selection, or online.
    /// </summary>
    public static bool EnterFromCharacterSelection(Bot bot)
    {
        if (!bot.Reader.IsInCharacterSelection() || bot.Reader.IsOnline())
            return false;
        var difficulty = HighestOpen();
        Bot.Log($"At the character selection: starting a game on {difficulty}.");
        Play(bot, difficulty);
        if (!WaitUntil(() => bot.Reader.IsInGame() && bot.Reader.ReadMapContext() is not null, seconds: 30))
            return false;
        WaitUntil(() => !bot.Reader.ReadMenus().LoadingScreen && bot.Reader.ReadMainPlayer() is { Area: not AreaId.None }, seconds: 30);
        Clock.Sleep(TimeSpan.FromMilliseconds(1500), "GameSession.EnterFromCharacterSelection");
        WaitUntil(() => !bot.Reader.ReadMenus().LoadingScreen, seconds: 15);
        return true;
    }

    /// <summary>
    /// A test of <see cref="SelectOfflineCharacter"/> (--test-character-selection): Save and Exit, then the Online tab
    /// and its first character, as when someone played online in between. True when an online character is selected.
    /// </summary>
    public static bool LeaveForOnlineSelection(Bot bot)
    {
        SaveAndExit(bot);
        ClickFromRight(bot, x: -566, y: 104);
        Clock.Sleep(TimeSpan.FromMilliseconds(1500), "GameSession.LeaveForOnlineSelection");
        ClickFromRight(bot, x: -418, y: 232);
        Clock.Sleep(TimeSpan.FromMilliseconds(1000), "GameSession.LeaveForOnlineSelection");
        var selected = bot.Reader.ReadCharacterSelectionName();
        Bot.Log($"Test: the Online tab, its first character selected: \"{selected}\" (online flag {bot.Reader.IsOnline()}).");
        return !SavedCharacters.IsOffline(selected);
    }

    /// <summary>
    /// At the character selection, selects the offline character <paramref name="name"/> (any offline character of
    /// this computer when null): the Offline tab, then the characters of its list one by one until the selection is
    /// the one wanted. True when it is selected.
    /// </summary>
    /// <remarks>
    /// characterselectpanelhd.json: the panel is anchored at the window's right edge, its background 801 to the left.
    /// The tabs (Online, Offline; 332 by 71, overlapping by 1) start at x 145 - 75 and y 29 + 40 of the background, so
    /// the Offline tab's centre is 234 left of the right edge and 104 down. The list starts at x 77, y 140 of the
    /// background, items 612 by 184: item i's centre is 418 left of the right edge and 232 + 184 i down. A click
    /// selects an item (a double click would start the game).
    /// </remarks>
    public static bool SelectOfflineCharacter(Bot bot, string? name)
    {
        bool Wanted() => bot.Reader.ReadCharacterSelectionName() is var selected
                         && (name is null ? SavedCharacters.IsOffline(selected) : selected == name);

        if (!bot.Reader.IsInCharacterSelection())
            return false;
        if (Wanted())
            return true;

        Bot.Log($"The character selection shows \"{bot.Reader.ReadCharacterSelectionName()}\": choosing the Offline tab and {(name is null ? "an offline character" : $"\"{name}\"")}.");
        foreach (var y in new[] { 104, 90, 118 })
        {
            ClickFromRight(bot, x: -234, y);
            Clock.Sleep(TimeSpan.FromMilliseconds(700), "GameSession.SelectOfflineCharacter");
            for (var item = 0; item < 8; item++)
            {
                ClickFromRight(bot, x: -418, y: 232 + 184 * item);
                if (WaitUntil(Wanted, seconds: 1))
                {
                    Bot.Log($"Selected \"{bot.Reader.ReadCharacterSelectionName()}\" in the Offline tab (item {item + 1} of its list).");
                    Clock.Sleep(TimeSpan.FromMilliseconds(500), "GameSession.SelectOfflineCharacter");
                    return true;
                }
            }
        }

        Bot.Log($"Could not select {(name is null ? "an offline character" : $"\"{name}\"")}: \"{bot.Reader.ReadCharacterSelectionName()}\" is selected.");
        return false;
    }

    private static void SaveAndExit(Bot bot)
    {
        // Tries for up to 45 s: dead as it leaves (a boss's last blow), Escape first brings her back in town; the menu's
        // button is clicked only once the menu is open. (Into town after a death is a loading screen of 10 s and more,
        // which takes no Escape: three quick tries all went into it, and the bot stopped, twice.)
        var until = DateTime.UtcNow.AddSeconds(45);
        while (DateTime.UtcNow < until)
        {
            bot.CloseDialog();
            if (bot.Reader.ReadMainPlayer() is { } dead && (dead.GetStat(StatId.Life) ?? 0) == 0)
            {
                // (One Esc and an 8-second wait left her dead three times over, and the bot stopped.)
                Bot.Log("Dead while leaving the game: back in town first.");
                bot.ComeBackFromDeath();
                Clock.Sleep(TimeSpan.FromMilliseconds(1500), "GameSession.SaveAndExit");
            }

            bot.WaitWhileLoading();
            bot.Input.PressKey(Interop.VkEscape);
            if (!WaitUntil(() => bot.Reader.ReadMenus().QuitMenu, seconds: 2))
                continue;
            Clock.Sleep(TimeSpan.FromMilliseconds(300), "GameSession.SaveAndExit");
            Click(bot, x: 0, y: -130, anchorY: 0.5);
            if (WaitUntil(() => !bot.Reader.IsInGame(), seconds: 15))
                break;
        }

        if (bot.Reader.IsInGame())
            throw new BotStopped("Save and Exit did not leave the game.");
        WaitUntil(() => bot.Reader.IsInCharacterSelection(), seconds: 15);
        Clock.Sleep(TimeSpan.FromMilliseconds(1500), "GameSession.SaveAndExit");
    }

    /// <summary>A new game on <paramref name="difficulty"/>; true once in it.</summary>
    public static bool NewGameOn(Bot bot, Difficulty difficulty)
    {
        NewGame(bot, difficulty);
        return bot.Reader.ReadMapContext()?.Difficulty == difficulty;
    }

    /// <summary>
    /// The difficulty the bot last chose (kept in a file, for a run that starts at the character selection); Normal at
    /// first. (Not the save's progression byte: the game's version 105 saves hold 255 there.)
    /// </summary>
    public static Difficulty HighestOpen() => BotStores.ChosenDifficulty.Load(); // (difficulty.txt)

    /// <summary>
    /// From the character selection (after the end cinematic): Play on <paramref name="difficulty"/>, and waits until in
    /// the game. False when the game did not start.
    /// </summary>
    public static bool StartFromCharacterSelection(Bot bot, Difficulty difficulty)
    {
        Bot.Log($"At the character selection: starting a game on {difficulty}.");
        Play(bot, difficulty);
        if (!WaitUntil(() => bot.Reader.IsInGame() && bot.Reader.ReadMapContext() is not null, seconds: 30))
            return false;
        WaitUntil(() => !bot.Reader.ReadMenus().LoadingScreen && bot.Reader.ReadMainPlayer() is { Area: not AreaId.None }, seconds: 30);
        Clock.Sleep(TimeSpan.FromMilliseconds(1500), "GameSession.StartFromCharacterSelection");
        WaitUntil(() => !bot.Reader.ReadMenus().LoadingScreen, seconds: 15);
        Bot.Log($"In a new game on {bot.Reader.ReadMapContext()?.Difficulty}.");
        bot.BindSkillKeys();
        return true;
    }

    // Play, then the difficulty when the character can choose one (Normal, Nightmare and Hell 131 apart).
    private static void Play(Bot bot, Difficulty difficulty)
    {
        // Up to three rounds: a character screen just past the title (a game just started) takes no clicks for a while.
        for (var round = 0; round < 3 && !bot.Reader.IsWidgetShown("CharacterDifficultyModal") && !bot.Reader.IsInGame(); round++)
        {
            foreach (var x in new[] { -730, -1010 + 150, -500, -900, -300 })
            {
                Click(bot, x, y: 1865 + 70, anchorY: 0);
                if (WaitUntil(() => bot.Reader.IsWidgetShown("CharacterDifficultyModal") || bot.Reader.IsInGame(), seconds: 3))
                    break;
            }
        }

        if (bot.Reader.IsInGame())
            return; // a character with Normal only goes straight in
        if (!bot.Reader.IsWidgetShown("CharacterDifficultyModal"))
            throw new BotStopped("Play did not open the difficulty choice.");

        bot.Screenshot($"choosing-{difficulty}");
        var row = 131 * (int)difficulty;
        foreach (var y in new[] { -170, -200, -140, -110, -230 })
        {
            Click(bot, x: -32, y + row, anchorY: 0.5);
            if (WaitUntil(() => !bot.Reader.IsWidgetShown("CharacterDifficultyModal"), seconds: 3))
            {
                BotStores.ChosenDifficulty.Save(difficulty);
                return;
            }
        }

        throw new BotStopped($"Could not choose {difficulty}.");
    }

    // A click at the window's horizontal centre plus x, and anchorY of its height plus y (reference pixels).
    private static void Click(Bot bot, int x, int y, double anchorY)
    {
        var (left, top, width, height) = bot.Window.ClientArea();
        var s = height / ReferenceHeight;
        bot.Input.AimAt(((int)Math.Round(left + width / 2.0 + x * s), (int)Math.Round(top + height * anchorY + y * s)));
        bot.Input.LeftClick();
    }

    // A click x from the window's right edge and y from its top (reference pixels).
    private static void ClickFromRight(Bot bot, int x, int y)
    {
        var (left, top, width, height) = bot.Window.ClientArea();
        var s = height / ReferenceHeight;
        bot.Input.AimAt(((int)Math.Round(left + width + x * s), (int)Math.Round(top + y * s)));
        bot.Input.LeftClick();
    }

    private static bool WaitUntil(Func<bool> condition, int seconds)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
                return true;
            Clock.Sleep(TimeSpan.FromMilliseconds(250), "GameSession.WaitUntil");
        }

        return condition();
    }
}
