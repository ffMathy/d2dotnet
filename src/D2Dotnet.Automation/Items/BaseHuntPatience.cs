using System.Globalization;
using D2Dotnet.Automation.Persistence;

namespace D2Dotnet.Automation.Items;

/// <summary>
/// How long the next round of every town's shops for the same runeword bases waits after rounds that bought nothing: twice
/// as long after each (half an hour, an hour, two... eight at most), at once again when a base not asked for before is
/// wanted. Kept per character and difficulty in <c>base-hunt-rounds-&lt;character&gt;[-&lt;difficulty&gt;].txt</c>; a file
/// that cannot be read or written costs a round more, no more than that.
/// </summary>
/// <param name="folder">The folder of the files; null to remember for the run only.</param>
public sealed class BaseHuntPatience(DataFolder? folder = null)
{
    /// <summary>The wait after the first round that bought nothing.</summary>
    public static readonly TimeSpan First = TimeSpan.FromMinutes(30);

    private const int MostDoublings = 4;
    private readonly Dictionary<StoreKey, Rounds?> _kept = [];

    private sealed record Rounds(int Empty, DateTime Last, IReadOnlyList<string> Asked);

    /// <summary>Whether a round that asks for <paramref name="asks"/> is worth making now.</summary>
    /// <param name="character">Their character and difficulty.</param>
    /// <param name="asks">What each vendor would be asked for.</param>
    /// <param name="now">The time.</param>
    public bool Worth(StoreKey character, IEnumerable<string> asks, DateTime now) =>
        Of(character) is not { } rounds || asks.Except(rounds.Asked, StringComparer.Ordinal).Any() || now >= rounds.Last + First * Math.Pow(2, Math.Min(rounds.Empty - 1, MostDoublings));

    /// <summary>Whether <paramref name="asks"/> holds something none of the rounds on record asked for (false with none on record).</summary>
    /// <param name="character">Their character and difficulty.</param>
    /// <param name="asks">What each vendor would be asked for.</param>
    public bool AsksNew(StoreKey character, IEnumerable<string> asks) => Of(character) is { } rounds && asks.Except(rounds.Asked, StringComparer.Ordinal).Any();

    /// <summary>A round made: forgotten when it bought something, else one more for nothing.</summary>
    /// <param name="character">Their character and difficulty.</param>
    /// <param name="asks">What each vendor was asked for.</param>
    /// <param name="bought">Whether something was bought.</param>
    /// <param name="now">The time.</param>
    public void Made(StoreKey character, IReadOnlyList<string> asks, bool bought, DateTime now)
    {
        var before = Of(character);
        // (All that was asked for since the last purchase: what a round asks for goes with their gold and the runes left, and with
        // only the last round's kept, two lists taking turns were each new again, every half an hour.)
        var same = before is not null && !asks.Except(before.Asked, StringComparer.Ordinal).Any();
        var rounds = _kept[character] = bought ? null : new Rounds(same ? before!.Empty + 1 : 1, now, [.. (before?.Asked ?? []).Union(asks, StringComparer.Ordinal)]);
        try
        {
            if (folder is not null)
                DataFolder.WriteAllLines(folder.PathOf(character, ".txt"), rounds is null ? [] : [$"{rounds.Empty}", rounds.Last.ToString("O", CultureInfo.InvariantCulture), .. rounds.Asked]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private Rounds? Of(StoreKey character)
    {
        if (!_kept.TryGetValue(character, out var rounds))
            _kept[character] = rounds = Read(character);
        return rounds;
    }

    private Rounds? Read(StoreKey character)
    {
        try
        {
            return folder is not null && DataFolder.ReadAllLines(folder.PathOf(character, ".txt")) is [var empty, var last, .. var asked]
                && int.TryParse(empty, CultureInfo.InvariantCulture, out var count) && count > 0
                && DateTime.TryParse(last, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) ? new Rounds(count, at, asked) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
