namespace D2Dotnet.Automation.Items;

/// <summary>
/// How long the next round of every town's shops for the same runeword bases waits after rounds that bought nothing: twice
/// as long after each (half an hour, an hour, two... eight at most), at once again when a base not asked for before is
/// wanted. Kept for each character and difficulty, while the bot runs.
/// </summary>
public sealed class BaseHuntPatience
{
    /// <summary>The wait after the first round that bought nothing.</summary>
    public static readonly TimeSpan First = TimeSpan.FromMinutes(30);

    private const int MostDoublings = 4;
    private readonly Dictionary<(string Character, Difficulty Difficulty), Rounds> _kept = [];

    private sealed record Rounds(int Empty, DateTime Last, IReadOnlyList<string> Asked);

    /// <summary>Whether a round that asks for <paramref name="asks"/> is worth making now.</summary>
    /// <param name="character">Their character and difficulty.</param>
    /// <param name="asks">What each vendor would be asked for.</param>
    /// <param name="now">The time.</param>
    public bool Worth((string Character, Difficulty Difficulty) character, IEnumerable<string> asks, DateTime now) =>
        Of(character) is not { } rounds || asks.Except(rounds.Asked, StringComparer.Ordinal).Any() || now >= rounds.Last + First * Math.Pow(2, Math.Min(rounds.Empty - 1, MostDoublings));

    /// <summary>Whether <paramref name="asks"/> holds something none of the rounds on record asked for (false with none on record).</summary>
    /// <param name="character">Their character and difficulty.</param>
    /// <param name="asks">What each vendor would be asked for.</param>
    public bool AsksNew((string Character, Difficulty Difficulty) character, IEnumerable<string> asks) => Of(character) is { } rounds && asks.Except(rounds.Asked, StringComparer.Ordinal).Any();

    // Those of the asks that none of the rounds on record had.
    internal IReadOnlySet<string> New((string Character, Difficulty Difficulty) character, IEnumerable<string> asks) =>
        asks.Except(Of(character)?.Asked ?? [], StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);

    /// <summary>A round made: forgotten when it bought something, else one more for nothing.</summary>
    /// <param name="character">Their character and difficulty.</param>
    /// <param name="asks">What each vendor was asked for.</param>
    /// <param name="bought">Whether something was bought.</param>
    /// <param name="now">The time.</param>
    public void Made((string Character, Difficulty Difficulty) character, IReadOnlyList<string> asks, bool bought, DateTime now)
    {
        var before = Of(character);
        // (All that was asked for since the last purchase: what a round asks for goes with their gold and the runes left, and with
        // only the last round's kept, two lists taking turns were each new again, every half an hour.)
        var same = before is not null && !asks.Except(before.Asked, StringComparer.Ordinal).Any();
        if (bought)
            _kept.Remove(character);
        else
            _kept[character] = new Rounds(same ? before!.Empty + 1 : 1, now, [.. (before?.Asked ?? []).Union(asks, StringComparer.Ordinal)]);
    }

    private Rounds? Of((string Character, Difficulty Difficulty) character) => _kept.GetValueOrDefault(character);
}
