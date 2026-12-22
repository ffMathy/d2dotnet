using System.Globalization;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Persistence;

/// <summary>
/// How much of the time each kind of monster strikes at them while near them, from their fights, kept across restarts in
/// <c>strike-shares-&lt;character&gt;[-&lt;difficulty&gt;].txt</c>, "kind seconds-near seconds-striking died" lines, one a fight and kind.
/// Their hops, and the way to them, keep most of those near from striking: of about ten near them in Act 4 fights about one struck at a
/// time (15 December 2026).
/// </summary>
/// <param name="folder">Where the file is.</param>
/// <param name="who">Who plays, and on which difficulty; null while it cannot be told.</param>
/// <param name="shoots">Whether a kind fights from afar (missiles or spells) by the tables; a kind not yet met takes the share of those
/// that fight as it does.</param>
public sealed class StrikeShares(DataFolder folder, Func<(string Character, Difficulty Difficulty)?> who, Func<MonsterId, bool> shoots)
{
    /// <summary>The fights of a kind (or of a way of fighting) it takes before its share is trusted; till then it strikes all the time.</summary>
    public const int Enough = 10;

    /// <summary>The share taken: high among its fights, where their hops did less (the coordinator's guard: the 90th percentile).</summary>
    public const double Percentile = 0.9;

    // (Fights shorter than this tell nothing of a share.)
    private const double Shortest = 1;

    private readonly Lock _gate = new();
    private readonly List<(MonsterId Kind, double Near, double Striking, bool Died)> _fights = [];
    private (string Character, Difficulty Difficulty)? _whose;

    /// <summary>A kind was near them for <paramref name="near"/> seconds in a fight, all of them together, and struck for <paramref name="striking"/>.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="near">Seconds near them, summed over those of it.</param>
    /// <param name="striking">Seconds striking, summed likewise.</param>
    /// <param name="died">The character died, or fled, in that fight.</param>
    public void Note(MonsterId kind, double near, double striking, bool died)
    {
        if (near < Shortest)
            return;
        lock (_gate)
        {
            if (!Read())
                return;
            _fights.Add((kind, near, Math.Min(near, striking), died));
            try
            {
                DataFolder.WriteAllLines(Path(), _fights.Select(f => string.Create(CultureInfo.InvariantCulture, $"{f.Kind} {f.Near:0.0} {f.Striking:0.0} {(f.Died ? 1 : 0)}")));
            }
            catch (IOException)
            {
                // only a memory across restarts
            }
        }
    }

    /// <summary>
    /// The share of the time near them that one of <paramref name="kind"/> strikes: its own fights', else those of the kinds that fight
    /// as it does, else 1; never under what it was in a fight the character died in or fled.
    /// </summary>
    /// <param name="kind">The kind.</param>
    public double Of(MonsterId kind)
    {
        lock (_gate)
        {
            if (!Read())
                return 1;
            var own = _fights.Where(f => f.Kind == kind).ToList();
            var fights = own.Count >= Enough ? own : _fights.Where(f => shoots(f.Kind) == shoots(kind)).ToList();
            if (fights.Count < Enough)
                return 1;
            var shares = fights.Select(f => f.Striking / f.Near).Order().ToList();
            var high = shares[Math.Min(shares.Count - 1, (int)Math.Ceiling(Percentile * shares.Count) - 1)];
            return Math.Max(high, fights.Where(f => f.Died).Select(f => f.Striking / f.Near).DefaultIfEmpty(0).Max());
        }
    }

    private string Path() => folder.PathOf(StoreKey.ForCharacterDifficulty("strike-shares", _whose!.Value.Character, _whose.Value.Difficulty), ".txt");

    private bool Read()
    {
        if (who() is not { } now)
            return false;
        if (now == _whose)
            return true;
        _whose = now;
        _fights.Clear();
        try
        {
            foreach (var line in DataFolder.ReadAllLines(Path()))
            {
                if (line.Split(' ') is { Length: 4 } p && Enum.TryParse<MonsterId>(p[0], out var kind) && double.TryParse(p[1], CultureInfo.InvariantCulture, out var near)
                    && double.TryParse(p[2], CultureInfo.InvariantCulture, out var striking))
                    _fights.Add((kind, near, striking, p[3] == "1"));
            }
        }
        catch (IOException)
        {
            // none yet
        }

        return true;
    }
}
