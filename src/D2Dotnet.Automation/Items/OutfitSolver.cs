using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// The search behind OutfitPlanner: the best of every whole outfit (hands, helm, armour, gloves, boots, belt, amulet, two rings)
// that can be made of the pieces, exact (OutfitSolverTests against every combination tried). Two things keep it small: a piece
// beaten in everything by another of its place is dropped, and a branch whose most hopeful end is no better than the best
// outfit found is not walked. It knows numbers only: what a piece is worth, adds and asks, its set.

/// <summary>What one place of the body holds: a ring pair, a weapon and a shield, a helm; or nothing.</summary>
internal sealed record OutfitChoice(IReadOnlyList<Item> Items, double Own, GearTotals Totals)
{
    /// <summary>The strength and dexterity each of its pieces asks beyond their own; 0 for one the character can wear as the character is.</summary>
    public int NeedsStrength { get; init; }

    /// <inheritdoc cref="NeedsStrength"/>
    public int NeedsDexterity { get; init; }

    /// <summary>The strength and dexterity it gives them.</summary>
    public int GivesStrength { get; init; }

    /// <inheritdoc cref="GivesStrength"/>
    public int GivesDexterity { get; init; }

    /// <summary>The bits of its set items (see <see cref="OutfitProblem.SetBonus"/>); 0 for none.</summary>
    public ulong Sets { get; init; }

    // Never the better choice than the other: worth no more, gives no more, asks no less, and no set is missing it. (More defence
    // than the other is worth `defensePoint` each at the most: beaten too when the other is worth that much more.)
    public bool BeatenBy(OutfitChoice other, double defensePoint) =>
        Sets == 0 && other.Own - Own >= defensePoint * Math.Max(0, Totals.Defense - other.Totals.Defense) && other.Totals.Covers(Totals with { Defense = int.MinValue }) && other.GivesStrength >= GivesStrength && other.GivesDexterity >= GivesDexterity
        && other.NeedsStrength == 0 && other.NeedsDexterity == 0;
}

/// <summary>What is to be solved.</summary>
internal sealed record OutfitProblem
{
    /// <summary>The choices of each place, an empty one among them.</summary>
    public required IReadOnlyList<IReadOnlyList<OutfitChoice>> Places { get; init; }

    /// <summary>What is on their whatever the character wears (charms).</summary>
    public GearTotals Always { get; init; }

    /// <summary>The worth of what counts over the whole outfit.</summary>
    public required Func<GearTotals, double> Whole { get; init; }

    /// <summary>As <see cref="Whole"/>, with no steps: never less, and never rising by more than <see cref="AtMost"/> says.</summary>
    public required Func<GearTotals, double> Smooth { get; init; }

    /// <summary>The most the totals can add to <see cref="Smooth"/>.</summary>
    public required Func<GearTotals, double> AtMost { get; init; }

    /// <summary>The most a point of defence can add to <see cref="Whole"/>.</summary>
    public double DefensePoint { get; init; }

    /// <summary>The points that may still go into Strength and Dexterity, the two together.</summary>
    public int Points { get; init; }

    /// <summary>The bonus of the set items of these bits worn together: its own worth and what it adds to the totals.</summary>
    public required Func<ulong, (double Own, GearTotals Totals)> SetBonus { get; init; }

    /// <summary>Whether the choices can be worn together: an order of putting them on in which each has what it asks.</summary>
    public required Func<IReadOnlyList<OutfitChoice>, bool> CanWear { get; init; }
}

/// <summary>The search.</summary>
internal sealed class OutfitSolver
{
    // Past so many outfits looked at, the best so far is taken (never met: OutfitSolverTests' full stash stays far under it).
    private const int MostLookedAt = 2_000_000;

    private readonly OutfitProblem _problem;
    private readonly OutfitChoice[][] _places;
    private readonly double[] _ownLeft;
    private readonly double[] _linearLeft;
    private readonly GearTotals[] _totalsLeft;
    private readonly ulong[] _setsLeft;
    private readonly (int Strength, int Dexterity)[] _givesLeft;
    private readonly Dictionary<ulong, (double Own, GearTotals Totals)> _mostOfSets = [];
    private readonly Dictionary<ulong, (double Own, GearTotals Totals)> _bonuses = [];
    private readonly OutfitChoice[] _chosen;
    private OutfitChoice[]? _best;
    private double _bestWorth = double.NegativeInfinity;

    private OutfitSolver(OutfitProblem problem)
    {
        _problem = problem;
        // (The places with the most between their best and their worst first: the bound closes soonest.)
        // The most promising piece of each place first: a good outfit is found at once, and most others are never looked at.
        double Promise(OutfitChoice c) => c.Own + problem.AtMost(GearTotals.Most(c.Totals, default));
        _places = [.. problem.Places.Select(p => Undominated(p, problem.DefensePoint)).Select(p => p.OrderByDescending(Promise).ToArray()).OrderByDescending(p => Promise(p[0]) - Promise(p[^1]))];
        _chosen = new OutfitChoice[_places.Length];
        (_ownLeft, _linearLeft, _totalsLeft, _setsLeft) = (new double[_places.Length + 1], new double[_places.Length + 1], new GearTotals[_places.Length + 1], new ulong[_places.Length + 1]);
        _givesLeft = new (int, int)[_places.Length + 1];
        for (var i = _places.Length - 1; i >= 0; i--)
        {
            _givesLeft[i] = (_givesLeft[i + 1].Strength + Math.Max(0, _places[i].Max(c => c.GivesStrength)), _givesLeft[i + 1].Dexterity + Math.Max(0, _places[i].Max(c => c.GivesDexterity)));
            _setsLeft[i] = _places[i].Aggregate(_setsLeft[i + 1], (bits, c) => bits | c.Sets);
            _ownLeft[i] = _ownLeft[i + 1] + _places[i].Max(c => c.Own);
            _linearLeft[i] = _linearLeft[i + 1] + _places[i].Max(Promise);
            _totalsLeft[i] = _totalsLeft[i + 1] + _places[i].Aggregate(default(GearTotals), (most, c) => GearTotals.Most(most, c.Totals));
        }
    }

    /// <summary>Outfits looked at.</summary>
    public int LookedAt { get; private set; }

    /// <summary>The best outfit's choices, in no order, and how many were looked at.</summary>
    public static (IReadOnlyList<OutfitChoice> Choices, double Worth, int LookedAt) Solve(OutfitProblem problem)
    {
        var solver = new OutfitSolver(problem);
        // (First of what the character can wear as the character is: an outfit there always is, and the mark for those whose pieces hold each other up.
        // Without it a Barbarian's heavy armour, tried in every way none of which they could put on, left them none at all.)
        if (problem.Places.Any(p => p.Any(Asks)) && problem.Places.All(p => p.Any(c => !Asks(c))))
        {
            var plain = new OutfitSolver(problem with { Places = [.. problem.Places.Select(p => (IReadOnlyList<OutfitChoice>)[.. p.Where(c => !Asks(c))])] });
            plain.Walk(0, 0, problem.Always, 0, default);
            (solver._best, solver._bestWorth, solver.LookedAt) = (plain._best, plain._bestWorth, plain.LookedAt);
        }

        solver.Walk(0, 0, problem.Always, 0, default);
        return (solver._best ?? [], solver._bestWorth, solver.LookedAt);

        static bool Asks(OutfitChoice c) => c.NeedsStrength > 0 || c.NeedsDexterity > 0;
    }

    private void Walk(int place, double own, GearTotals totals, ulong sets, Held held)
    {
        if (LookedAt >= MostLookedAt)
            return;
        if (place == _places.Length)
        {
            LookedAt++;
            var bonus = Bonus(sets);
            var worth = own + bonus.Own + _problem.Whole(totals + bonus.Totals);
            if (worth > _bestWorth && _problem.CanWear(_chosen))
                (_best, _bestWorth) = ([.. _chosen], worth);
            return;
        }

        foreach (var choice in _places[place])
        {
            var (ownNow, totalsNow) = (own + choice.Own, totals + choice.Totals);
            if (AtMost(place + 1, ownNow, totalsNow, sets | choice.Sets) <= _bestWorth)
                continue;
            // (Asking more than everything chosen, everything left and the points to spend could give: never to be put on.)
            var now = held.With(choice);
            if (now.NeedsStrength > now.GivesStrength + _givesLeft[place + 1].Strength + _problem.Points || now.NeedsDexterity > now.GivesDexterity + _givesLeft[place + 1].Dexterity + _problem.Points)
                continue;
            _chosen[place] = choice;
            Walk(place + 1, ownNow, totalsNow, sets | choice.Sets, now);
        }
    }

    // The most any outfit with what is chosen so far can be worth, two ways: every place left with the most of each thing any of
    // its pieces has (close when much is capped), and with its best piece as though nothing were capped (close when little is).
    private double AtMost(int place, double own, GearTotals totals, ulong chosen)
    {
        // (More pieces of a set never give less: the bonus of all that can still be had is the most any outfit from here has.)
        var most = MostOfSets(chosen | _setsLeft[place]);
        var with = totals + most.Totals;
        var sets = own + most.Own;
        return Math.Min(sets + _ownLeft[place] + _problem.Whole(with + _totalsLeft[place]),
            sets + _linearLeft[place] + _problem.Smooth(with));
    }

    private (double Own, GearTotals Totals) MostOfSets(ulong within)
    {
        if (within == 0)
            return default;
        if (!_mostOfSets.TryGetValue(within, out var most))
        {
            var bonus = _problem.SetBonus(within);
            _mostOfSets[within] = most = (Math.Max(0, bonus.Own), GearTotals.Most(bonus.Totals, default));
        }

        return most;
    }

    private (double Own, GearTotals Totals) Bonus(ulong sets)
    {
        if (sets == 0)
            return default;
        if (!_bonuses.TryGetValue(sets, out var bonus))
            _bonuses[sets] = bonus = _problem.SetBonus(sets);
        return bonus;
    }

    // What the choices so far ask at the most and give together.
    private readonly record struct Held(int NeedsStrength, int NeedsDexterity, int GivesStrength, int GivesDexterity)
    {
        public Held With(OutfitChoice c) => new(Math.Max(NeedsStrength, c.NeedsStrength), Math.Max(NeedsDexterity, c.NeedsDexterity),
            GivesStrength + Math.Max(0, c.GivesStrength), GivesDexterity + Math.Max(0, c.GivesDexterity));
    }

    private static OutfitChoice[] Undominated(IReadOnlyList<OutfitChoice> choices, double defensePoint)
    {
        var kept = new List<OutfitChoice>();
        foreach (var choice in choices.OrderByDescending(c => c.Own))
        {
            if (!kept.Exists(k => choice.BeatenBy(k, defensePoint)))
                kept.Add(choice);
        }

        return [.. kept];
    }
}
