using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Session;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Extensions.DependencyInjection;

// Moved verbatim from the SampleBot's Bot.Character.cs at stage 69 of the architecture's migration (step 2), with its comments:
// _gameScope, OpenGameScope with its "Playing X as a Y" line, GameScope, Profile with the provider fallback, and the
// GameScopeOnEntry handler. It lives here because GameScopeFactory does. The reader, the factory, the provider and how
// the character is read are given to it; the line goes through ILogger in the same words.
//
// Stage 40: the profile the character plays with, and the game scope. The class is known only in a game: after each entry (the
// first one in the host, then each new game through the GameScopeOnEntry handler) the scope of the game is opened
// through the GameScopeFactory, the old one disposed, and its CharacterContext holds their class and profile. The roles
// the bot builds (the attack's table, the gear's weights) ask the profile provider by their class, the same profile; the
// build's points are spent by the scope's.

/// <summary>The game the character is in: its scope, and the profile the character plays with.</summary>
public sealed partial class CurrentGame
{
    private readonly GameScopeFactory? _scopes;
    private readonly GameReader _reader;
    private readonly ICharacterProfileProvider _profiles;
    private readonly Func<MainPlayer> _player;
    private readonly ILogger _logger;
    private GameScope? _gameScope;

    /// <summary>The game read by <paramref name="reader"/>, its scopes opened by <paramref name="scopes"/>.</summary>
    /// <param name="scopes">Opens a game's scope; null without a container (and then none is opened).</param>
    /// <param name="reader">Reads the game the character is in.</param>
    /// <param name="profiles">The profile of each class.</param>
    /// <param name="player">Reads them (for their class's profile, before a scope is opened).</param>
    /// <param name="logger">Where who the character plays as is logged.</param>
    public CurrentGame(GameScopeFactory? scopes, GameReader reader, ICharacterProfileProvider profiles, Func<MainPlayer> player,
        ILogger<CurrentGame>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(player);
        (_scopes, _reader, _profiles, _player) = (scopes, reader, profiles, player);
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    /// <summary>The scope of the game the character is in, or null before one is opened (or without a container).</summary>
    public GameScope? GameScope => _gameScope;

    /// <summary>The profile the character plays with: the game scope's, else their class's.</summary>
    public CharacterProfile Profile => _gameScope?.Profile ?? _profiles.For(_player());

    /// <summary>The profile <paramref name="player"/> plays with: the game scope's, else their class's.</summary>
    /// <param name="player">Them, as read by the caller.</param>
    public CharacterProfile ProfileOf(MainPlayer player) => _gameScope?.Profile ?? _profiles.For(player);

    /// <summary>
    /// Opens the scope of the game the character is in (the old one disposed) and logs who the character plays as. Nothing without a
    /// container, or out of a game.
    /// </summary>
    public void OpenGameScope()
    {
        if (_scopes is null)
            return;
        var old = _gameScope;
        _gameScope = _scopes.Create(_reader);
        old?.Dispose();
        if (_gameScope?.Character is { } character)
            // (Stage 44: a build not yet proven live says so; stage 50: "an Abyss Warlock", the article as the name asks.)
            LogPlaying(_logger, character.Name, "AEIOU".Contains(character.Profile.Build[0], StringComparison.Ordinal) ? "an" : "a",
                character.Profile.Build, character.Profile.Preview ? " (a new build, not yet proven in a live run)" : "", character.Difficulty);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Playing {Name} as {Article} {Build}{Preview} on {Difficulty}.")]
    private static partial void LogPlaying(ILogger logger, string name, string article, string build, string preview, Difficulty difficulty);
}

/// <summary>A new game opens its own scope, before anything else is done in it (order -100).</summary>
public sealed class GameScopeOnEntry : IGameLifecycleHandler
{
    private readonly CurrentGame _game;

    /// <summary>Opens <paramref name="game"/>'s scope after each entry.</summary>
    /// <param name="game">The game the character is in.</param>
    public GameScopeOnEntry(CurrentGame game)
    {
        ArgumentNullException.ThrowIfNull(game);
        _game = game;
    }

    /// <inheritdoc/>
    public int Order => -100;

    /// <inheritdoc/>
    public ValueTask BeforeLeavingAsync(GameLifecycleContext context, CancellationToken cancellationToken = default) => default;

    /// <inheritdoc/>
    public ValueTask AfterEnteringAsync(GameLifecycleContext context, CancellationToken cancellationToken = default)
    {
        _game.OpenGameScope();
        return default;
    }
}
