using System.Globalization;

namespace D2Dotnet.Automation.Persistence;

/// <summary>
/// What each levelling area gave, per character and difficulty. Kept across restarts: two trips tell what an area is worth, and
/// each restart had their make them again in the poor ones.
/// </summary>
/// <remarks>
/// Default <see cref="AreaYieldFileStore"/>, text files in the <see cref="DataFolder"/>. Register one of your own before
/// <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="IAreaYieldStore"/></example>
public interface IAreaYieldStore
{
    /// <summary>What is kept for <paramref name="character"/> on <paramref name="difficulty"/>; none when there is no file or it cannot be read.</summary>
    IReadOnlyList<AreaYield> Load(string character, Difficulty difficulty);

    /// <summary>Keeps <paramref name="yields"/> (an error writing is ignored: only a memory across restarts).</summary>
    void Save(string character, Difficulty difficulty, IEnumerable<AreaYield> yields);
}

/// <summary>What the trips to level in an area gave and took.</summary>
/// <param name="Area">The area.</param>
/// <param name="Level">Their level then.</param>
/// <param name="Experience">The experience of all the trips.</param>
/// <param name="Time">The time they took, the way back included.</param>
/// <param name="Trips">How many.</param>
/// <param name="Last">When the last one ended.</param>
public sealed record AreaYield(AreaId Area, int Level, double Experience, TimeSpan Time, int Trips, DateTime Last);

/// <summary><see cref="IAreaYieldStore"/> in <c>levelling-yields-&lt;character&gt;[-&lt;difficulty&gt;].txt</c>, "area level experience seconds trips last" lines.</summary>
public sealed class AreaYieldFileStore(DataFolder folder) : IAreaYieldStore
{
    private string FilePath(string character, Difficulty difficulty) =>
        folder.PathOf(StoreKey.ForCharacterDifficulty("levelling-yields", character, difficulty), ".txt");

    /// <inheritdoc/>
    public IReadOnlyList<AreaYield> Load(string character, Difficulty difficulty)
    {
        try
        {
            return [.. DataFolder.ReadAllLines(FilePath(character, difficulty)).Select(Parse).OfType<AreaYield>()];
        }
        catch (IOException)
        {
            return [];
        }
    }

    /// <inheritdoc/>
    public void Save(string character, Difficulty difficulty, IEnumerable<AreaYield> yields)
    {
        ArgumentNullException.ThrowIfNull(yields);
        try
        {
            DataFolder.WriteAllLines(FilePath(character, difficulty), yields.Select(y =>
                string.Create(CultureInfo.InvariantCulture, $"{y.Area} {y.Level} {y.Experience:F0} {y.Time.TotalSeconds:F0} {y.Trips} {y.Last:yyyy-MM-ddTHH:mm:ss}")));
        }
        catch (IOException)
        {
            // only a memory across restarts
        }
    }

    private static AreaYield? Parse(string line) =>
        line.Split(' ') is { Length: 6 } p && Enum.TryParse<AreaId>(p[0], out var area)
        && int.TryParse(p[1], CultureInfo.InvariantCulture, out var level) && double.TryParse(p[2], CultureInfo.InvariantCulture, out var experience)
        && double.TryParse(p[3], CultureInfo.InvariantCulture, out var seconds) && int.TryParse(p[4], CultureInfo.InvariantCulture, out var trips)
        && DateTime.TryParse(p[5], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var last)
            ? new AreaYield(area, level, experience, TimeSpan.FromSeconds(seconds), trips, last) : null;
}
