using D2Dotnet;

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

    /// <summary>Saves and exits, then starts a new game on Normal with the same character.</summary>
    public static void NewGame(Bot bot)
    {
        // Never out of a game with her corpse lying in town unclaimed (another death could cost it): picked up first.
        if (bot.Reader.ReadMainPlayer() is { } alive && (alive.GetStat(StatId.Life) ?? 0) > 0 && alive.Area == bot.Town
            && bot.Reader.ReadPlayers().Any(p => p.IsCorpse))
        {
            Bot.Log("Her corpse lies in town: picked up before leaving the game.");
            bot.PickUpCorpse();
        }

        Bot.Log("Starting a new game, so the monsters come back.");
        SaveAndExit(bot);
        Play(bot);
        if (!WaitUntil(() => bot.Reader.IsInGame() && bot.Reader.ReadMapContext() is not null, seconds: 30))
            throw new BotStopped("The new game did not start.");
        // The player is in memory before the loading screen goes: wait for it, and for the player to stand in town.
        WaitUntil(() => !bot.Reader.ReadMenus().LoadingScreen && bot.Reader.ReadMainPlayer() is { Area: not AreaId.None }, seconds: 30);
        Thread.Sleep(1500);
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
        Bot.Log("At the character selection: starting a game.");
        Play(bot);
        if (!WaitUntil(() => bot.Reader.IsInGame() && bot.Reader.ReadMapContext() is not null, seconds: 30))
            return false;
        WaitUntil(() => !bot.Reader.ReadMenus().LoadingScreen && bot.Reader.ReadMainPlayer() is { Area: not AreaId.None }, seconds: 30);
        Thread.Sleep(1500);
        WaitUntil(() => !bot.Reader.ReadMenus().LoadingScreen, seconds: 15);
        return true;
    }

    private static void SaveAndExit(Bot bot)
    {
        // Up to three tries: dead as it leaves (a boss's last blow), Escape first brings her back in town; the menu's
        // button is clicked only once the menu is open.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            bot.CloseDialog();
            if (bot.Reader.ReadMainPlayer() is { } dead && (dead.GetStat(StatId.Life) ?? 0) == 0)
            {
                // (One Esc and an 8-second wait left her dead three times over, and the bot stopped.)
                Bot.Log("Dead while leaving the game: back in town first.");
                bot.ComeBackFromDeath();
                Thread.Sleep(1500);
            }

            bot.Input.PressKey(Native.VkEscape);
            if (!WaitUntil(() => bot.Reader.ReadMenus().QuitMenu, seconds: 2))
                continue;
            Thread.Sleep(300);
            Click(bot, x: 0, y: -130, anchorY: 0.5);
            if (WaitUntil(() => !bot.Reader.IsInGame(), seconds: 15))
                break;
        }

        if (bot.Reader.IsInGame())
            throw new BotStopped("Save and Exit did not leave the game.");
        WaitUntil(() => bot.Reader.IsInCharacterSelection(), seconds: 15);
        Thread.Sleep(1500);
    }

    // Play, then Normal when the character can choose a difficulty.
    private static void Play(Bot bot)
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

        foreach (var y in new[] { -170, -200, -140, -110, -230 })
        {
            Click(bot, x: -32, y, anchorY: 0.5);
            if (WaitUntil(() => !bot.Reader.IsWidgetShown("CharacterDifficultyModal"), seconds: 3))
                return;
        }

        throw new BotStopped("Could not choose Normal.");
    }

    // A click at the window's horizontal centre plus x, and anchorY of its height plus y (reference pixels).
    private static void Click(Bot bot, int x, int y, double anchorY)
    {
        var (left, top, width, height) = bot.Window.ClientArea();
        var s = height / ReferenceHeight;
        bot.Input.AimAt(((int)Math.Round(left + width / 2.0 + x * s), (int)Math.Round(top + height * anchorY + y * s)));
        bot.Input.LeftClick();
    }

    private static bool WaitUntil(Func<bool> condition, int seconds)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
                return true;
            Thread.Sleep(250);
        }

        return condition();
    }
}
