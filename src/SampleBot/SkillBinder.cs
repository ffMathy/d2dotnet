using D2Dotnet;
using D2Dotnet.Game;
using D2Dotnet.Screen;

/// <summary>
/// Binds skills to the game's skill hotkeys the way a player does: opens the right skill's selection (a click on the
/// right skill button), points at a skill's icon and presses the key. The icons' places depend on the skills the
/// character has, so they are found in a picture of the open selection (what changed from before it opened, in icon
/// sized squares) and told apart by binding each in turn to a spare key and reading which skill that key got.
/// </summary>
internal static class SkillBinder
{

    // The right skill button on the HUD, as a share of the client's height from the centre's x and from the top:
    // measured at 2189x1387 (its centre at 1185, 1335).
    private const double RightButtonX = 0.0652, RightButtonY = 0.9625;

    // A skill icon in the selection: 98 of 2160 reference pixels (the HD layouts), so about 0.045 of the height.
    private const double IconShare = 98.0 / 2160;

    /// <summary>
    /// Binds every skill of <paramref name="skills"/> the character has and has not bound yet to a free hotkey slot.
    /// Returns how many were bound.
    /// </summary>
    public static int Bind(Bot bot, IEnumerable<SkillId> skills)
    {
        var player = bot.Player();
        var keys = bot.Reader.ReadKeyBindings();
        var had = skills.Where(s => player.Skills.ContainsKey(s)).Distinct().ToList();
        if (had.All(s => keys.Skills.Any(b => b.Skill == s)))
            return 0;

        // Binding a skill to a key takes it off its old key, so probing the icons undoes earlier bindings: each skill
        // goes back to the slot it had, the new ones to slots that have a key and no skill (the last of those probes).
        var slotOf = new Dictionary<SkillId, int>();
        for (var i = 0; i < keys.Skills.Count; i++)
        {
            if (had.Contains(keys.Skills[i].Skill))
                slotOf.TryAdd(keys.Skills[i].Skill, i);
        }

        // Free: a slot with a key and no wanted skill (an earlier probe leaves a stray skill such as Attack in it).
        var free = Enumerable.Range(0, keys.Skills.Count)
            .Where(i => !had.Contains(keys.Skills[i].Skill) && Bot.KeyOf(keys.Skills[i].Keys) is not null).ToList();
        if (free.Count < 2)
            return 0;
        var probeSlot = free[^1];
        foreach (var skill in had.Where(s => !slotOf.ContainsKey(s)))
        {
            if (free.Count <= 1)
                break;
            slotOf[skill] = free[0];
            free.RemoveAt(0);
        }

        // Written into the game's binding table (the skill id, and 0 for bound): the skill selection's way, a key on the
        // hovered icon, took nothing since the bot's hover is not seen in that menu (twelve seconds of probing at every
        // town visit, and the probes took Teleport, Fire Ball and the tome off their keys).
        if (bot.Input.Hook is not { } hook)
            return 0;
        var bound = 0;
        foreach (var (skill, slot) in slotOf.Where(p => keys.Skills[p.Value].Skill != p.Key))
        {
            var address = bot.Reader.SkillKeyBindingAddress(slot);
            var entry = bot.Reader.Process.ReadBytes(address, 0x1c);
            BitConverter.TryWriteBytes(entry.AsSpan(0), (int)skill);
            BitConverter.TryWriteBytes(entry.AsSpan(8), 0);
            hook.WriteGame(address, entry);
            Clock.Sleep(TimeSpan.FromMilliseconds(50), "SkillBinder.Bind");
            if (bot.Reader.ReadKeyBindings().Skills[slot].Skill == skill)
            {
                Bot.Log($"Bound {skill} to slot {slot + 1}.");
                bound++;
            }
            else
            {
                bot.Failure($"Could not bind {skill} to slot {slot + 1} (it holds {bot.Reader.ReadKeyBindings().Skills[slot].Skill}).");
            }
        }

        bot.ClosePanels();
        bot.RefreshKeys();
        return bound;
    }

    // Opens the right skill's selection: a click on its button; the game says so through the SkillSelect panel flag.
    private static bool Open(Bot bot)
    {
        var (x, y, width, height) = bot.Window.ClientArea();
        bot.Input.AimAt((x + width / 2 + (int)(RightButtonX * height), y + (int)(RightButtonY * height)));
        bot.Input.LeftClick();
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline && !bot.Reader.ReadMenus().SkillSelect)
            Clock.Sleep(TimeSpan.FromMilliseconds(100), "SkillBinder.Open");
        Clock.Sleep(TimeSpan.FromMilliseconds(300), "SkillBinder.Open");
        return bot.Reader.ReadMenus().SkillSelect;
    }

    /// <summary>
    /// The screen centres of the icons that appeared between the two pictures: blocks of the right half above the HUD
    /// that changed, grouped into icon-sized squares.
    /// </summary>
    internal static List<(int X, int Y)> FindIcons(Screenshot before, Screenshot after, (int X, int Y, int Width, int Height) client, bool leftHalf = false)
    {
        var icon = IconShare * after.Height;
        var block = Math.Max(2, (int)(icon / 6));
        int columns = after.Width / block, rows = after.Height / block;
        var changed = new bool[columns, rows];
        for (var bx = leftHalf ? 0 : columns / 2; bx < (leftHalf ? columns / 2 : columns); bx++)
        {
            for (var by = 0; by < rows * 92 / 100; by++)
            {
                var difference = 0;
                for (var i = 0; i < block; i += 2)
                {
                    for (var j = 0; j < block; j += 2)
                    {
                        var (r1, g1, b1) = before[bx * block + i, by * block + j];
                        var (r2, g2, b2) = after[bx * block + i, by * block + j];
                        difference += Math.Abs(r1 - r2) + Math.Abs(g1 - g2) + Math.Abs(b1 - b2);
                    }
                }

                changed[bx, by] = difference > 30 * (block / 2) * (block / 2);
            }
        }

        // Connected groups of changed blocks that are about one icon wide and high (titles are wider, flat bars lower).
        var seen = new bool[columns, rows];
        var centres = new List<(int X, int Y)>();
        for (var bx = 0; bx < columns; bx++)
        {
            for (var by = 0; by < rows; by++)
            {
                if (!changed[bx, by] || seen[bx, by])
                    continue;
                var stack = new Stack<(int, int)>([(bx, by)]);
                seen[bx, by] = true;
                int minX = bx, maxX = bx, minY = by, maxY = by;
                while (stack.Count > 0)
                {
                    var (cx, cy) = stack.Pop();
                    (minX, maxX, minY, maxY) = (Math.Min(minX, cx), Math.Max(maxX, cx), Math.Min(minY, cy), Math.Max(maxY, cy));
                    foreach (var (nx, ny) in new[] { (cx + 1, cy), (cx - 1, cy), (cx, cy + 1), (cx, cy - 1) })
                    {
                        if (nx >= 0 && ny >= 0 && nx < columns && ny < rows && changed[nx, ny] && !seen[nx, ny])
                        {
                            seen[nx, ny] = true;
                            stack.Push((nx, ny));
                        }
                    }
                }

                // A row of icons touching each other is one group: cut it into icon-sized cells.
                double width = (maxX - minX + 1) * block, height = (maxY - minY + 1) * block;
                if (height < icon * 0.6 || width < icon * 0.6)
                    continue;
                var across = Math.Max(1, (int)Math.Round(width / (icon + 4)));
                var down = Math.Max(1, (int)Math.Round(height / (icon + 4)));
                for (var i = 0; i < across; i++)
                {
                    for (var j = 0; j < down; j++)
                    {
                        var px = minX * block + (i + 0.5) * width / across;
                        var py = minY * block + (j + 0.5) * height / down;
                        centres.Add((client.X + (int)(px * client.Width / after.Width), client.Y + (int)(py * client.Height / after.Height)));
                    }
                }
            }
        }

        return centres;
    }

    /// <summary>
    /// Makes the plain attack the left skill when it is not (it was Throw, and in town a click on her corpse threw instead
    /// of picking it up: "Not in town", and the bot stopped): the left skill's selection opened, its icons found in a
    /// picture of it, and each clicked in turn until the left skill reads Attack. True when it does.
    /// </summary>
    public static bool MakeLeftAttack(Bot bot)
    {
        if (bot.Player().LeftSkill is SkillId.AttackSkill)
            return true;
        var was = bot.Player().LeftSkill;
        var client = bot.Window.ClientArea();
        var button = (client.X + client.Width / 2 - (int)(RightButtonX * client.Height), client.Y + (int)(RightButtonY * client.Height));
        bool OpenLeft()
        {
            bot.Input.AimAt(button);
            bot.Input.LeftClick();
            var deadline = DateTime.UtcNow.AddSeconds(2);
            while (DateTime.UtcNow < deadline && !bot.Reader.ReadMenus().SkillSelect)
                Clock.Sleep(TimeSpan.FromMilliseconds(100), "SkillBinder.OpenLeft");
            Clock.Sleep(TimeSpan.FromMilliseconds(300), "SkillBinder.OpenLeft");
            return bot.Reader.ReadMenus().SkillSelect;
        }

        bot.ClosePanels();
        var before = GameScreen.Capture(bot.Window.Handle);
        if (!OpenLeft())
        {
            Bot.Log($"The left skill is {was}: its selection did not open.");
            return false;
        }

        var icons = FindIcons(before, GameScreen.Capture(bot.Window.Handle), client, leftHalf: true)
            .OrderBy(i => Math.Abs(i.X - button.Item1) + Math.Abs(i.Y - button.Item2)).ToList();
        Bot.Log($"The left skill is {was}: {icons.Count} icons in its selection, tried in turn for Attack.");
        for (var i = 0; i < icons.Count && i < 24; i++)
        {
            if (i > 0 && !bot.Reader.ReadMenus().SkillSelect && !OpenLeft())
                break;
            bot.Input.AimAt(icons[i]);
            bot.Input.LeftClick();
            Clock.Sleep(TimeSpan.FromMilliseconds(400), "SkillBinder.MakeLeftAttack");
            if (bot.Player().LeftSkill is SkillId.AttackSkill)
            {
                bot.ClosePanels();
                Bot.Log($"The left skill is Attack again (the icon at {icons[i]}).");
                return true;
            }
        }

        bot.ClosePanels();
        Bot.Log($"Could not make Attack the left skill: it is {bot.Player().LeftSkill}.");
        return false;
    }
}
