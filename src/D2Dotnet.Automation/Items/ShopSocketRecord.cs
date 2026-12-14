using System.Globalization;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

/// <summary>
/// How many plain goods of each kind each vendor was seen with, and with how many sockets (<c>shop-sockets.txt</c>,
/// <c>vendor|difficulty|kind=none,one,two...</c>): what tells a round of the shops worth its minutes from one that never
/// finds the sockets wanted. A file that cannot be read or written costs the memory of it, no more.
/// </summary>
/// <param name="folder">The folder of the file; null to remember for the run only.</param>
public sealed class ShopSocketRecord(DataFolder? folder = null)
{
    /// <summary>After this many of a kind without one that has the sockets wanted, a vendor is not asked for it any more.</summary>
    public const int EnoughSeen = 20;

    private const int Counts = 7;
    private readonly Dictionary<string, int[]> _seen = Read(folder);
    private readonly HashSet<UnitId> _counted = [];

    /// <summary>Counts one of <paramref name="vendor"/>'s goods, once a game.</summary>
    public void Saw(MonsterId vendor, Difficulty difficulty, Item good, int sockets)
    {
        ArgumentNullException.ThrowIfNull(good);
        if (!_counted.Add(good.Id))
            return;
        var key = Key(vendor, difficulty, good.Class);
        if (!_seen.TryGetValue(key, out var counts))
            _seen[key] = counts = new int[Counts];
        counts[Math.Clamp(sockets, 0, Counts - 1)]++;
    }

    /// <summary>Whether <paramref name="vendor"/> may have the kind with the sockets: seen so, or too few seen to say no.</summary>
    public bool MayHave(MonsterId vendor, Difficulty difficulty, ItemId kind, int sockets) =>
        !_seen.TryGetValue(Key(vendor, difficulty, kind), out var counts) || counts[Math.Clamp(sockets, 0, Counts - 1)] > 0 || counts.Sum() < EnoughSeen;

    /// <summary>A new game: its goods are others.</summary>
    public void ForgetGame() => _counted.Clear();

    /// <summary>Writes the counts.</summary>
    public void Save()
    {
        try
        {
            if (folder is not null)
                DataFolder.WriteAllLines(folder.PathOf(FileName), _seen.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => $"{s.Key}={string.Join(",", s.Value)}"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private const string FileName = "shop-sockets.txt";

    private static string Key(MonsterId vendor, Difficulty difficulty, ItemId kind) => $"{vendor}|{difficulty}|{kind}";

    private static Dictionary<string, int[]> Read(DataFolder? folder)
    {
        var seen = new Dictionary<string, int[]>(StringComparer.Ordinal);
        try
        {
            foreach (var line in folder is null ? [] : DataFolder.ReadAllLines(folder.PathOf(FileName)))
            {
                if (line.Split('=') is [var key, var counts]
                    && counts.Split(',').Select(c => int.TryParse(c, CultureInfo.InvariantCulture, out var n) ? n : -1).ToArray() is { Length: Counts } read && read.All(n => n >= 0))
                    seen[key] = read;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }

        return seen;
    }
}
