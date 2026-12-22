namespace D2Dotnet.Automation.Persistence;

/// <summary>
/// How often each quest's tries ended with the character driven out or dead, and the level it was first so tried at, per
/// character and difficulty. Kept across restarts: the count starts over at each, so a quest the character is not strong enough for
/// was tried on and on at the same level, never levelled for (The Fallen Angel in Nightmare, two nights of it at 58).
/// </summary>
/// <remarks>
/// Default <see cref="HardTriesFileStore"/>, text files in the <see cref="DataFolder"/>. Register one of your own before
/// <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="IHardTriesStore"/></example>
public interface IHardTriesStore
{
    /// <summary>The tries kept for <paramref name="character"/> on <paramref name="difficulty"/>; none when there is no file or it cannot be read.</summary>
    IReadOnlyList<HardTries> Load(string character, Difficulty difficulty);

    /// <summary>Keeps <paramref name="tries"/> (an error writing is ignored: only a memory across restarts).</summary>
    void Save(string character, Difficulty difficulty, IEnumerable<HardTries> tries);
}

/// <summary>A quest's tries that ended in flight or death.</summary>
/// <param name="Quest">The quest's id (or the activity's log name, which has no spaces kept).</param>
/// <param name="Tries">How many.</param>
/// <param name="Level">Their level at the first.</param>
public sealed record HardTries(string Quest, int Tries, int Level);

/// <summary>
/// <see cref="IHardTriesStore"/> in <c>hard-tries-&lt;character&gt;[-&lt;difficulty&gt;].txt</c>, "tries level quest" lines
/// under a "build" line: tries kept by another build of the library are not loaded.
/// </summary>
/// <remarks>
/// A try that ended in flight or death says how the character fought then. Once the fighting has changed it says nothing of now,
/// and the character would level for a fight the character may win as the character is: 29 tries at Mephisto, a fix of the fight at their moat
/// swapped in, and the character went on levelling to 89 at once without a try (18 December 2026). The build is the
/// library's module version id, which a deterministic build changes only when its code does.
/// </remarks>
public sealed class HardTriesFileStore(DataFolder folder) : IHardTriesStore
{
    private static readonly string Build = typeof(HardTriesFileStore).Assembly.ManifestModule.ModuleVersionId.ToString("N");

    private string FilePath(string character, Difficulty difficulty) =>
        folder.PathOf(StoreKey.ForCharacterDifficulty("hard-tries", character, difficulty), ".txt");

    /// <inheritdoc/>
    public IReadOnlyList<HardTries> Load(string character, Difficulty difficulty)
    {
        try
        {
            var lines = DataFolder.ReadAllLines(FilePath(character, difficulty));
            // (Kept by another build, or before builds were written: its fighting is not theirs now.)
            if (!lines.Contains($"build {Build}"))
                return [];
            return lines.Select(l => l.Split(' ', 3))
                .Where(p => p.Length == 3 && int.TryParse(p[0], out _) && int.TryParse(p[1], out _))
                .Select(p => new HardTries(p[2], int.Parse(p[0]), int.Parse(p[1]))).ToList();
        }
        catch (IOException)
        {
            return [];
        }
    }

    /// <inheritdoc/>
    public void Save(string character, Difficulty difficulty, IEnumerable<HardTries> tries)
    {
        ArgumentNullException.ThrowIfNull(tries);
        try
        {
            DataFolder.WriteAllLines(FilePath(character, difficulty), [$"build {Build}", .. tries.Select(t => $"{t.Tries} {t.Level} {t.Quest}")]);
        }
        catch (IOException)
        {
            // only a memory across restarts
        }
    }
}
