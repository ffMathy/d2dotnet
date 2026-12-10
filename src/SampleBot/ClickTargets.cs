using D2Dotnet;
using D2Dotnet.Game;

/// <summary>
/// Where a unit is clicked: its spot (read from the game's memory) projected on screen, plus the point of its kind's
/// selection box, in the original game's pixels from the spot. The point comes from the game data (objects.txt's and
/// lvlwarp.txt's selection boxes), or, for a kind whose data point the game does not take (or that has none: items,
/// corpses, NPCs), from a search made once: the first point round the spot the game says is the unit, kept per kind
/// (in %LOCALAPPDATA%\D2Dotnet\click-points.txt) and used straight away from then on. One hover check at that point
/// before each click.
/// </summary>
internal sealed class ClickTargets(Bot bot)
{
    private static readonly string FilePath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "D2Dotnet", "click-points.txt");

    private static readonly Dictionary<string, (int X, int Y)> Learned = Load();

    /// <summary>
    /// Clicks the unit once the game says it is under the cursor at its kind's point; learns the point first (one
    /// search) when the known one is not on it. False when the unit could not be found under the cursor at all.
    /// </summary>
    /// <param name="key">The unit's kind ("Object:64", "Warp:14", "Item", "Corpse").</param>
    /// <param name="type">The unit type the game reports when hovered.</param>
    /// <param name="id">The unit.</param>
    /// <param name="position">Where it is (world subtiles).</param>
    /// <param name="dataPoint">The kind's point from the game data, or null when it has none.</param>
    /// <param name="fallback">Where to start the search, in original pixels from the spot.</param>
    /// <param name="onScreen">
    /// Found on the screen even with the hooks (the hovered unit written over took no effect on the Worldstone Keep's
    /// entrance: three clicks, still on Arreat Summit).
    /// </param>
    public bool Click(string key, UnitType type, UnitId id, Point position, (int X, int Y)? dataPoint, (int X, int Y) fallback,
        bool onScreen = false)
    {
        // With the hooks in the game: no point needed at all. The unit is made the game's hovered unit (written into
        // its memory over and over while the click goes) and the game acts on it wherever the cursor is.
        if (bot.Input.Hook is not null && !onScreen)
        {
            Interact(type, id, position);
            return true;
        }

        // (On the screen, a warp tile of any id: the Worldstone Keep's entrance was never under the cursor by its own
        // id, the game's own tile there has another.)
        bool Under((int X, int Y) at) => bot.Input.Peek(at, bot.Reader.ReadHover) is { } hover && hover.Type == type
            && (hover.Id == id || onScreen && type == UnitType.Tile && Logged(hover.Id));
        bool Logged(UnitId other)
        {
            Bot.Log($"Under the cursor for the {key}: a tile {other}, not {id}.");
            return true;
        }

        var point = Learned.TryGetValue(key, out var learned) ? learned : dataPoint ?? fallback;
        var screen = bot.Window.ToScreen(bot.Player().Position, position, point);
        if (Under(screen))
        {
            Press(screen);
            return true;
        }

        // Not there: search round the spot once (up to 150 of the original pixels up, 40 either side), and keep what
        // the game took for this kind.
        var me = bot.Player().Position;
        var seen = new HashSet<string>();
        foreach (var candidate in Candidates(fallback, wide: onScreen))
        {
            var at = bot.Window.ToScreen(me, position, candidate);
            if (!bot.Window.IsClickable(at))
                continue;
            if (!Under(at))
            {
                if (onScreen && bot.Input.Peek(at, bot.Reader.ReadHover) is { } h)
                    seen.Add($"{h.Type} {h.Id}");
                continue;
            }
            if (!Learned.TryGetValue(key, out var old) || old != candidate)
            {
                Learned[key] = candidate;
                Save();
                Bot.Log($"Learned where to click a {key}: {candidate} original pixels from its spot.");
            }

            Press(at);
            return true;
        }

        if (onScreen)
            Bot.Log($"Searching the screen for the {key} ({id}): under the cursor only {(seen.Count == 0 ? "nothing" : string.Join(", ", seen))}.");
        return false;
    }

    /// <summary>
    /// Clicks the unit through the game's memory: its type and id written into the hovered-unit record (a flag, the
    /// type at +4, the id at +8) for the click and the frames after it (the game picks the hovered unit every frame
    /// from the cursor, so it is written again and again), the click sent at the unit's spot. Andariel's door, 32
    /// subtiles off, opened this way with nothing under the cursor.
    /// </summary>
    public void Interact(UnitType type, UnitId id, Point position, bool right = false, (int X, int Y)? aim = null)
    {
        var hook = bot.Input.Hook ?? throw new InvalidOperationException("No hooks in the game.");
        var address = unchecked(bot.Reader.Process.ModuleBaseAddress + bot.Reader.Offsets.Hover);
        var record = new byte[12];
        BitConverter.TryWriteBytes(record.AsSpan(0), (ushort)1);
        BitConverter.TryWriteBytes(record.AsSpan(4), (uint)type);
        BitConverter.TryWriteBytes(record.AsSpan(8), id.Value);
        (bot.Input as RecordedGameInput)?.Targeted(type, id);
        using var stop = new CancellationTokenSource();
        var writer = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
                hook.WriteGame(address, record);
        });
        try
        {
            Thread.Sleep(40);
            bot.Input.AimAt(bot.Window.ToScreen(bot.Player().Position, position, aim ?? (0, -20)));
            if (right)
                bot.Input.RightClick();
            else
                bot.Input.LeftClick();
            Thread.Sleep(200);
        }
        finally
        {
            stop.Cancel();
            writer.Wait();
        }
    }

    private void Press((int X, int Y) at)
    {
        bot.Input.AimAt(at);
        bot.Input.LeftClick();
    }

    // The search's points: from the starting point outwards, up the unit (most are clicked on their middle).
    // (Wide: up to 300 up and 120 either side, every 20, for a warp the hooked click could not take.)
    private static IEnumerable<(int X, int Y)> Candidates((int X, int Y) start, bool wide = false)
    {
        var points = new List<(int X, int Y)>();
        var (up, side, step) = wide ? (300, 120, 20) : (150, 40, 10);
        for (var dy = 0; dy >= -up; dy -= step)
        {
            for (var dx = -side; dx <= side; dx += step)
                points.Add((dx, dy));
        }

        return points.OrderBy(p => Math.Abs(p.X - start.X) + Math.Abs(p.Y - start.Y));
    }

    private static Dictionary<string, (int X, int Y)> Load()
    {
        var points = new Dictionary<string, (int X, int Y)>();
        try
        {
            foreach (var line in File.Exists(FilePath) ? File.ReadAllLines(FilePath) : [])
            {
                var parts = line.Split('=', ',');
                if (parts.Length == 3 && int.TryParse(parts[1], out var x) && int.TryParse(parts[2], out var y))
                    points[parts[0]] = (x, y);
            }
        }
        catch (IOException)
        {
        }

        return points;
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllLines(FilePath, Learned.Select(p => $"{p.Key}={p.Value.X},{p.Value.Y}"));
        }
        catch (IOException)
        {
        }
    }
}
