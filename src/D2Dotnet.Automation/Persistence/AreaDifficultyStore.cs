namespace D2Dotnet.Automation.Persistence;

/// <summary>
/// The areas the character was driven out of while levelling, with the level the character had (left out until the character gains one). Kept across
/// restarts: a restart of the bot sent them back through Act 4's four areas, an hour of flights, before the levelling
/// went to Act 3 again.
/// </summary>
/// <remarks>
/// Default <see cref="AreaDifficultyFileStore"/>, a text file in the <see cref="DataFolder"/>. Register one of your
/// own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="IAreaDifficultyStore"/></example>
public interface IAreaDifficultyStore
{
    /// <summary>The areas kept, with the level of each; none when there is no file or it cannot be read.</summary>
    IReadOnlyCollection<(AreaId Area, int Level)> Load();

    /// <summary>Keeps <paramref name="tooHard"/> (an error writing is ignored: only a memory across restarts).</summary>
    void Save(IEnumerable<(AreaId Area, int Level)> tooHard);
}

/// <summary>
/// <see cref="IAreaDifficultyStore"/> in <c>too-hard-to-level.txt</c>, "area level" lines (lines that do not parse are
/// skipped), as the SampleBot's QuestRunner kept it.
/// </summary>
public sealed class AreaDifficultyFileStore(DataFolder folder) : IAreaDifficultyStore
{
    private string FilePath => folder.PathOf("too-hard-to-level.txt");

    /// <inheritdoc/>
    public IReadOnlyCollection<(AreaId Area, int Level)> Load()
    {
        try
        {
            return DataFolder.ReadAllLines(FilePath).Select(l => l.Split(' '))
                .Where(p => p.Length == 2 && Enum.TryParse<AreaId>(p[0], out _) && int.TryParse(p[1], out _))
                .Select(p => (Enum.Parse<AreaId>(p[0]), int.Parse(p[1]))).ToHashSet();
        }
        catch (IOException)
        {
            return [];
        }
    }

    /// <inheritdoc/>
    public void Save(IEnumerable<(AreaId Area, int Level)> tooHard)
    {
        try
        {
            DataFolder.WriteAllLines(FilePath, tooHard.Select(t => $"{t.Area} {t.Level}"));
        }
        catch (IOException)
        {
            // only a memory across restarts
        }
    }
}
