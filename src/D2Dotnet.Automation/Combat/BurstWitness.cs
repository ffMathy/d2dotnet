using System.Globalization;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Tells who killed one that blows up as it dies beside them: what was about it at the last look before it was gone, a shot or a
/// Meteor of theirs on its way, the mercenary at their blow, a fire on the ground. The game does not say who killed whom.
/// </summary>
// (Durance of Hate 2, 14 December 2026, 23:57:49: a doll's burst took 171 of their 792 between two steps out of the fire, with no shot
// of theirs in the log.)
internal sealed class BurstWitness
{
    // How near one counts as beside them (its burst reaches 5, and it runs 2 between two looks), and what is about it.
    private const int Beside = 8, About = 6;

    private readonly Dictionary<UnitId, (MonsterId Class, double Off, string Round)> _seen = [];

    /// <summary>The ones beside them at this look, and what is about each.</summary>
    /// <param name="character">Where the character is.</param>
    /// <param name="all">Every monster alive, the mercenary among them.</param>
    /// <param name="bursts">Which of them blow up as they die.</param>
    /// <param name="missiles">What flies and burns, read only when one of them is beside them.</param>
    public void Look(Point character, IReadOnlyList<Monster> all, Func<Monster, bool> bursts, Func<IReadOnlyList<Missile>> missiles)
    {
        _seen.Clear();
        var beside = all.Where(m => m.IsEnemy && m.Position.DistanceTo(character) <= Beside && bursts(m)).DistinctBy(m => m.Id).ToList();
        if (beside.Count == 0)
            return;
        var flying = missiles();
        foreach (var one in beside)
        {
            var round = all.Where(m => m.IsMercenary && m.Position.DistanceTo(one.Position) <= About)
                .Select(m => F($"the mercenary {m.Position.DistanceTo(one.Position):0} from it{(MonsterQueries.MidBlow(m) ? ", striking" : "")}"))
                .Concat(flying.Where(f => f.Position.DistanceTo(one.Position) <= About).GroupBy(f => f.Name ?? "a missile")
                    .Select(g => F($"{g.Key} {g.Min(f => f.Position.DistanceTo(one.Position)):0} from it")));
            _seen[one.Id] = (one.Class, one.Position.DistanceTo(character), string.Join(", ", round));
        }
    }

    /// <summary>Those beside them at the last look that are gone now, as the character lost <paramref name="fell"/>; null when none is.</summary>
    /// <param name="living">Every monster alive now.</param>
    /// <param name="fell">What their life fell by in this beat.</param>
    public string? Burst(IReadOnlyList<Monster> living, double fell)
    {
        var gone = _seen.Where(s => living.All(m => m.Id != s.Key || m.Mode is 0 or 12)).Select(s => s.Value).ToList();
        return gone.Count == 0 ? null
            : F($"Blown up beside them, {fell:0} of their life: {string.Join("; ", gone.Select(g => F($"{g.Class} {g.Off:0} off, about it {(g.Round.Length == 0 ? "nothing" : g.Round)}")))}.");
    }

    private static string F(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
