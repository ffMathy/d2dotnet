using System.Collections.Immutable;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Goals;

/// <summary>What the monsters of a place are to them, as the character is now.</summary>
public sealed class PlaceVerdict
{
    private readonly Lazy<(Element Element, int Has, int Wanted)?> _lacking;

    /// <summary>A verdict whose <see cref="Lacking"/> is worked out when it is asked for: that is many fights more.</summary>
    /// <param name="lifeShare">The share of their whole life the worst pack there takes in a fight, their potions counted.</param>
    /// <param name="lacking">The resistance that would help them most.</param>
    public PlaceVerdict(double lifeShare, Func<(Element Element, int Has, int Wanted)?> lacking)
    {
        LifeShare = lifeShare;
        _lacking = new(lacking);
    }

    /// <summary>The share of their whole life the worst pack there takes in a fight, their potions counted.</summary>
    public double LifeShare { get; }

    /// <summary>Which monsters make the place so dangerous, and how (the threat assessment's reason); null when not known.</summary>
    public string? Reason { get; init; }

    /// <summary>The resistance that would help them most and how high it has to be; null when none is enough by itself.</summary>
    public (Element Element, int Has, int Wanted)? Lacking => _lacking.Value;

    /// <inheritdoc/>
    public override string ToString() => $"{LifeShare:P0} of their life{(Lacking is { } l ? $", {l.Element} {l.Has} and {l.Wanted} wanted" : "")}";
}

/// <summary>How dangerous a place is to them before the character goes there.</summary>
/// <remarks>Default <see cref="PlaceDanger"/>, by the threat assessment. Register one of your own before <c>AddD2Automation</c>, and every consumer takes it.</remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="IPlaceDanger"/></example>
public interface IPlaceDanger
{
    /// <summary>What <paramref name="place"/> is to <paramref name="character"/>; null when it is safe enough to go.</summary>
    PlaceVerdict? TooDangerous(MainPlayer character, AreaId place, Difficulty difficulty);
}

/// <summary>The share of <paramref name="character"/> life that <paramref name="area"/>'s own monsters take in a fight, the worst pack of them.</summary>
public delegate double LifeTaken(MainPlayer character, AreaId area);

/// <summary>
/// The default <see cref="IPlaceDanger"/>: the worst pack the place is filled with, fought with their life full, its blows worked
/// out from the game's tables at their resistances (the threat assessment).
/// </summary>
/// <remarks>
/// By numbers, never by a level: with resistances a level 60 is safe where one of 70 without them is not. (14 December 2026:
/// level 65, cold -9, lightning 26, poison 21, dead twice in Nightmare's Chaos Sanctuary within six minutes. Maxroll's
/// Sorceress Leveling guide wants fire, cold and lightning capped from Nightmare on.)
/// </remarks>
public sealed class PlaceDanger : IPlaceDanger
{
    /// <summary>The share of their life, as the assessment says it, from which a place is too dangerous.</summary>
    // (The assessment says a fight where the character stands and takes it; the character moves, drinks and leaves. 15,370 packs measured in runs
    // 2700 to 2831, 15 December 2026, said against what they took: said under 30 %, 1 in 10 took over 3 %; said 60 to 99 %, over
    // 21 %; 100 to 150, 23 %; 150 to 200, 24 %; 200 to 400, 28 %, and 3 of 312 over 70 %; said over 400 %, 48 %, and 46 of 1,315
    // over 70 %. At 60 % the rescue of Mount Arreat's soldiers waited for levels on a pack of Siege Beasts said to take 76 %, and
    // the character levelled in the River of Flame, whose monsters give them nothing.)
    public const double TooMuch = 2.0;

    /// <summary>The same for a place none of whose packs the character has fought yet (<see cref="Fought"/>).</summary>
    // (A place that is open at 57 % and shut at 60 is finer than the assessment is: of 69 packs asked again on 15 December 2026 it
    // was out by half of what was lost either way. So a place judged from the tables alone has a margin.)
    public const double TooMuchUntried = 1.5;

    /// <summary>
    /// The share from which a place whose worst pack bursts (dolls, Undead Stygian and the like) is too dangerous: a burst is not
    /// drunk through or stepped out of, as the measured fights the other limits come from are. (Both deaths in the Durance of
    /// Hate, 14 December 2026, 04:27 and 10:30: Stygian Dolls bursting together, from 87 % and 58 % of their life to none.)
    /// </summary>
    public const double BurstsTooMuch = 0.6;

    /// <summary>Whether the assessment has been held to fights in the place (null: taken as held).</summary>
    public Func<AreaId, bool>? Fought { get; init; }

    private double LimitOf(AreaId place) => Fought?.Invoke(place) == false ? TooMuchUntried : TooMuch;

    // The steps a missing resistance is told in, and the cap.
    private const int Step = 5, Cap = GearValue.ResistCap;

    private static readonly ImmutableArray<(Element Element, StatId Stat, StatId Raised)> Resistances =
    [
        (Element.Fire, StatId.FireResist, StatId.MaxFireResist), (Element.Cold, StatId.ColdResist, StatId.MaxColdResist),
        (Element.Lightning, StatId.LightningResist, StatId.MaxLightningResist), (Element.Poison, StatId.PoisonResist, StatId.MaxPoisonResist),
    ];

    private readonly LifeTaken _taken;

    /// <summary>By what a place's monsters take of their life.</summary>
    public PlaceDanger(LifeTaken taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        _taken = taken;
    }

    /// <summary>By what <paramref name="threats"/> makes of a place: the worse of its packs and of who stands there for certain, with their guards and curses.</summary>
    public PlaceDanger(IThreatAssessment threats)
        // (Shut whatever the share where one blow or burst takes all their life, which the share does not show: the Durance's dolls,
        // 14 December 2026. Not for the Deadly grade by the share alone: that is graded from 60 %, and kept the rescue on Mount
        // Arreat waiting on Siege Beasts said to take 76 % after the limit was raised to 200 %.)
        : this((character, area) => threats.AssessArea(character, area).Worst is var worst && worst.OneBlowKills ? Math.Max(TooMuch, worst.LifeShare)
            : worst.Parts is { Blasts: > 0 } ? worst.LifeShare * TooMuch / BurstsTooMuch : worst.LifeShare)
    {
        ArgumentNullException.ThrowIfNull(threats);
        _reason = (character, area) => threats.AssessArea(character, area) is var a ? $"{(a.Worst == a.Encounter ? "who stands there" : "its packs")}: {a.Worst.Reason}" : null;
    }

    private readonly Func<MainPlayer, AreaId, string?>? _reason;


    /// <inheritdoc/>
    public PlaceVerdict? TooDangerous(MainPlayer character, AreaId place, Difficulty difficulty)
    {
        ArgumentNullException.ThrowIfNull(character);
        // (As the character goes there: healed.)
        var healed = With(character, StatId.Life, character.GetStat(StatId.MaxLife) ?? 0);
        // (The same them is not judged twice: the places to level in are chosen at the start of every game. What the character drinks of is
        // filled up before the character goes, so it is as before.)
        var limit = LimitOf(place);
        var now = AsTheCharacterIs(healed);
        lock (_known)
        {
            if (now != _knownOf)
                _known.Clear();
            _knownOf = now;
            if (_known.TryGetValue((place, difficulty, limit), out var known))
                return known;
        }

        var verdict = Judge(healed, place, difficulty, limit);
        lock (_known)
        {
            if (now == _knownOf)
                _known[(place, difficulty, limit)] = verdict;
        }

        return verdict;
    }

    private readonly Dictionary<(AreaId, Difficulty, double), PlaceVerdict?> _known = [];
    private string _knownOf = "";

    // What of them the verdict hangs on: their level, their points and their stats, but for those that come and go as the character plays.
    private static string AsTheCharacterIs(MainPlayer character) =>
        $"{character.Class} {character.Level}: {string.Join(' ', character.Stats.Where(s => s.Id is not (StatId.Mana or StatId.Stamina or StatId.Experience or StatId.Gold or StatId.StashGold)).Select(s => $"{s.Id}={s.Value}").Order(StringComparer.Ordinal))}"
        + $"; {string.Join(' ', character.Skills.Select(s => $"{s.Key}={s.Value.Level}").Order(StringComparer.Ordinal))}";

    private PlaceVerdict? Judge(MainPlayer healed, AreaId place, Difficulty difficulty, double limit)
    {
        var share = _taken(healed, place);
        // (Only that one fight to know whether it is safe, 7 ms; what the character lacks, some thirty more, when the panel asks.)
        return share < limit ? null : new PlaceVerdict(share, () => LackingFor(healed, place, difficulty, limit)) { Reason = _reason?.Invoke(healed, place) };
    }

    private (Element Element, int Has, int Wanted)? LackingFor(MainPlayer healed, AreaId place, Difficulty difficulty, double limit)
    {
        // Each resistance raised by itself: the one that makes the place safe with the least more of it; with none enough alone,
        // the one that takes the most off it at its cap, as long as all four there would make it safe.
        (Element Element, int Has, int Wanted)? lacking = null;
        foreach (var (element, stat, raised) in Resistances)
        {
            var total = healed.GetStat(stat) ?? 0;
            var shown = GearValue.ShownResist(total, healed.GetStat(raised) ?? 0, difficulty);
            bool Enough(int wanted) => _taken(With(healed, stat, total + wanted - shown), place) < limit;
            // (Its cap first, then the steps between halved: each more of it takes less of them. Every step tried, the levelling's
            // look at the places took 14 s of standing in town. 14 December 2026.)
            var (from, to) = (Math.Max(0, (shown / Step) + 1), Cap / Step);
            if (from > to || !Enough(Cap))
                continue;
            while (from < to)
            {
                var middle = (from + to) / 2;
                (from, to) = Enough(middle * Step) ? (from, middle) : (middle + 1, to);
            }

            if (lacking is not { } least || (to * Step) - shown < least.Wanted - least.Has)
                lacking = (element, shown, to * Step);
        }

        if (lacking is null)
        {
            var raises = Resistances.Select(r => (r.Element, r.Stat, Total: healed.GetStat(r.Stat) ?? 0, Shown: GearValue.ShownResist(healed.GetStat(r.Stat) ?? 0, healed.GetStat(r.Raised) ?? 0, difficulty)))
                .Where(r => r.Shown < Cap).ToList();
            if (raises.Count > 0 && _taken(raises.Aggregate(healed, (all, r) => With(all, r.Stat, r.Total + Cap - r.Shown)), place) < limit)
            {
                var most = raises.MinBy(r => _taken(With(healed, r.Stat, r.Total + Cap - r.Shown), place));
                lacking = (most.Element, most.Shown, Cap);
            }
        }

        return lacking;
    }

    private static MainPlayer With(MainPlayer character, StatId stat, int value) =>
        character with { Stats = new StatList([.. character.Stats.Where(s => s.Id != stat), new Stat(stat, value)]) };
}
