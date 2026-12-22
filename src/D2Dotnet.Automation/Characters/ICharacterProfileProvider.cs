using System.Collections.Frozen;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Characters;

// Stage 40 of the architecture's migration (.claude/rules/roles-and-registration.md): the one place a class's profile is chosen. The roles that read the
// class (the attack's table, the build, the gear's weights) ask it instead of a table of their own.

/// <summary>The profile of the character being played. Resolved once per game scope, after the class is read.</summary>
/// <remarks>
/// Default <see cref="CharacterProfileProvider"/>, over the profiles registered (<c>AddCharacterProfiles</c> and
/// <c>AddCharacterProfile</c>); a class without one is played by <see cref="Profiles"/>' generic profile. To change
/// a build, register a profile rather than a provider.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/CombatRoles.cs" region="ICharacterProfileProvider"/></example>
public interface ICharacterProfileProvider
{
    /// <summary>
    /// The profile registered for the player's class, else the class's generic one, as the character plays it now (its phase by their
    /// skills: <see cref="CharacterProfile.AsPlayed"/>).
    /// </summary>
    CharacterProfile For(MainPlayer player);

    /// <summary>The profile registered for <paramref name="characterClass"/>, else its generic one.</summary>
    CharacterProfile For(CharacterClass characterClass);
}

/// <summary>
/// The profiles registered (the built-in ones, then those given, a later one for a class replacing an earlier one), and
/// <see cref="Profiles.Generic"/> for a class with none (<see cref="Profiles.GenericProfile"/> for a class the library has no name for).
/// </summary>
public sealed class CharacterProfileProvider : ICharacterProfileProvider
{
    private readonly FrozenDictionary<CharacterClass, CharacterProfile> _profiles;
    private readonly FrozenDictionary<CharacterClass, CharacterProfile> _generic;

    /// <summary>The built-in profiles, replaced class by class by <paramref name="profiles"/>.</summary>
    /// <param name="profiles">Profiles to use instead of the built-in ones of their classes (the last one of a class wins).</param>
    public CharacterProfileProvider(IEnumerable<CharacterProfile>? profiles = null)
    {
        var all = new Dictionary<CharacterClass, CharacterProfile>(Profiles.Builtin);
        foreach (var profile in profiles ?? [])
            all[profile.Class] = profile;
        _profiles = all.ToFrozenDictionary();
        _generic = Enum.GetValues<CharacterClass>().ToFrozenDictionary(c => c, Profiles.Generic);
    }

    /// <summary>The built-in profiles alone.</summary>
    public static CharacterProfileProvider Default { get; } = new();

    /// <inheritdoc/>
    public CharacterProfile For(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        // (Stage 44: the phase the character plays, the Hammerdin's hammers once the character has them.)
        return For(player.Class).AsPlayed(player);
    }

    /// <inheritdoc/>
    public CharacterProfile For(CharacterClass characterClass) =>
        _profiles.TryGetValue(characterClass, out var profile) ? profile
        : _generic.TryGetValue(characterClass, out var generic) ? generic
        // (Stage 43: a class value the library has no name for, one a future patch adds, plays the GenericProfile.)
        : Profiles.GenericProfile(characterClass);
}
