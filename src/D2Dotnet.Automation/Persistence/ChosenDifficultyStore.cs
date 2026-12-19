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

/// <summary>
/// The difficulty last chosen, kept for each character (a new character starts on Normal while another plays Hell). A new
/// interface beside <see cref="IChosenDifficultyStore"/>, which shipped and gains no member.
/// </summary>
public interface ICharacterDifficultyStore
{
    /// <summary>The difficulty last chosen with <paramref name="character"/>; the store's one without a name when none was kept for her.</summary>
    Difficulty Load(string character);

    /// <summary>Keeps <paramref name="difficulty"/> as the one chosen with <paramref name="character"/>.</summary>
    void Save(string character, Difficulty difficulty);
}

/// <summary><see cref="IChosenDifficultyStore"/> in <c>difficulty.txt</c>, the difficulty's name, as the SampleBot's GameSession kept it.</summary>
public sealed class ChosenDifficultyFileStore(DataFolder folder) : IChosenDifficultyStore, ICharacterDifficultyStore
{
    private string FilePath => folder.PathOf("difficulty.txt");

    // (A character's own file, difficulty-<name>.txt; the characters before it have none and keep difficulty.txt's.)
    private string CharacterPath(string character) => folder.PathOf($"difficulty-{character}.txt");

    /// <inheritdoc/>
    public Difficulty Load(string character)
    {
        ArgumentException.ThrowIfNullOrEmpty(character);
        try
        {
            return System.IO.File.Exists(CharacterPath(character))
                   && Enum.TryParse<Difficulty>(System.IO.File.ReadAllText(CharacterPath(character)).Trim(), out var d) ? d : Load();
        }
        catch (IOException)
        {
            return Load();
        }
    }

    /// <inheritdoc/>
    public void Save(string character, Difficulty difficulty)
    {
        ArgumentException.ThrowIfNullOrEmpty(character);
        try
        {
            DataFolder.WriteAllText(CharacterPath(character), difficulty.ToString());
        }
        catch (IOException)
        {
        }
    }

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
