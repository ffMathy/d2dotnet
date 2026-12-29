using D2Dotnet.Game;

namespace D2Dotnet.Automation.Navigation;

/// <summary>
/// The monsters one walk weighs its way by: those in sight of the character, and those that were in sight earlier on it, where they are now or were seen last.
/// With only those within a set distance counted, the way at a fork turned at each step: from here the one lane is full and from there, five steps back, the other.
/// </summary>
/// <remarks>
/// (The fork behind the way into the Maggot Lair's first level, Black Locusts and Death Beetles in the one lane and Scarabs in the other: two there and two back, to town, and the same again
/// from the portal; run4434 14:03:17-14:03:36, 29 December 2026.)
/// </remarks>
internal sealed class MetOnWay
{
    /// <summary>As near as this a monster is first counted.</summary>
    public const int Sight = 40;

    /// <summary>As far as this one met before is asked after.</summary>
    public const int Reads = 100;

    private readonly Dictionary<UnitId, Monster> _met = [];

    /// <summary>The monsters to weigh the way by, from <paramref name="at"/>.</summary>
    /// <param name="at">Where the character is.</param>
    /// <param name="alive">Those alive as far as <see cref="Reads"/>.</param>
    public IReadOnlyCollection<Monster> Look(Point at, IEnumerable<Monster> alive)
    {
        var there = new HashSet<UnitId>();
        foreach (var m in alive)
        {
            there.Add(m.Id);
            if (_met.ContainsKey(m.Id) || m.Position.DistanceTo(at) <= Sight)
                _met[m.Id] = m;
        }

        // (Gone from where it would be in sight: dead.)
        foreach (var gone in _met.Values.Where(m => !there.Contains(m.Id) && m.Position.DistanceTo(at) <= Sight).ToList())
            _met.Remove(gone.Id);
        return _met.Values;
    }
}
