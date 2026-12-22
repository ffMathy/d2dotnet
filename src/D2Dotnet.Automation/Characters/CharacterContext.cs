using D2Dotnet.Game;

namespace D2Dotnet.Automation.Characters;

// Stage 40 of the architecture's migration (.claude/rules/flow-and-interrupts.md): the class is known only in a game, so what reads the profile lives in
// a scope opened per game; this is the scope's character, set once when the scope is opened (GameScopeFactory).

/// <summary>The character of one game: who the character is, on which difficulty, and the profile the character plays with.</summary>
public sealed class CharacterContext
{
    private Character? _character;

    private sealed record Character(string Name, CharacterClass Class, Difficulty Difficulty, uint Seed, CharacterProfile Profile);

    /// <summary>True once the game's character is set.</summary>
    public bool IsSet => _character is not null;

    /// <summary>Their name.</summary>
    public string Name => Get().Name;

    /// <summary>Their class.</summary>
    public CharacterClass Class => Get().Class;

    /// <summary>The difficulty of the game.</summary>
    public Difficulty Difficulty => Get().Difficulty;

    /// <summary>The game's map seed.</summary>
    public uint Seed => Get().Seed;

    /// <summary>The profile the character plays with.</summary>
    public CharacterProfile Profile => Get().Profile;

    /// <summary>Sets the game's character; once per scope.</summary>
    /// <exception cref="InvalidOperationException">The character is set already.</exception>
    public void Set(string name, CharacterClass characterClass, Difficulty difficulty, uint seed, CharacterProfile profile)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(profile);
        if (_character is not null)
            throw new InvalidOperationException($"The game's character is set already ({_character.Name}); a new game opens a new scope.");
        _character = new Character(name, characterClass, difficulty, seed, profile);
    }

    private Character Get() =>
        _character ?? throw new InvalidOperationException("The game's character is read before the game scope set it (GameScopeFactory.Create).");
}
