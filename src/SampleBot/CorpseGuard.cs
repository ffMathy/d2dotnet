using D2Dotnet;
using D2Dotnet.Game;

/// <summary>
/// Never losing the gear on her corpse. A death leaves a marker on disk (when, where, and the gear she wore), so a run
/// stopped or killed while the corpse lies anywhere is caught by the next one: before anything else it brings her back
/// to life, gets the corpse to town (a new game brings it there) and picks it up. A new game picks up a corpse it finds
/// in town, every town visit looks for one, and after a pickup her gear is checked against what she wore.
/// </summary>
internal static class CorpseGuard
{
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "D2Dotnet");
    private static readonly string PendingFile = Path.Combine(Folder, "corpse-pending.txt");
    private static readonly string GearFile = Path.Combine(Folder, "gear.txt");

    /// <summary>True while a corpse of hers is waiting to be picked up (in this run or one before).</summary>
    public static bool Pending => File.Exists(PendingFile);

    /// <summary>What she wears, remembered (on disk) to check a picked-up corpse against.</summary>
    public static void RememberGear(Bot bot)
    {
        if (bot.Reader.ReadMainPlayer() is not { } player || (player.GetStat(StatId.Life) ?? 0) == 0)
            return;
        var gear = Gear(bot);
        // (Naked is no gear to remember: she may stand there just before picking up her corpse.)
        if (gear.Count == 0)
            return;
        Write(GearFile, string.Join('\n', gear));
    }

    /// <summary>She died: the marker written (where, when, and the gear remembered) before anything else happens.</summary>
    public static void Died(Bot bot, AreaId area)
    {
        if (Pending)
            return;
        var gear = File.Exists(GearFile) ? File.ReadAllText(GearFile) : "";
        Write(PendingFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} in {area}\n{gear}");
        Bot.Log($"A corpse to pick up (died in {area}): marked until it is.");
    }

    /// <summary>The corpse picked up: her gear checked against what she wore before dying, and the marker gone.</summary>
    public static void PickedUp(Bot bot)
    {
        if (!Pending)
            return;
        Thread.Sleep(1000);
        var before = File.ReadAllLines(PendingFile).Skip(1).Where(l => l.Length > 0).ToList();
        var now = Gear(bot);
        var missing = before.ToList();
        foreach (var item in now)
            missing.Remove(item);
        if (missing.Count > 0)
            bot.Failure($"The corpse is picked up, but she does not wear {string.Join(", ", missing)} again (worn now: {string.Join(", ", now)}).");
        else
            Bot.Log($"The corpse is picked up: all her gear is back ({now.Count} items).");
        File.Delete(PendingFile);
        RememberGear(bot);
    }

    /// <summary>
    /// At the start of a run, before anything else: dead, back to life; a corpse in town picked up; a corpse marked but
    /// not here (left in a level, or the game ended), a new game brings it to town to be picked up. Stops the bot when
    /// the corpse cannot be got back rather than playing on without the gear.
    /// </summary>
    public static void Recover(Bot bot)
    {
        // A game still loading first (started during a new game's load, the old game's corpse still read: "could
        // not be picked up", and the bot stopped).
        var loading = DateTime.UtcNow.AddSeconds(120);
        while (bot.Reader.ReadMenus().LoadingScreen && DateTime.UtcNow < loading)
            Thread.Sleep(250);
        if (bot.Reader.ReadMainPlayer() is { } dead && (dead.GetStat(StatId.Life) ?? 0) == 0)
        {
            Bot.Log("Dead at the start: back to life first.");
            Died(bot, dead.Area);
            if (!bot.ComeBackFromDeath())
                throw new BotStopped("Dead at the start, and Esc did not bring her back.");
        }

        var corpse = bot.Reader.ReadPlayers().Any(p => p.IsCorpse);
        if (!corpse && !Pending)
            return;
        Bot.Log(corpse ? "Her corpse lies here: picking it up before anything else." : $"A corpse is marked ({File.ReadLines(PendingFile).First()}): a new game, to bring it to town.");
        if (!corpse || bot.Player().Area != bot.Town)
            GameSession.NewGame(bot); // (it picks up the corpse it finds in town)
        else
            bot.PickUpCorpse();
        // Not taken in this game (the click on it was taken for an attack, "Not in town", seven tries, two runs in a
        // row): a new game puts it down again, up to twice.
        for (var game = 0; game < 2 && bot.Reader.ReadPlayers().Any(p => p.IsCorpse); game++)
        {
            Bot.Log($"The corpse was not taken in this game: a new game for it ({game + 1} of 2).");
            GameSession.NewGame(bot);
            if (bot.Reader.ReadPlayers().Any(p => p.IsCorpse))
                bot.PickUpCorpse();
        }

        if (bot.Reader.ReadPlayers().Any(p => p.IsCorpse))
            throw new BotStopped("Her corpse lies in town and could not be picked up: stopping rather than playing on without her gear.");
        if (Pending)
        {
            bot.Failure($"The marked corpse ({File.ReadLines(PendingFile).First()}) is not in town after a new game: its gear is lost.");
            File.Delete(PendingFile);
        }
    }

    private static List<string> Gear(Bot bot) =>
        bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped)
            .Select(i => $"{i.Quality} {i.Class}").OrderBy(s => s).ToList();

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(path, text);
    }
}
