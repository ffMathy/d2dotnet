namespace D2Dotnet.Automation.Navigation;

/// <summary>
/// Tells when the moves of a walk undo one another: one after the other ends where an earlier one did, and none on new
/// ground. Two ways of moving that each take them back for the other (a hop over a wall, the walk round it) go on for ever so.
/// </summary>
/// <remarks>
/// (The Ruined Fane, 2026-12-14: a hop on, ten steps back on foot, 225 times, until the five minutes' stall guard ended the run.)
/// </remarks>
internal sealed class ToAndFro
{
    /// <summary>The moves in a row that end where the character has been: two there and two back.</summary>
    public const int MostMoves = 4;

    // As near as this is the same spot.
    private const int SameSpot = 3;

    private readonly List<Point> _ends = [];
    private int _again;

    /// <summary>The two spots the character went between last.</summary>
    public (Point One, Point Other) Between { get; private set; }

    /// <summary>"To and fro between ... and ...".</summary>
    public override string ToString() => $"To and fro between {Between.One} and {Between.Other}";

    /// <summary>
    /// An errand on the way (a chest, an item, a fight) took them from <paramref name="from"/> to <paramref name="to"/>: the moves before it say
    /// nothing of those after it, which lead over the same ground again.
    /// </summary>
    // (Four chests round one spot of the Jail were four moves back to it: to town by portal and on by waypoint, a minute, with the way open;
    // run4109 18:20:38-18:21:37, 25 December 2026.)
    public void Errand(Point from, Point to)
    {
        if (from.DistanceTo(to) <= SameSpot)
            return;
        _ends.Clear();
        _again = 0;
    }

    /// <summary>A move that ended at <paramref name="at"/>; true when it is one too many to and fro (then looked at anew).</summary>
    public bool Moved(Point at)
    {
        if (_ends.Count > 0 && _ends[^1].DistanceTo(at) <= SameSpot)
            return false; // (a move that got them nowhere is the stuck handlers')
        _again = _ends.Any(p => p.DistanceTo(at) <= SameSpot) ? _again + 1 : 0;
        if (_again < MostMoves)
        {
            _ends.Add(at);
            return false;
        }

        Between = (_ends[^1], at);
        _ends.Clear();
        _again = 0;
        return true;
    }
}
