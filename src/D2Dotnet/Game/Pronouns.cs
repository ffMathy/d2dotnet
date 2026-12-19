using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace D2Dotnet.Game;

/// <summary>
/// The pronouns of a character class: the Amazon, the Sorceress and the Assassin are women, the Barbarian, the Paladin,
/// the Necromancer, the Druid and the Warlock men, as the game draws and voices them.
/// </summary>
/// <remarks>
/// Texts for people (the overlay's panel, the reasons of what the character does) are written with "she" and "her";
/// <see cref="Say"/> puts them in a man's words for a male class.
/// </remarks>
public static partial class Pronouns
{
    /// <summary>True for the classes that are men.</summary>
    /// <param name="class">The character's class.</param>
    public static bool IsMale(CharacterClass @class) =>
        @class is CharacterClass.Barbarian or CharacterClass.Paladin or CharacterClass.Necromancer or CharacterClass.Druid or CharacterClass.Warlock;

    /// <summary>
    /// <paramref name="text"/>, written of a woman ("she", "her", "hers", "herself"), in the words for
    /// <paramref name="class"/>: unchanged for a woman, "he", "his" or "him", "his", "himself" for a man.
    /// </summary>
    /// <param name="text">The text, written with "she" and "her".</param>
    /// <param name="class">The class of the character it is about; null leaves it unchanged.</param>
    public static string Say(string text, CharacterClass? @class)
    {
        if (string.IsNullOrEmpty(text) || @class is not { } known || !IsMale(known))
            return text;
        return Woman().Replace(text, m =>
        {
            var word = m.Groups["word"].Value;
            var man = word.ToLowerInvariant() switch
            {
                "she" => "he",
                "herself" => "himself",
                "hers" => "his",
                "she's" => "he's",
                // "Her" before a noun is "his" ("her life"), and else "him" ("worn by her", "gave her a potion").
                _ => m.Groups["next"].Success && !NotANoun.Contains(m.Groups["next"].Value.ToLowerInvariant()) ? "his" : "him",
            };
            return (char.IsUpper(word[0]) ? char.ToUpperInvariant(man[0]) + man[1..] : man) + m.Groups["rest"].Value;
        });
    }

    // The words after "her" that show it is the object, not the owner of what follows: "gave her a potion", "her to town".
    private static readonly FrozenSet<string> NotANoun = new[]
    {
        "a", "an", "the", "to", "at", "in", "on", "by", "for", "from", "with", "out", "up", "down", "off", "away", "back",
        "and", "or", "but", "as", "than", "into", "onto", "over", "through", "again", "first", "now", "then", "until",
        "while", "when", "so", "too", "near", "about", "around", "behind", "past", "there", "here", "is", "was", "be",
        "more", "less", "most", "least", "no", "any", "some", "one", "two", "three", "if", "before", "after", "along",
    }.ToFrozenSet();

    // "she", "her", "hers", "herself", "she's" as whole words, and the word after "her" (to tell "his" from "him").
    [GeneratedRegex(@"\b(?<word>[Ss]he's|[Ss]he|[Hh]erself|[Hh]ers|[Hh]er)\b(?<rest>(?:\s+(?<next>[A-Za-z']+))?)")]
    private static partial Regex Woman();
}
