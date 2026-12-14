namespace D2Dotnet.Automation.Persistence;

/// <summary>
/// The difficulty the bot last chose at the character selection, for a run that starts there. (Not the save's
/// progression byte: the game's version 105 saves hold 255 there.)
/// </summary>
/// <remarks>
/// Default <see cref="ChosenDifficultyFileStore"/>, a text file in the <see cref="DataFolder"/>. Register one of
/// your own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="IChosenDifficultyStore"/></example>
public interface IChosenDifficultyStore
{
    /// <summary>The difficulty last chosen; Normal when none was, or it cannot be read.</summary>
    Difficulty Load();

    /// <summary>Keeps <paramref name="difficulty"/> as the one chosen (an error writing is ignored).</summary>
    void Save(Difficulty difficulty);
}

/// <summary><see cref="IChosenDifficultyStore"/> in <c>difficulty.txt</c>, the difficulty's name, as the SampleBot's GameSession kept it.</summary>
public sealed class ChosenDifficultyFileStore(DataFolder folder) : IChosenDifficultyStore
{
    private string FilePath => folder.PathOf("difficulty.txt");

    /// <inheritdoc/>
    public Difficulty Load()
    {
        try
        {
            return System.IO.File.Exists(FilePath) && Enum.TryParse<Difficulty>(System.IO.File.ReadAllText(FilePath).Trim(), out var d) ? d : Difficulty.Normal;
        }
        catch (IOException)
        {
            return Difficulty.Normal;
        }
    }

    /// <inheritdoc/>
    public void Save(Difficulty difficulty)
    {
        try
        {
            DataFolder.WriteAllText(FilePath, difficulty.ToString());
        }
        catch (IOException)
        {
        }
    }
}
