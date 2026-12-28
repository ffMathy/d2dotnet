using D2Dotnet.Game;

namespace D2Dotnet.Automation.Learned;

/// <summary>
/// What each kind of monster took of them in their fights beside what the tables said it would, for each character and
/// difficulty, while the bot runs.
/// </summary>
/// <remarks>
/// By kind, not by place: the harmless packs of a level tell nothing of another kind there. The Jail's many made what was said of its Bone Mages a quarter of the
/// tables' number, which was right: 210 said by those and 222 taken, and the character stood before eleven of them until they fell (run4238 09:12:47-09:12:56,
/// 27 December 2026).
/// </remarks>
/// <param name="who">Who plays, and on which difficulty; null while it cannot be told.</param>
public sealed class FoughtKinds(Func<(string Character, Difficulty Difficulty)?> who)
{
    private readonly Lock _gate = new();
    private readonly PerCharacter<Dictionary<MonsterId, (int Packs, double Said, double Took)>> _kinds = new(who);

    /// <summary>A pack with <paramref name="kind"/> in it was fought.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="said">What those of the kind were said to take of them, in points of life.</param>
    /// <param name="took">What they took.</param>
    public void Note(MonsterId kind, double said, double took)
    {
        lock (_gate)
        {
            if (_kinds.Now is not { } kinds)
                return;
            var known = kinds.GetValueOrDefault(kind);
            kinds[kind] = (known.Packs + 1, known.Said + said, known.Took + took);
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
            return _kinds.Now is { } kinds && kinds.TryGetValue(kind, out var known) && known.Packs >= FoughtPlaces.Tries && known.Said > 0
                ? Math.Clamp(known.Took / known.Said, FoughtPlaces.LeastMeasured, FoughtPlaces.MostMeasured)
                : null;
    }

    /// <summary>What <paramref name="kind"/> took of them a pack, on average, in points of life, once <see cref="FoughtPlaces.Tries"/> packs with it were fought; null before.</summary>
    /// <param name="kind">The kind.</param>
    internal double? TookAPack(MonsterId kind)
    {
        lock (_gate)
            return _kinds.Now is { } kinds && kinds.TryGetValue(kind, out var known) && known.Packs >= FoughtPlaces.Tries ? known.Took / known.Packs : null;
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
}
