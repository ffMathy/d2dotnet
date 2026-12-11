using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Session;
using D2Dotnet.Extensions.DependencyInjection;

// Stage 40 of docs/architecture.md: the profile she plays with, and the game scope. The class is known only in a game:
// after each entry (the first one in Program.cs, then each new game through the GameScopeOnEntry handler) the scope of
// the game is opened through the GameScopeFactory, the old one disposed, and its CharacterContext holds her class and
// profile. The roles the bot builds (the attack's table, the gear's weights) ask the profile provider by her class, the
// same profile; the build's points are spent by the scope's.
internal sealed partial class Bot
{
    private GameScope? _gameScope;

    /// <summary>The profile of each class (the built-in ones without a container).</summary>
    public ICharacterProfileProvider ProfileProvider => profiles ?? CharacterProfileProvider.Default;

    /// <summary>The scope of the game she is in, or null before one is opened (or without a container).</summary>
    public GameScope? GameScope => _gameScope;

    /// <summary>The profile she plays with: the game scope's, else her class's.</summary>
    public CharacterProfile Profile => _gameScope?.Profile ?? ProfileProvider.For(Player());

    /// <summary>
    /// Opens the scope of the game she is in (the old one disposed) and logs who she plays as. Nothing without a
    /// container, or out of a game.
    /// </summary>
    public void OpenGameScope()
    {
        if (gameScopes is null)
            return;
        var old = _gameScope;
        _gameScope = gameScopes.Create(reader);
        old?.Dispose();
        if (_gameScope?.Character is { } character)
            // (Stage 44: a build not yet proven live says so; stage 50: "an Abyss Warlock", the article as the name asks.)
            Log($"Playing {character.Name} as {("AEIOU".Contains(character.Profile.Build[0], StringComparison.Ordinal) ? "an" : "a")} {character.Profile.Build}{(character.Profile.Preview ? " (a new build, not yet proven in a live run)" : "")} on {character.Difficulty}.");
    }
}

/// <summary>A new game opens its own scope, before anything else is done in it (order -100).</summary>
internal sealed class GameScopeOnEntry(Bot bot) : IGameLifecycleHandler
{
    public int Order => -100;

    public ValueTask BeforeLeavingAsync(GameLifecycleContext context, CancellationToken cancellationToken = default) => default;

    public ValueTask AfterEnteringAsync(GameLifecycleContext context, CancellationToken cancellationToken = default)
    {
        bot.OpenGameScope();
        return default;
    }
}
