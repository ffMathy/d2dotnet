using D2Dotnet.Game;

namespace D2Dotnet.Automation.Survival;

/// <summary>How soon the bosses near die, at the pace their life has been falling in the last seconds.</summary>
// (Hephasto went from 100 % to 7 % in 15 s, 6 % a second, and the game was left a second before the end: one double blow, 82 % to 47 %, and the way
// home too long; run4389 23:11:57, 28 December 2026.)
internal sealed class BossFallWatch
{
    // How far back a boss's life is looked at, and the least of that a pace is judged by: some casts of any skill.
    private static readonly TimeSpan Kept = TimeSpan.FromSeconds(6), Judged = TimeSpan.FromSeconds(3);

    private readonly Lock _gate = new();
    private readonly Dictionary<UnitId, List<(DateTime At, double Life)>> _seen = [];

    /// <summary>Looks once more; returns how long until the last of <paramref name="bosses"/> dies, or null with none, or one whose life does not fall or was not seen long enough.</summary>
    /// <param name="now">The time of the look.</param>
    /// <param name="bosses">The bosses near, as just read.</param>
    public TimeSpan? Look(DateTime now, IReadOnlyCollection<Monster> bosses)
    {
        using var held = _gate.EnterScope();
        foreach (var gone in _seen.Keys.Where(id => bosses.All(b => b.Id != id)).ToList())
            _seen.Remove(gone);
        TimeSpan? last = null;
        var known = bosses.Count > 0;
        foreach (var boss in bosses)
        {
            if (!_seen.TryGetValue(boss.Id, out var seen))
                _seen[boss.Id] = seen = [];
            var life = (boss.GetStat(StatId.Life) ?? 0) / (double)Monster.FullLife;
            seen.RemoveAll(r => now - r.At > Kept);
            seen.Add((now, life));
            var (over, lost) = (now - seen[0].At, seen[0].Life - life);
            if (over < Judged || lost <= 0)
                known = false;
            else if (over * (life / lost) is var left && (last is null || left > last))
                last = left;
        }

        return known ? last : null;
    }
}
