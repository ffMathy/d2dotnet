namespace D2Dotnet.Automation.Learned;

/// <summary>
/// Where the threat assessment has been held to fights of theirs, for each character and difficulty, while the bot runs:
/// a place it was only worked out for from the
/// tables is judged with a margin (<see cref="Goals.PlaceDanger"/>).
/// </summary>
/// <param name="who">Who plays, and on which difficulty; null while it cannot be told.</param>
public sealed class FoughtPlaces(Func<(string Character, Difficulty Difficulty)?> who)
{
    /// <summary>How many packs of a place have to be fought before it counts as known.</summary>
    public const int Enough = 10;

    private readonly Lock _gate = new();
    private readonly PerCharacter<Dictionary<AreaId, (int Packs, double Said, double Took)>> _places = new(who);

    /// <summary>A pack of <paramref name="place"/> was fought.</summary>
    /// <param name="place">The level.</param>
    /// <param name="said">What it was said to take of them, in points of life.</param>
    /// <param name="took">What it took.</param>
    public void Note(AreaId place, double said, double took)
    {
        lock (_gate)
        {
            if (_places.Now is not { } places)
                return;
            var known = places.GetValueOrDefault(place);
            places[place] = (known.Packs + 1, known.Said + said, known.Took + took);
        }
    }

    /// <summary>Whether enough packs were fought in <paramref name="place"/>, and took no more of them than was said of them.</summary>
    /// <param name="place">The level.</param>
    public bool Known(AreaId place)
    {
        lock (_gate)
            return _places.Now is { } places && places.TryGetValue(place, out var known) && known.Packs >= Enough && known.Took <= known.Said;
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
            return _places.Now is { } places && places.TryGetValue(place, out var known) && known.Packs >= Tries && known.Said > 0
                ? Math.Clamp(known.Took / known.Said, LeastMeasured, MostMeasured)
                : null;
    }
}
