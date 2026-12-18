using D2Dotnet.Automation.Characters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace D2Dotnet.Extensions.DependencyInjection;

// Stage 40 of the architecture's migration (.claude/rules/roles-and-registration.md): the profiles, the game scope's character, and the factory of
// game scopes.

/// <summary>Registers the character profiles and the game scope.</summary>
public static class CharacterProfileServiceCollectionExtensions
{
    /// <summary>
    /// Adds the built-in profiles (<see cref="Profiles"/>), the provider choosing one by the class read in the game, the
    /// scoped <see cref="CharacterContext"/> and <see cref="CharacterProfile"/> of a game, and the
    /// <see cref="GameScopeFactory"/>.
    /// </summary>
    public static IServiceCollection AddCharacterProfiles(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<ICharacterProfileProvider>(sp =>
            new CharacterProfileProvider(sp.GetServices<CharacterProfileRegistration>().Select(r => r.Profile)));
        services.TryAddScoped<CharacterContext>();
        services.TryAddScoped(sp => sp.GetRequiredService<CharacterContext>().Profile);
        services.TryAddSingleton<GameScopeFactory>();
        return services;
    }

    /// <summary>Plays <paramref name="profile"/> for its class instead of the built-in one (the last added for a class wins).</summary>
    public static IServiceCollection AddCharacterProfile(this IServiceCollection services, CharacterProfile profile)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(profile);
        services.AddSingleton(new CharacterProfileRegistration(profile));
        return services.AddCharacterProfiles();
    }
}

/// <summary>A profile registered to replace the built-in one of its class.</summary>
/// <param name="Profile">The profile.</param>
public sealed record CharacterProfileRegistration(CharacterProfile Profile);
