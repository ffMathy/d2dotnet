namespace D2Dotnet.Automation.Persistence;

/// <summary>
/// What a stored value is and whose: a name and a <see cref="StoreScope"/>, with the character and difficulty the
/// scope needs. Its <see cref="FileStem"/> is the file name the bot's files have always had: the name, then the
/// character, then the difficulty unless it is Normal (<c>waypoints-Testing-Nightmare</c>, <c>respec-used</c>).
/// </summary>
public readonly record struct StoreKey
{
    private StoreKey(string name, StoreScope scope, string? character, Difficulty difficulty)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (scope is StoreScope.Character or StoreScope.CharacterDifficulty)
            ArgumentException.ThrowIfNullOrEmpty(character);
        Name = name;
        Scope = scope;
        Character = character;
        Difficulty = difficulty;
    }

    /// <summary>The value's name.</summary>
    public string Name { get; }

    /// <summary>Whose the value is.</summary>
    public StoreScope Scope { get; }

    /// <summary>The character, for <see cref="StoreScope.Character"/> and <see cref="StoreScope.CharacterDifficulty"/>; else null.</summary>
    public string? Character { get; }

    /// <summary>The difficulty, for <see cref="StoreScope.Difficulty"/> and <see cref="StoreScope.CharacterDifficulty"/>; else Normal.</summary>
    public Difficulty Difficulty { get; }

    /// <summary>One value for the whole bot.</summary>
    public static StoreKey ForProcess(string name) => new(name, StoreScope.Process, null, Difficulty.Normal);

    /// <summary>One value per difficulty.</summary>
    public static StoreKey ForDifficulty(string name, Difficulty difficulty) => new(name, StoreScope.Difficulty, null, difficulty);

    /// <summary>One value per character.</summary>
    public static StoreKey ForCharacter(string name, string character) => new(name, StoreScope.Character, character, Difficulty.Normal);

    /// <summary>One value per character and difficulty.</summary>
    public static StoreKey ForCharacterDifficulty(string name, string character, Difficulty difficulty) =>
        new(name, StoreScope.CharacterDifficulty, character, difficulty);

    /// <summary>
    /// The file name without its extension: <c>name</c>, then <c>-character</c> when the scope has one, then
    /// <c>-Difficulty</c> when the scope has one and it is not Normal.
    /// </summary>
    public string FileStem =>
        Name
        + (Character is { } character ? $"-{character}" : "")
        + (Scope is StoreScope.Difficulty or StoreScope.CharacterDifficulty && Difficulty != Difficulty.Normal ? $"-{Difficulty}" : "");

    /// <inheritdoc/>
    public override string ToString() => FileStem;
}
