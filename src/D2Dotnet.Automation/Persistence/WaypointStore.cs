namespace D2Dotnet.Automation.Persistence;

/// <summary>
/// The waypoints a character was seen to have (activated or used), per difficulty: memory's list of them can miss
/// some, and a town's is recorded on every visit, which says the character has been in its act.
/// </summary>
/// <remarks>
/// Default <see cref="WaypointFileStore"/>, a text file per character and difficulty in the
/// <see cref="DataFolder"/>. Register one of your own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="IWaypointStore"/></example>
public interface IWaypointStore
{
    /// <summary>The waypoints kept for <paramref name="character"/> on <paramref name="difficulty"/>; none when there is no file or it cannot be read.</summary>
    IReadOnlyList<AreaId> Load(string character, Difficulty difficulty);

    /// <summary>Keeps <paramref name="areas"/> as the waypoints of <paramref name="character"/> on <paramref name="difficulty"/> (an error writing is ignored).</summary>
    void Save(string character, Difficulty difficulty, IEnumerable<AreaId> areas);
}

/// <summary>
/// <see cref="IWaypointStore"/> in <c>waypoints-&lt;character&gt;[-&lt;difficulty&gt;].txt</c>, one area name a line,
/// as the SampleBot's Bot.Waypoints kept it (lines that are not an area are skipped).
/// </summary>
public sealed class WaypointFileStore(DataFolder folder) : IWaypointStore
{
    private string FileOf(string character, Difficulty difficulty) =>
        folder.PathOf(StoreKey.ForCharacterDifficulty("waypoints", character, difficulty), ".txt");

    /// <inheritdoc/>
    public IReadOnlyList<AreaId> Load(string character, Difficulty difficulty)
    {
        var areas = new List<AreaId>();
        try
        {
            foreach (var line in DataFolder.ReadAllLines(FileOf(character, difficulty)))
            {
                if (Enum.TryParse<AreaId>(line, out var area))
                    areas.Add(area);
            }
        }
        catch (IOException)
        {
        }

        return areas;
    }

    /// <inheritdoc/>
    public void Save(string character, Difficulty difficulty, IEnumerable<AreaId> areas)
    {
        try
        {
            DataFolder.WriteAllLines(FileOf(character, difficulty), areas.Select(a => a.ToString()));
        }
        catch (IOException)
        {
        }
    }
}
