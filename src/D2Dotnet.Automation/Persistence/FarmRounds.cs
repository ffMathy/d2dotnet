using System.Globalization;

namespace D2Dotnet.Automation.Persistence;

/// <summary>
/// How far a round of runs at a boss (<see cref="Farming.BossRun"/>) has come and when the next may start, kept across restarts in
/// <c>farm-rounds-&lt;character&gt;[-&lt;difficulty&gt;].txt</c>, one "runs-left next-round name" line for each kind of run.
/// </summary>
/// <param name="folder">Where the file is.</param>
/// <param name="who">Who plays, and on which difficulty; null while it cannot be told.</param>
// (Kept in memory only, every restart began three runs at the Countess again, 12 minutes of them, before the quest it was
// restarted for: run4018, 24 December 2026.)
public sealed class FarmRounds(DataFolder folder, Func<(string Character, Difficulty Difficulty)?> who)
{
    private readonly Lock _gate = new();

    /// <summary>What is kept of the runs called <paramref name="name"/>: the runs left of the round and when the next starts; null for nothing.</summary>
    /// <param name="name">The runs' name, with no line break.</param>
    public (int RunsLeft, DateTimeOffset NextRound)? Of(string name)
    {
        lock (_gate)
            return who() is { } now && Read(now).TryGetValue(name, out var kept) ? kept : null;
    }

    /// <summary>Keeps how far the runs called <paramref name="name"/> have come (an error writing is ignored: only a memory across restarts).</summary>
    /// <param name="name">The runs' name, with no line break.</param>
    /// <param name="runsLeft">The runs left of the round.</param>
    /// <param name="nextRound">When the next round may start.</param>
    public void Keep(string name, int runsLeft, DateTimeOffset nextRound)
    {
        lock (_gate)
        {
            if (who() is not { } now)
                return;
            var rounds = Read(now);
            rounds[name] = (runsLeft, nextRound);
            try
            {
                DataFolder.WriteAllLines(PathOf(now), rounds.Select(r =>
                    string.Create(CultureInfo.InvariantCulture, $"{r.Value.RunsLeft} {r.Value.NextRound.ToUnixTimeSeconds()} {r.Key}")));
            }
            catch (IOException)
            {
                // only a memory across restarts
            }
        }
    }

    private string PathOf((string Character, Difficulty Difficulty) now) => folder.PathOf(StoreKey.ForCharacterDifficulty("farm-rounds", now.Character, now.Difficulty), ".txt");

    private Dictionary<string, (int RunsLeft, DateTimeOffset NextRound)> Read((string Character, Difficulty Difficulty) now)
    {
        var rounds = new Dictionary<string, (int, DateTimeOffset)>(StringComparer.Ordinal);
        try
        {
            foreach (var line in DataFolder.ReadAllLines(PathOf(now)))
            {
                if (line.Split(' ', 3) is { Length: 3 } p && int.TryParse(p[0], CultureInfo.InvariantCulture, out var left) && long.TryParse(p[1], CultureInfo.InvariantCulture, out var next)
                    && next >= DateTimeOffset.MinValue.ToUnixTimeSeconds() && next <= DateTimeOffset.MaxValue.ToUnixTimeSeconds())
                    rounds[p[2]] = (left, DateTimeOffset.FromUnixTimeSeconds(next));
            }
        }
        catch (IOException)
        {
            // none yet
        }

        return rounds;
    }
}
