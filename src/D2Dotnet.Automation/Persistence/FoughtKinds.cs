using System.Globalization;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Persistence;

/// <summary>
/// What each kind of monster took of them in their fights beside what the tables said it would, kept across restarts in
/// <c>fought-kinds-&lt;character&gt;[-&lt;difficulty&gt;].txt</c>, "kind packs said took" lines.
/// </summary>
/// <remarks>
/// By kind, not by place: the harmless packs of a level tell nothing of another kind there. The Jail's many made what was said of its Bone Mages a quarter of the
/// tables' number, which was right: 210 said by those and 222 taken, and the character stood before eleven of them until they fell (run4238 09:12:47-09:12:56,
/// 27 December 2026).
/// </remarks>
/// <param name="folder">Where the file is.</param>
/// <param name="who">Who plays, and on which difficulty; null while it cannot be told.</param>
public sealed class FoughtKinds(DataFolder folder, Func<(string Character, Difficulty Difficulty)?> who)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<MonsterId, (int Packs, double Said, double Took)> _kinds = [];
    private (string Character, Difficulty Difficulty)? _whose;

    /// <summary>A pack with <paramref name="kind"/> in it was fought.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="said">What those of the kind were said to take of them, in points of life.</param>
    /// <param name="took">What they took.</param>
    public void Note(MonsterId kind, double said, double took)
    {
        lock (_gate)
        {
            if (!Read())
                return;
            var known = _kinds.GetValueOrDefault(kind);
            _kinds[kind] = (known.Packs + 1, known.Said + said, known.Took + took);
            try
            {
                DataFolder.WriteAllLines(Path(), _kinds.Select(k => string.Create(CultureInfo.InvariantCulture, $"{k.Key} {k.Value.Packs} {k.Value.Said:F0} {k.Value.Took:F0}")));
            }
            catch (IOException)
            {
                // only a memory across restarts
            }
        }
    }

    /// <summary>
    /// What <paramref name="kind"/> took of them beside what was said of it, once <see cref="FoughtPlaces.Tries"/> packs with it were fought, between
    /// <see cref="FoughtPlaces.LeastMeasured"/> and <see cref="FoughtPlaces.MostMeasured"/>; null before.
    /// </summary>
    /// <param name="kind">The kind.</param>
    public double? Measured(MonsterId kind)
    {
        lock (_gate)
            return Read() && _kinds.TryGetValue(kind, out var known) && known.Packs >= FoughtPlaces.Tries && known.Said > 0
                ? Math.Clamp(known.Took / known.Said, FoughtPlaces.LeastMeasured, FoughtPlaces.MostMeasured)
                : null;
    }

    /// <summary>What <paramref name="kind"/> took of them a pack, on average, in points of life, once <see cref="FoughtPlaces.Tries"/> packs with it were fought; null before.</summary>
    /// <param name="kind">The kind.</param>
    internal double? TookAPack(MonsterId kind)
    {
        lock (_gate)
            return Read() && _kinds.TryGetValue(kind, out var known) && known.Packs >= FoughtPlaces.Tries ? known.Took / known.Packs : null;
    }

    /// <summary>What a fight with <paramref name="monsters"/> takes of them by what each kind there took a pack before, in points of life (kinds not known yet: nothing).</summary>
    /// <param name="monsters">Those standing there.</param>
    // (Fewer than a pack of a kind takes as much less.)
    public double Expected(IEnumerable<Monster> monsters)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        return monsters.GroupBy(m => m.Class).Sum(k => (TookAPack(k.Key) ?? 0) * Math.Min(1, k.Count() / APack));
    }

    // So many of a kind are a pack of it.
    private const double APack = 4;

    private string Path() => folder.PathOf(StoreKey.ForCharacterDifficulty("fought-kinds", _whose!.Value.Character, _whose.Value.Difficulty), ".txt");

    private bool Read()
    {
        if (who() is not { } now)
            return false;
        if (now == _whose)
            return true;
        _whose = now;
        _kinds.Clear();
        try
        {
            foreach (var line in DataFolder.ReadAllLines(Path()))
            {
                if (line.Split(' ') is { Length: 4 } p && Enum.TryParse<MonsterId>(p[0], out var kind) && int.TryParse(p[1], CultureInfo.InvariantCulture, out var packs)
                    && double.TryParse(p[2], CultureInfo.InvariantCulture, out var said) && double.TryParse(p[3], CultureInfo.InvariantCulture, out var took))
                    _kinds[kind] = (packs, said, took);
            }
        }
        catch (IOException)
        {
            // none yet
        }

        return true;
    }
}
