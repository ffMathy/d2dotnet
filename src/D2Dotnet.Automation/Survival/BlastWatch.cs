using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

/// <summary>
/// When a monster that blows up as it dies, or casts a frost nova then, last took life off the character: what a blast took is over with it, and is
/// no measure of what the next seconds take.
/// </summary>
// (Two undead Stygian Dolls dead at once, 100 % to 42 %, one more monster 7 off: "losing 293 a second" and out of the game, the High Council
// fought for nothing; run4082 11:13:33, 25 December 2026.)
internal sealed class BlastWatch
{
    // The blast comes with the death or a few reads after it, a nova's ring after its 14 frames (missiles.txt, coldunique) at its farthest.
    private static readonly TimeSpan Together = TimeSpan.FromMilliseconds(600);

    // After a longer pause (a level loading, a new game) nothing is held against the last look.
    private static readonly TimeSpan LooksApart = TimeSpan.FromSeconds(1);

    // What one does as it dies reaches no further: those beyond are not looked up.
    private const int Farthest = 20;

    // The share of their life from which a fall is a blast's.
    private const double Takes = 0.05;

    // A fall worth a line in the log: what it is told by, to be held against what it was.
    private const double Told = 0.15;

    // How long before or after such a fall the end of one that blows up is told with it.
    private static readonly TimeSpan ToldWithin = TimeSpan.FromSeconds(3);

    private readonly Lock _gate = new();
    private DateTime _fell = DateTime.MinValue;

    /// <summary>Told of every great fall of their life, and of one that blows up gone just before or after it (null: nobody is).</summary>
    public Action<string>? Said { get; init; }

    private HashSet<UnitId> _beside = [];
    private DateTime _looked = DateTime.MinValue, _gone = DateTime.MinValue, _last = DateTime.MinValue;
    private double _life;

    /// <summary>Looks once more; returns when a blast last took life off the character (<see cref="DateTime.MinValue"/>: none did).</summary>
    /// <param name="now">The time of the look.</param>
    /// <param name="life">Their life, as a share of all of it.</param>
    /// <param name="at">Where the character stands.</param>
    /// <param name="enemies">The enemies about, those beside the character among them.</param>
    /// <param name="reach">How far what one does as it dies reaches, in subtiles (0: it does nothing).</param>
    public DateTime Look(DateTime now, double life, Point at, IReadOnlyList<Monster> enemies, Func<Monster, double> reach)
    {
        using var held = _gate.EnterScope();
        if (now - _looked > LooksApart)
        {
            (_gone, _last) = (DateTime.MinValue, DateTime.MinValue);
            _beside.Clear();
        }
        else
        {
            if (_beside.Any(id => enemies.All(m => m.Id != id)))
            {
                _gone = now;
                if (now - _fell <= ToldWithin)
                    Said?.Invoke($"One that does something as it dies is gone {(now - _fell).TotalMilliseconds:F0} ms after that fall.");
            }

            if (_life - life >= Takes && now - _gone <= Together)
                _last = now;
            if (_life - life >= Told)
            {
                _fell = now;
                var about = enemies.Where(m => reach(m) > 0).Select(m => $"{m.Position.DistanceTo(at):F0} off").ToList();
                Said?.Invoke($"Life fell from {_life:P0} to {life:P0} in {(now - _looked).TotalMilliseconds:F0} ms: {(_last == now ? "a blast" : "no blast")}, the last that does something as it dies gone "
                    + $"{(now - _gone <= ToldWithin ? $"{(now - _gone).TotalMilliseconds:F0} ms before" : "no time of late")}, alive still: {(about.Count == 0 ? "none" : string.Join(", ", about))}.");
            }
        }

        _beside = [.. enemies.Where(m => m.Position.DistanceTo(at) is <= Farthest and var off && reach(m) is > 0 and var far && off <= far).Select(m => m.Id)];
        (_looked, _life) = (now, life);
        return _last;
    }
}
