using System.Globalization;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Persistence;

/// <summary>
/// Where the threat assessment has been held to fights of theirs, kept across restarts in
/// <c>fought-places-&lt;character&gt;[-&lt;difficulty&gt;].txt</c>, "area packs said took" lines: a place it was only worked out for from the
/// tables is judged with a margin (<see cref="Goals.PlaceDanger"/>).
/// </summary>
/// <param name="folder">Where the file is.</param>
/// <param name="who">Who plays, and on which difficulty; null while it cannot be told.</param>
public sealed class FoughtPlaces(DataFolder folder, Func<(string Character, Difficulty Difficulty)?> who)
{
    /// <summary>How many packs of a place have to be fought before it counts as known.</summary>
    public const int Enough = 10;

    private readonly Lock _gate = new();
    private readonly Dictionary<AreaId, (int Packs, double Said, double Took)> _places = [];
    private (string Character, Difficulty Difficulty)? _whose;

    /// <summary>A pack of <paramref name="place"/> was fought.</summary>
    /// <param name="place">The level.</param>
    /// <param name="said">What it was said to take of them, in points of life.</param>
    /// <param name="took">What it took.</param>
    public void Note(AreaId place, double said, double took)
    {
        lock (_gate)
        {
            if (!Read())
                return;
            var known = _places.GetValueOrDefault(place);
            _places[place] = (known.Packs + 1, known.Said + said, known.Took + took);
            try
            {
                DataFolder.WriteAllLines(Path(), _places.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Key} {p.Value.Packs} {p.Value.Said:F0} {p.Value.Took:F0}")));
            }
            catch (IOException)
            {
                // only a memory across restarts
            }
        }
    }

    /// <summary>Whether enough packs were fought in <paramref name="place"/>, and took no more of them than was said of them.</summary>
    /// <param name="place">The level.</param>
    public bool Known(AreaId place)
    {
        lock (_gate)
            return Read() && _places.TryGetValue(place, out var known) && known.Packs >= Enough && known.Took <= known.Said;
    }

    /// <summary>How many packs of a place have to be fought before what they took is held against what is said of its next ones.</summary>
    public const int Tries = 3;

    /// <summary>
    /// The least and the most what is said of a place's packs is scaled by: one place of harmless packs still has a deadly one
    /// in it now and then, and a place where they took four times what was said is a place to fight in with care.
    /// </summary>
    public const double LeastMeasured = 0.25, MostMeasured = 4;

    /// <summary>
    /// What the packs of <paramref name="place"/> took of them beside what was said of them, once <see cref="Tries"/> were fought
    /// there; null before. (The Tower Cellar, 16 December 2026: packs said to take 62% of their life where a hop landed were fought
    /// from afar for 24 s of each Countess run, and took none of it; one said to take 1271% took 0.)
    /// </summary>
    /// <param name="place">The level.</param>
    public double? Measured(AreaId place)
    {
        lock (_gate)
            return Read() && _places.TryGetValue(place, out var known) && known.Packs >= Tries && known.Said > 0
                ? Math.Clamp(known.Took / known.Said, LeastMeasured, MostMeasured)
                : null;
    }

    private string Path() => folder.PathOf(StoreKey.ForCharacterDifficulty("fought-places", _whose!.Value.Character, _whose.Value.Difficulty), ".txt");

    private bool Read()
    {
        if (who() is not { } now)
            return false;
        if (now == _whose)
            return true;
        _whose = now;
        _places.Clear();
        try
        {
            foreach (var line in DataFolder.ReadAllLines(Path()))
            {
                if (line.Split(' ') is { Length: 4 } p && Enum.TryParse<AreaId>(p[0], out var place) && int.TryParse(p[1], CultureInfo.InvariantCulture, out var packs)
                    && double.TryParse(p[2], CultureInfo.InvariantCulture, out var said) && double.TryParse(p[3], CultureInfo.InvariantCulture, out var took))
                    _places[place] = (packs, said, took);
            }
        }
        catch (IOException)
        {
            // none yet
        }

        return true;
    }
}
