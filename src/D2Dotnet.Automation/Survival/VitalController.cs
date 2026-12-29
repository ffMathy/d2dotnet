using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

/// <summary>How their life, or their mana, is held: what is wanted of it and the controller that gets it there.</summary>
public sealed record VitalSettings
{
    /// <summary>The level wanted, percent: below it the controller asks for more than what is being lost.</summary>
    public required double Wanted { get; init; }

    /// <summary>Below this level (percent) a potion is drunk though part of it may run over; above it only one that fits.</summary>
    public required double DrinkBelow { get; init; }

    /// <summary>The controller's gains: of points short, into points a second.</summary>
    public required PidGains Gains { get; init; }

    /// <summary>How long a drink takes to show: the key, the game's next step, the read (0.5 to 1.0 s in the recordings).</summary>
    public TimeSpan Onset { get; init; } = TimeSpan.FromSeconds(0.8);

    /// <summary>A second potion is worth it only when it raises what the character is given a second by this share.</summary>
    public double WorthMore { get; init; } = 0.15;

    /// <summary>
    /// How long the worst second of the last few counts on, fading by two thirds: monsters strike in bursts, and the next is
    /// taken to be like the last.
    /// </summary>
    public TimeSpan BurstMemory { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>How long the need has to stay above what the potions give before they are taken not to keep up.</summary>
    public TimeSpan SaturatedFor { get; init; } = TimeSpan.FromSeconds(1);
}

/// <summary>A potion drunk: which, and when.</summary>
/// <param name="Potion">The potion.</param>
/// <param name="At">When its key was pressed.</param>
public readonly record struct PotionDrunk(ItemId Potion, DateTime At);

/// <summary>A reading of one vital (life or mana), in points.</summary>
/// <param name="At">When it was read.</param>
/// <param name="Points">The life or mana.</param>
/// <param name="Max">All of it.</param>
/// <param name="Forecast">
/// Where the potions at work will have taken it, percent, as the game itself forecasts it (stat 74 of their base stats for life,
/// 26 for mana; 100 at most); null with none at work.
/// </param>
public readonly record struct VitalReading(DateTime At, double Points, double Max, int? Forecast);

/// <summary>What the controller makes of a vital: what the character loses, what the character is given and what the character needs, in points a second.</summary>
public sealed record VitalDemand
{
    /// <summary>The life or mana now, in points.</summary>
    public required double Points { get; init; }

    /// <summary>All of it.</summary>
    public required double Max { get; init; }

    /// <summary>What the character loses a second, what the potions give not set off against it (filtered).</summary>
    public double Loss { get; init; }

    /// <summary>What the worst second of late took, fading: what the next may take.</summary>
    public double Burst { get; init; }

    /// <summary>What the worst second of the readings took, not fading: how hard what stands there strikes.</summary>
    public double Hardest { get; init; }

    /// <summary>What the character has to be given a second to hold or win back the level wanted.</summary>
    public double Needed { get; init; }

    /// <summary>The least that was needed at any reading of the last <see cref="VitalSettings.SaturatedFor"/>; 0 when they go back less far.</summary>
    public double NeededAllAlong { get; init; }

    /// <summary>The potions at work, the ones just drunk with them.</summary>
    public PotionsAtWork Working { get; init; }

    /// <summary>The last answer of the controller, its parts apart.</summary>
    public PidOutput Answer { get; init; }

    /// <summary>The level now, percent.</summary>
    public double Percent => Max > 0 ? 100 * Points / Max : 100;
}

/// <summary>
/// The potion controller of one vital (.claude/rules/roles-and-registration.md): follows the readings of the last seconds and the
/// potions drunk through a <see cref="PidController"/>, and says how many points a second the character needs. Pure: the same readings
/// give the same answer, and the readings are forgotten on a new game, an area load and a death (<see cref="VitalsHistory"/>).
/// </summary>
/// <remarks>
/// P asks for what is missing to the wanted level, spread over the gain's time; D (gain 1) for as much as is being lost now,
/// which is what holds the level; I for more when a loss goes on that the two do not answer. What the potions at work give is
/// hidden in the measured change, so it is added back: the need is of all the healing, not of some more of it.
/// </remarks>
public sealed class VitalController
{
    // A rise of more than this share of the whole between two reads is no potion's tick (its healing comes in steps of 0.8 s).
    private const double LeapOf = 0.1;

    private readonly VitalSettings _settings;
    private readonly PidController _pid;
    private readonly PotionEffects _effects;
    private readonly PotionType _kind;

    /// <summary>A controller of life (healing potions) or mana (mana potions).</summary>
    /// <param name="kind">The kind of potion that fills it.</param>
    /// <param name="settings">What is wanted of it.</param>
    /// <param name="effects">What the potions give.</param>
    public VitalController(PotionType kind, VitalSettings settings, PotionEffects effects)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(effects);
        (_kind, _settings, _effects, _pid) = (kind, settings, effects, new PidController(settings.Gains));
    }

    /// <summary>The settings.</summary>
    public VitalSettings Settings => _settings;

    /// <summary>What the character needs after <paramref name="readings"/> with the potions of <paramref name="drunk"/> drunk.</summary>
    /// <param name="readings">Oldest first, at least one.</param>
    /// <param name="drunk">The potions drunk of late, of any kind.</param>
    /// <param name="class">Their class (what a potion gives depends on it).</param>
    public VitalDemand Follow(IReadOnlyList<VitalReading> readings, IReadOnlyList<PotionDrunk> drunk, CharacterClass @class)
    {
        ArgumentNullException.ThrowIfNull(readings);
        ArgumentNullException.ThrowIfNull(drunk);
        ArgumentOutOfRangeException.ThrowIfZero(readings.Count);
        readings = OfTheWholeNow(readings);
        var drinks = new List<(DateTime Shows, PotionEffect Effect)>();
        foreach (var drink in drunk.OrderBy(d => d.At))
        {
            if (_effects.KindOf(drink.Potion) == _kind && _effects.Of(drink.Potion, @class) is { Seconds: > 0 } effect)
                drinks.Add((drink.At + _settings.Onset, effect));
        }

        var fastest = _effects.FastestFor(_kind, @class);
        var state = default(PidState);
        var answer = default(PidOutput);
        var work = default(PotionsAtWork);
        var workAt = drinks.Count > 0 && drinks[0].Shows < readings[0].At ? drinks[0].Shows : readings[0].At;
        var next = 0;
        var needs = new List<(DateTime At, double Needed)>(readings.Count);
        var (before, beforeThat) = ((VitalReading?)null, (VitalReading?)null);
        foreach (var reading in readings)
        {
            // The potions at work at this reading.
            for (; next < drinks.Count && drinks[next].Shows <= reading.At; next++)
            {
                work = work.After((drinks[next].Shows - workAt).TotalSeconds).With(drinks[next].Effect);
                workAt = drinks[next].Shows;
            }

            (work, workAt) = (work.After((reading.At - workAt).TotalSeconds), reading.At);
            if (next > 0)
                work = AsForecast(work, reading, drinks[next - 1].Shows, drinks[next - 1].Effect);

            var measured = Math.Min(reading.Points, reading.Max);
            // A leap up that no potion over time makes: a rejuvenation, a healer. No slope comes of it. (Back to where it was
            // before one low read is none: the low read was not true, and goes out of the slope as it came in.)
            if (before is { } last && measured - Math.Max(last.Points, beforeThat?.Points ?? 0) > work.Rate * (reading.At - last.At).TotalSeconds + reading.Max * LeapOf)
                state = state.MovedTo(measured);
            answer = _pid.Step(state, reading.Max * _settings.Wanted / 100, measured, reading.At, 0, fastest);
            state = answer.State;
            (beforeThat, before) = (before, reading);
            needs.Add((reading.At, answer.Wanted + work.Rate));
        }

        var now = readings[^1];
        var loss = Math.Max(0, work.Rate - state.Slope);
        // (The ones whose healing does not show yet are on their way: nothing more is drunk for what they will do.)
        for (; next < drinks.Count; next++)
            work = work.With(drinks[next].Effect);
        var since = now.At - _settings.SaturatedFor;
        return new VitalDemand
        {
            Points = now.Points,
            Max = now.Max,
            Loss = loss,
            Burst = BurstOf(readings, _settings.BurstMemory),
            Hardest = BurstOf(readings, null),
            Needed = Math.Max(0, needs[^1].Needed),
            NeededAllAlong = needs[0].At <= since ? Math.Max(0, needs.Where(n => n.At >= since).Min(n => n.Needed)) : 0,
            Working = work,
            Answer = answer,
        };
    }

    // The readings as they lead to the life there is now. All of their life changes under them (an Oak Sage dies, Battle Orders run out) and the
    // game keeps the share: the points that go with it were struck off by nobody (LifeShares). Read as a loss they were 339 in 0.2 s in the
    // middle of a fight; run4340 11:57:17 and 12:02:26, 28 December 2026.
    // (What was struck off before it stays the points it was: a blow takes as many off less life. Shrunk with the whole, 700 lost within a second to Diablo's beam as the
    // Oak Sage died in it were 165, the way to the portal seemed safe, and the character died on it; run4396 02:51:13, 29 December 2026.)
    private static IReadOnlyList<VitalReading> OfTheWholeNow(IReadOnlyList<VitalReading> readings)
    {
        var whole = readings[^1].Max;
        return whole <= 0 || readings.All(r => r.Max <= 0 || Math.Abs(r.Max - whole) < 0.5)
            ? readings
            : LeadingTo(readings, whole);
    }

    private static VitalReading[] LeadingTo(IReadOnlyList<VitalReading> readings, double whole)
    {
        var told = readings.ToArray();
        for (var i = told.Length - 2; i >= 0; i--)
        {
            var (was, then) = (readings[i], readings[i + 1]);
            // (Across the change itself: the share lost, of the whole it left.)
            var lost = was.Max > 0 && then.Max > 0 && Math.Abs(was.Max - then.Max) >= 0.5 ? (was.Points / was.Max - then.Points / then.Max) * then.Max : was.Points - then.Points;
            var points = told[i + 1].Points + lost;
            told[i] = was with { Points = points, Max = Math.Max(whole, points) };
        }

        return told;
    }

    // The worst fall within a second, fading with its age over the memory given (null: not at all).
    private static double BurstOf(IReadOnlyList<VitalReading> readings, TimeSpan? memory)
    {
        var now = readings[^1].At;
        var worst = 0.0;
        for (int from = 0, to = 0; to < readings.Count; to++)
        {
            while ((readings[to].At - readings[from].At).TotalSeconds > 1)
                from++;
            var high = 0.0;
            for (var i = from; i < to; i++)
                high = Math.Max(high, readings[i].Points);
            var fell = high - readings[to].Points;
            // (More than a second since the read before: what it took a second.)
            if (to > 0 && from == to)
                fell = (readings[to - 1].Points - readings[to].Points) / (readings[to].At - readings[to - 1].At).TotalSeconds;
            if (fell > 0)
                worst = Math.Max(worst, fell * (memory is { } fades ? Math.Exp(-(now - readings[to].At) / fades) : 1));
        }

        return worst;
    }

    // The game's own forecast of where the potions take them tells what they have left: it shows a potion that gives double.
    // (Only of a potion known to be drunk: the mana potion's state stays on long after, and with it no mana potion was drunk at
    // 1% before the High Council.)
    // The most a potion is seen to give over what the tables say: the game's forecast showed one giving double.
    private const double ForecastAtMost = 3;

    private static PotionsAtWork AsForecast(PotionsAtWork work, VitalReading reading, DateTime lastShows, PotionEffect last)
    {
        var forecast = AsForecastUncapped(work, reading, lastShows);
        // (Crammed into the potion's last moments, 260 left in 0.08 s read as 3306 a second of healing, and the loss, healing
        // less the slope, as 3306 a second: the character left the game at 78 % life with a Venom Lord about, run2879 09:01:42; 7 of 24
        // leaves of runs 2860-2889 said a thousand a second or more. What is left beyond that pace takes longer.)
        var most = ForecastAtMost * (last.Seconds > 0 ? last.Amount / last.Seconds : 0);
        return most > 0 && forecast.Rate > most ? new PotionsAtWork(forecast.Amount, forecast.Amount / most) : forecast;
    }

    private static PotionsAtWork AsForecastUncapped(PotionsAtWork work, VitalReading reading, DateTime lastShows)
    {
        if (work.Seconds <= 0)
            return work;
        if (reading.Forecast is not { } percent)
            return (reading.At - lastShows).TotalSeconds > 0.7 ? default : work; // (over, or not shown yet)
        var left = Math.Max(0, reading.Max * percent / 100 - reading.Points);
        return work with { Amount = percent >= 100 ? Math.Max(work.Amount, left) : left };
    }
}
