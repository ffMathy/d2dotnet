using D2Dotnet.Automation.Characters;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Extensions.DependencyInjection;

// Stage 40 of the architecture's migration (.claude/rules/flow-and-interrupts.md): the class is known only once the character is in a game, so everything that
// reads the profile is resolved from one scope per game, opened here after their class is read. Microsoft's scopes are
// flat: one game, one scope, disposed with the game.

/// <summary>Opens the scope of one game and sets its <see cref="CharacterContext"/>.</summary>
public sealed class GameScopeFactory
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ICharacterProfileProvider _profiles;

    /// <summary>Game scopes from <paramref name="scopes"/>, the profile chosen by <paramref name="profiles"/>.</summary>
    /// <param name="scopes">The container's scopes.</param>
    /// <param name="profiles">The profile of each class.</param>
    public GameScopeFactory(IServiceScopeFactory scopes, ICharacterProfileProvider profiles)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        ArgumentNullException.ThrowIfNull(profiles);
        (_scopes, _profiles) = (scopes, profiles);
    }

    /// <summary>The scope of the game <paramref name="player"/> is in, on <paramref name="difficulty"/> with <paramref name="seed"/>.</summary>
    public GameScope Create(uint seed, MainPlayer player, Difficulty difficulty)
    {
        ArgumentNullException.ThrowIfNull(player);
        var scope = _scopes.CreateScope();
        try
        {
            var character = scope.ServiceProvider.GetRequiredService<CharacterContext>();
            character.Set(player.Name, player.Class, difficulty, seed, _profiles.For(player));
            return new GameScope(scope, character);
        }
        catch
        {
            scope.Dispose();
            throw;
        }
    }

    /// <summary>The scope of the game the reader's player is in; null when the character is in none.</summary>
    public GameScope? Create(GameReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return reader.ReadMapContext() is { } map && reader.ReadMainPlayer() is { } player
            ? Create(map.Seed, player, map.Difficulty)
            : null;
    }
}

/// <summary>One game's scope: what reads the profile, and the game's state, resolved from <see cref="Services"/>.</summary>
public sealed class GameScope : IDisposable
{
    private readonly IServiceScope _scope;

    internal GameScope(IServiceScope scope, CharacterContext character) => (_scope, Character) = (scope, character);

    /// <summary>The game's services.</summary>
    public IServiceProvider Services => _scope.ServiceProvider;

    /// <summary>The game's character and their profile.</summary>
    public CharacterContext Character { get; }

    /// <summary>The game's profile.</summary>
    public CharacterProfile Profile => Character.Profile;

    /// <inheritdoc/>
    public void Dispose() => _scope.Dispose();
}
