namespace D2Dotnet.Automation.Learned;

/// <summary>
/// How far a round of runs at a boss (<see cref="Farming.BossRun"/>) has come and when the next may start, for each kind of run, each
/// character and each difficulty, while the bot runs.
/// </summary>
/// <param name="who">Who plays, and on which difficulty; null while it cannot be told.</param>
public sealed class FarmRounds(Func<(string Character, Difficulty Difficulty)?> who)
{
    private readonly Lock _gate = new();
    private readonly PerCharacter<Dictionary<string, (int RunsLeft, DateTimeOffset NextRound)>> _rounds = new(who);

    /// <summary>What is kept of the runs called <paramref name="name"/>: the runs left of the round and when the next starts; null for nothing.</summary>
    /// <param name="name">The runs' name.</param>
    public (int RunsLeft, DateTimeOffset NextRound)? Of(string name)
    {
        lock (_gate)
            return _rounds.Now is { } rounds && rounds.TryGetValue(name, out var kept) ? kept : null;
    }

    /// <summary>Keeps how far the runs called <paramref name="name"/> have come.</summary>
    /// <param name="name">The runs' name.</param>
    /// <param name="runsLeft">The runs left of the round.</param>
    /// <param name="nextRound">When the next round may start.</param>
    public void Keep(string name, int runsLeft, DateTimeOffset nextRound)
    {
        lock (_gate)
        {
            if (_rounds.Now is { } rounds)
                rounds[name] = (runsLeft, nextRound);
        }
    }
}
