namespace D2Dotnet.Automation.Persistence;

/// <summary>
/// Where to click, learned by trying and kept across restarts: the point of each kind of unit's selection box (in the
/// original game's pixels from its spot), and how far above each NPC's feet their dialog's Trade row is (pixels at a
/// height of 720). Written through on each change; thread-safe.
/// </summary>
/// <remarks>
/// Default <see cref="LearnedClickFileStore"/>, text files in the <see cref="DataFolder"/>. Register one of your
/// own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="ILearnedClickStore"/></example>
public interface ILearnedClickStore
{
    /// <summary>The point learned for a kind of unit ("Object:64", "Warp:14", "Item", "Corpse").</summary>
    bool TryGetClickPoint(string kind, out (int X, int Y) point);

    /// <summary>Keeps <paramref name="point"/> for <paramref name="kind"/>, and writes the points.</summary>
    void SetClickPoint(string kind, (int X, int Y) point);

    /// <summary>The height of Trade learned (or seeded) for <paramref name="npc"/>.</summary>
    bool TryGetTradeHeight(MonsterId npc, out int height);

    /// <summary>Keeps <paramref name="height"/> for <paramref name="npc"/>, and writes the heights.</summary>
    void SetTradeHeight(MonsterId npc, int height);
}

/// <summary>
/// <see cref="ILearnedClickStore"/> in the SampleBot's two files: <c>click-points.txt</c> (<c>kind=x,y</c> lines, as
/// ClickTargets kept it) and <c>trade-heights.txt</c> (<c>npc=height</c> lines, as Shop kept it). Each file is read
/// on its first use; a line that does not parse is skipped, and an error reading or writing is ignored (the points
/// are only a memory across restarts).
/// </summary>
/// <param name="folder">The folder of the files.</param>
/// <param name="tradeHeightSeeds">Heights known before any is learned (a learned one replaces its NPC's).</param>
public sealed class LearnedClickFileStore(DataFolder folder, IReadOnlyDictionary<MonsterId, int>? tradeHeightSeeds = null)
    : ILearnedClickStore
{
    private readonly Lock _lock = new();
    private Dictionary<string, (int X, int Y)>? _points;
    private Dictionary<MonsterId, int>? _heights;

    private string PointsFile => folder.PathOf("click-points.txt");

    private string HeightsFile => folder.PathOf("trade-heights.txt");

    /// <inheritdoc/>
    public bool TryGetClickPoint(string kind, out (int X, int Y) point)
    {
        lock (_lock)
            return Points().TryGetValue(kind, out point);
    }

    /// <inheritdoc/>
    public void SetClickPoint(string kind, (int X, int Y) point)
    {
        lock (_lock)
        {
            var points = Points();
            points[kind] = point;
            Write(PointsFile, points.Select(p => $"{p.Key}={p.Value.X},{p.Value.Y}"));
        }
    }

    /// <inheritdoc/>
    public bool TryGetTradeHeight(MonsterId npc, out int height)
    {
        lock (_lock)
            return Heights().TryGetValue(npc, out height);
    }

    /// <inheritdoc/>
    public void SetTradeHeight(MonsterId npc, int height)
    {
        lock (_lock)
        {
            var heights = Heights();
            heights[npc] = height;
            Write(HeightsFile, heights.Select(h => $"{h.Key}={h.Value}"));
        }
    }

    private Dictionary<string, (int X, int Y)> Points()
    {
        if (_points is not null)
            return _points;
        _points = [];
        try
        {
            foreach (var line in DataFolder.ReadAllLines(PointsFile))
            {
                var parts = line.Split('=', ',');
                if (parts.Length == 3 && int.TryParse(parts[1], out var x) && int.TryParse(parts[2], out var y))
                    _points[parts[0]] = (x, y);
            }
        }
        catch (IOException)
        {
        }

        return _points;
    }

    private Dictionary<MonsterId, int> Heights()
    {
        if (_heights is not null)
            return _heights;
        _heights = tradeHeightSeeds is null ? [] : new Dictionary<MonsterId, int>(tradeHeightSeeds);
        try
        {
            foreach (var line in DataFolder.ReadAllLines(HeightsFile))
            {
                var parts = line.Split('=');
                if (parts.Length == 2 && Enum.TryParse<MonsterId>(parts[0], out var npc) && int.TryParse(parts[1], out var height))
                    _heights[npc] = height;
            }
        }
        catch (IOException)
        {
        }

        return _heights;
    }

    private static void Write(string file, IEnumerable<string> lines)
    {
        try
        {
            DataFolder.WriteAllLines(file, lines);
        }
        catch (IOException)
        {
        }
    }
}
