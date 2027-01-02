namespace D2Dotnet.Automation.Navigation;

// Stage 30 of the architecture's migration (.claude/rules/flow-and-interrupts.md): the state of one walk, made by the call and dropped with it.
// It holds what the SampleBot's Bot kept in fields for the walk in progress (_walkTarget and _walkPath, which a walk
// inside a walk overwrote for the outer one; _walkingToName, put back by hand) and what WalkToCore kept in locals that
// the interjections read (the failed steps, the path found last).

/// <summary>One walk in progress: where to, what is there, and how it is going.</summary>
public sealed class WalkSession
{
    /// <summary>A walk to <paramref name="target"/>, where <paramref name="what"/> is (for the panel).</summary>
    /// <param name="target">Where the character walks to.</param>
    /// <param name="what">What is there, by name ("Akara", "on through the Black Marsh").</param>
    /// <param name="outer">The walk this one is made inside (a pick-up on the way), if any.</param>
    public WalkSession(Point target, string what, WalkSession? outer = null)
    {
        ArgumentNullException.ThrowIfNull(what);
        (Target, What, Outer) = (target, what, outer);
    }

    /// <summary>Where the character walks to.</summary>
    public Point Target { get; }

    /// <summary>What is there, by name, for the panel.</summary>
    public string What { get; }

    /// <summary>The walk this one is made inside, if any.</summary>
    public WalkSession? Outer { get; }

    /// <summary>The walk in words: "walking to Akara", but "walking on through KurastDocks" when no place has a name there.</summary>
    public string Words => What.StartsWith("on through ", StringComparison.Ordinal) ? $"walking {What}" : $"walking to {What}";

    /// <summary>The way ahead: the path walked now, or the teleport path while the character hops (monsters coming at them along it).</summary>
    public IReadOnlyList<Point>? Path { get; set; }

    /// <summary>The path found last (kept for 1.5 s while the character is still on it, instead of searching again at each step).</summary>
    public IReadOnlyList<Point>? LastPath { get; set; }

    /// <summary>When <see cref="LastPath"/> was found.</summary>
    public DateTime LastPathAt { get; set; } = DateTime.MinValue;

    /// <summary>What goes round ("round the poison cloud"), for the panel, while <see cref="LastPath"/> does; else null.</summary>
    internal string? Round { get; set; }

    /// <summary>What the dangerous ground on <see cref="LastPath"/> cost when it was last weighed: weighed again only when it costs more.</summary>
    internal float Weighed { get; set; }

    // The steps left on foot before the hop that left them with more of them.
    private int? _stepsBefore;

    /// <summary>
    /// True between the hops of a way over a wall or the lava: where the character stands now the character has farther to go on foot than before
    /// the character hopped, so the rest of the hops are made, whatever mana is to be kept for the fights. (Run 2667, the River of Flame
    /// at half their mana: one hop of two, the walk back round for want of the mana, the hop again, for two minutes.)
    /// </summary>
    public bool Crossing { get; private set; }

    /// <summary>The character hopped along the teleport path, from where <paramref name="stepsLeft"/> were left on foot.</summary>
    public void Hopped(int stepsLeft) => _stepsBefore ??= stepsLeft;

    /// <summary>The way on foot from where the character is now has <paramref name="steps"/>.</summary>
    public void OnFoot(int steps)
    {
        Crossing = _stepsBefore is { } before && steps > before + 10;
        if (!Crossing)
            _stepsBefore = null;
    }

    /// <summary>Their hops and their steps on foot undid one another: the rest of this walk is on foot, and kept to.</summary>
    internal bool KeepsToFoot { get; set; }

    /// <summary>Whether the moves of this walk undo one another.</summary>
    internal ToAndFro ToAndFro { get; } = new();

    /// <summary>The monsters met on this walk, which its way is weighed by.</summary>
    internal MetOnWay Met { get; private set; } = new();

    /// <summary>Keeps this walk, past monsters, from going from one way to another and back.</summary>
    internal WayKept Way { get; private set; } = new();

    /// <summary>Goes on with what <paramref name="before"/>, the walk past monsters before this one, met and kept to, when it led to the same place.</summary>
    // (A run past monsters is a walk anew every few steps: each began with nobody met and its changes of way uncounted, and the character still turned six times
    // in 45 s; run4665 10:45:03-10:45:48, 2 January 2027.)
    internal void GoesOnFrom(WalkSession? before)
    {
        if (before is not null && before.Target == Target)
            (Met, Way, LastPath) = (before.Met, before.Way, before.LastPath);
    }

    // How often those in the only way on were fought, and steps taken back from them, with none of them hurt.
    internal int ClearedInVain { get; set; }

    /// <summary>What was used to get it out of the way on this walk (a barrel), once each.</summary>
    internal HashSet<D2Dotnet.Game.UnitId> Cleared { get; } = [];

    // Where the character stood each time this walk went round monsters on its way.
    private readonly List<Point> _roundFrom = [];

    // Those of them the character has walked away from since.
    private readonly HashSet<Point> _leftSince = [];

    /// <summary>The character stands at <paramref name="me"/> at the head of a round of this walk.</summary>
    internal void At(Point me) => _leftSince.UnionWith(_roundFrom.Where(from => from.DistanceTo(me) > 4));

    /// <summary>
    /// Whether the way <paramref name="around"/> monsters from <paramref name="me"/> is a new one, noted then; false when it leads back to where the
    /// character went round others before: with monsters on both ways the character went from one to the other and back, each way clear for
    /// the 25 steps looked at until they had walked to it, and the trip through town began anew (Jail Level 2, run3946
    /// 19:54:43-19:54:48, 23 December 2026). False too back where the character went round some and walked off: eight steps along the way round, those
    /// it was for were too far along to count, and the short way led back to them, until the walk ended (Maggot Lair, run4428 12:55:56-12:56:02, 29 December 2026).
    /// True all the same when the fight is of no use (<paramref name="held"/>: only monsters none of their skills hurts, and no mercenary): there the way round is all there is.
    /// </summary>
    // (In the open desert of the Far Oasis, a way round Sand Warriors immune to lightning known and no longer than the straight one, they were fought through three times
    // for nothing and the game was left as if they held the only way on; run4429 13:06:51, 29 December 2026.)
    internal bool GoesRound(Point me, IReadOnlyList<Point> around, bool held = false)
    {
        if (!held && _leftSince.Any(from => from.DistanceTo(me) <= 4))
            return false;
        if (!held && _roundFrom.Any(from => from.DistanceTo(me) > 4 && around.Take(25).Any(p => p.DistanceTo(from) <= 2)))
            return false;
        if (_roundFrom.Count == 0 || _roundFrom[^1].DistanceTo(me) > 4)
            _roundFrom.Add(me);
        return true;
    }

    /// <summary>The steps in a row that did not get them on (10 and the character is stuck).</summary>
    public int Failures { get; set; }

    /// <summary>The teleportation pads stepped on in this walk (<see cref="TeleportPads"/>), by their places.</summary>
    public HashSet<Point> PadsUsed { get; } = [];

    /// <summary>The pads of these that did not carry the character.</summary>
    public HashSet<Point> PadsFailed { get; } = [];

    /// <summary>How often a pad was stepped on in this walk.</summary>
    public int Crossings { get; set; }

    /// <summary>
    /// The spots the character teleported over a wall the map does not show from (stage 31: was WalkToCore's local, read by the
    /// HiddenWallStuckHandler): landing on the wrong side of it, the path led round and back to the same spot.
    /// </summary>
    public IList<Point> OverWalls { get; } = new List<Point>();

    /// <summary>The townsfolk who stood in the way of this walk: how often each was stepped back for where they stand.</summary>
    internal Dictionary<D2Dotnet.Game.UnitId, (Point At, int Times)> SteppedBackFor { get; } = [];
}
