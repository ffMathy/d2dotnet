using System.Text.RegularExpressions;

namespace D2Dotnet.Data;

/// <summary>
/// The library's names for the game's things as a player writes them, for everything a person reads: "Durance of Hate
/// Level 2" for DuranceOfHateLevel2, "Tal Rasha's Tomb 3" for TalRashasTomb3, "Dark Lord" for DarkLord.
/// </summary>
public static partial class NameWords
{
    /// <summary><paramref name="text"/> (a name, or a sentence with names in it) with each name in words; the rest of it as it is.</summary>
    public static string Of(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Name().Replace(text, name => Owner().Replace(Small().Replace(Seam().Replace(name.Value, " "), word => word.Value.ToLowerInvariant()), OwnerOf));
    }

    private static string OwnerOf(Match owner) => owner.Value == "Ancients" ? "Ancients'" : $"{owner.Value[..^1]}'s";

    // A word with a seam in it: a capital or a digit after a small letter, a capital after a digit.
    [GeneratedRegex(@"\b\w*(?:[a-z][A-Z0-9]|[0-9][A-Z])\w*\b")]
    private static partial Regex Name();

    [GeneratedRegex(@"(?<=[a-z])(?=[A-Z0-9])|(?<=[0-9])(?=[A-Z])")]
    private static partial Regex Seam();

    // (Not the first word of a name, nor its last: "The Secret Cow Level".)
    [GeneratedRegex(@"(?<= )(?:Of|The|To|And|On|In|By|For)(?= )")]
    private static partial Regex Small();

    // Who owns something in the game's names; the library's have no apostrophe.
    [GeneratedRegex(@"\b(?:Tal Rasha|Lam Esen|Duriel|Nihlathak|Matron|Khalim|Diablo|Baal|Mephisto|Malah|Wirt|Jared|Tyrael|Korlic|Talic|Madawc|Hunter|Ancient)s(?= )")]
    private static partial Regex Owner();
}
