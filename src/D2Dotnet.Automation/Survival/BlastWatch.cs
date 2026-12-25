using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

/// <summary>
/// When a monster that blows up as it dies last took life off the character: what a blast took is over with it, and is no measure of what the
/// next seconds take.
/// </summary>
// (Two undead Stygian Dolls dead at once, 100 % to 42 %, one more monster 7 off: "losing 293 a second" and out of the game, the High Council
// fought for nothing; run4082 11:13:33, 25 December 2026.)
internal sealed class BlastWatch
{
    // The blast comes with the death or a few reads after it.
    private static readonly TimeSpan Together = TimeSpan.FromMilliseconds(400);

    // After a longer pause (a level loading, a new game) nothing is held against the last look.
    private static readonly TimeSpan LooksApart = TimeSpan.FromSeconds(1);

    // How near one counts as beside the character: its blast reaches 5, and it runs on between two looks.
    private const int Beside = 8;

    // The share of their life from which a fall is a blast's.
    private const double Takes = 0.05;

    private readonly Lock _gate = new();
    private HashSet<UnitId> _beside = [];
    private DateTime _looked = DateTime.MinValue, _gone = DateTime.MinValue, _last = DateTime.MinValue;
    private double _life;

    /// <summary>Looks once more; returns when a blast last took life off the character (<see cref="DateTime.MinValue"/>: none did).</summary>
    /// <param name="now">The time of the look.</param>
    /// <param name="life">Their life, as a share of all of it.</param>
    /// <param name="at">Where the character stands.</param>
    /// <param name="enemies">The enemies about, those beside the character among them.</param>
    /// <param name="bursts">Whether one blows up as it dies.</param>
    public DateTime Look(DateTime now, double life, Point at, IReadOnlyList<Monster> enemies, Func<Monster, bool> bursts)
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
                _gone = now;
            if (_life - life >= Takes && now - _gone <= Together)
                _last = now;
        }

        _beside = [.. enemies.Where(m => m.Position.DistanceTo(at) <= Beside && bursts(m)).Select(m => m.Id)];
        (_looked, _life) = (now, life);
        return _last;
    }
}
