using System.Collections.Immutable;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Goals;

/// <summary>What the monsters of a place are to her, as she is now.</summary>
/// <param name="LifeShare">The share of her whole life the worst pack there takes in a fight, her potions counted.</param>
/// <param name="Lacking">The resistance that would help her most and how high it has to be; null when none is enough by itself.</param>
public sealed record PlaceVerdict(double LifeShare, (Element Element, int Has, int Wanted)? Lacking);

/// <summary>How dangerous a place is to her before she goes there.</summary>
/// <remarks>Default <see cref="PlaceDanger"/>, by the threat assessment. Register one of your own before <c>AddD2Automation</c>, and every consumer takes it.</remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="IPlaceDanger"/></example>
public interface IPlaceDanger
{
    /// <summary>What <paramref name="place"/> is to <paramref name="her"/>; null when it is safe enough to go.</summary>
    PlaceVerdict? TooDangerous(MainPlayer her, AreaId place, Difficulty difficulty);
}

/// <summary>The share of <paramref name="her"/> life that <paramref name="area"/>'s own monsters take in a fight, the worst pack of them.</summary>
public delegate double LifeTaken(MainPlayer her, AreaId area);

/// <summary>
/// The default <see cref="IPlaceDanger"/>: the worst pack the place is filled with, fought with her life full, its blows worked
/// out from the game's tables at her resistances (the threat assessment).
/// </summary>
/// <remarks>
/// By numbers, never by a level: with resistances a level 60 is safe where one of 70 without them is not. (14 December 2026:
/// level 65, cold -9, lightning 26, poison 21, dead twice in Nightmare's Chaos Sanctuary within six minutes. Maxroll's
/// Sorceress Leveling guide wants fire, cold and lightning capped from Nightmare on.)
/// </remarks>
public sealed class PlaceDanger : IPlaceDanger
{
    /// <summary>The share of her life from which a place is too dangerous.</summary>
    public const double TooMuch = 0.6;

    // The steps a missing resistance is told in, and the cap.
    private const int Step = 5, Cap = GearValue.ResistCap;

    private static readonly ImmutableArray<(Element Element, StatId Stat, StatId Raised)> Resistances =
    [
        (Element.Fire, StatId.FireResist, StatId.MaxFireResist), (Element.Cold, StatId.ColdResist, StatId.MaxColdResist),
        (Element.Lightning, StatId.LightningResist, StatId.MaxLightningResist), (Element.Poison, StatId.PoisonResist, StatId.MaxPoisonResist),
    ];

    private readonly LifeTaken _taken;

    /// <summary>By what a place's monsters take of her life.</summary>
    public PlaceDanger(LifeTaken taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        _taken = taken;
    }

    /// <summary>By what <paramref name="threats"/> makes of a place: the worse of its packs and of who stands there for certain, with their guards and curses.</summary>
    public PlaceDanger(IThreatAssessment threats)
        : this((her, area) => threats.AssessArea(her, area).Worst is var worst && worst.Grade == ThreatGrade.Deadly ? Math.Max(TooMuch, worst.LifeShare) : worst.LifeShare) =>
        ArgumentNullException.ThrowIfNull(threats);

    /// <inheritdoc/>
    public PlaceVerdict? TooDangerous(MainPlayer her, AreaId place, Difficulty difficulty)
    {
        ArgumentNullException.ThrowIfNull(her);
        // (As she goes there: healed.)
        var healed = With(her, StatId.Life, her.GetStat(StatId.MaxLife) ?? 0);
        var share = _taken(healed, place);
        if (share < TooMuch)
            return null;

        // Each resistance raised by itself: the one that makes the place safe with the least more of it; with none enough alone,
        // the one that takes the most off it at its cap, as long as all four there would make it safe.
        (Element Element, int Has, int Wanted)? lacking = null;
        foreach (var (element, stat, raised) in Resistances)
        {
            var total = healed.GetStat(stat) ?? 0;
            var shown = GearValue.ShownResist(total, healed.GetStat(raised) ?? 0, difficulty);
            for (var wanted = Math.Max(0, shown / Step * Step + Step); wanted <= Cap; wanted += Step)
            {
                if (_taken(With(healed, stat, total + wanted - shown), place) >= TooMuch)
                    continue;
                if (lacking is not { } least || wanted - shown < least.Wanted - least.Has)
                    lacking = (element, shown, wanted);
                break;
            }
        }

        if (lacking is null)
        {
            var raises = Resistances.Select(r => (r.Element, r.Stat, Total: healed.GetStat(r.Stat) ?? 0, Shown: GearValue.ShownResist(healed.GetStat(r.Stat) ?? 0, healed.GetStat(r.Raised) ?? 0, difficulty)))
                .Where(r => r.Shown < Cap).ToList();
            if (raises.Count > 0 && _taken(raises.Aggregate(healed, (all, r) => With(all, r.Stat, r.Total + Cap - r.Shown)), place) < TooMuch)
            {
                var most = raises.MinBy(r => _taken(With(healed, r.Stat, r.Total + Cap - r.Shown), place));
                lacking = (most.Element, most.Shown, Cap);
            }
        }

        return new PlaceVerdict(share, lacking);
    }

    private static MainPlayer With(MainPlayer her, StatId stat, int value) =>
        her with { Stats = new StatList([.. her.Stats.Where(s => s.Id != stat), new Stat(stat, value)]) };
}
