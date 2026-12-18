using D2Dotnet.Automation.Characters;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Characters;

// Stage 44 of the architecture's migration: the tests that hold "every class gives the old answers" hold them for the classes
// still playing Profiles.Generic; a class whose own build came since (the Paladin's Hammerdin, stage 44, and the next
// stages' builds) has its own tests, and its old answers still live in Profiles.Generic, which these tests read for it.

/// <summary>The classes with a built-in build of their own since stage 44, apart from the Fire Sorceress of before.</summary>
internal static class NewBuilds
{
    /// <summary>True when <paramref name="characterClass"/> plays a built-in build that came after the Fire Sorceress.</summary>
    public static bool Has(CharacterClass characterClass) =>
        characterClass != CharacterClass.Sorceress && Profiles.Builtin.ContainsKey(characterClass);

    /// <summary>The profile that gives the old answers for <paramref name="characterClass"/>: its generic one for a class with a new build.</summary>
    public static CharacterProfile OldAnswers(CharacterClass characterClass) =>
        Has(characterClass) ? Profiles.Generic(characterClass) : CharacterProfileProvider.Default.For(characterClass);

    /// <summary>A provider giving the old answers for every class (the new builds replaced by their classes' generic ones).</summary>
    public static CharacterProfileProvider OldProvider { get; } =
        new(Profiles.Builtin.Keys.Where(Has).Select(Profiles.Generic));
}
