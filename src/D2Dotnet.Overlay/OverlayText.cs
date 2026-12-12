using System.Text.RegularExpressions;

namespace D2Dotnet.Overlay;

// Moved verbatim from the SampleBot's Overlay.OverlayForm (Pretty, Words, DropNameNumbers, Short) at stage 68 of
// docs/architecture.md. The panel speaks to people (CLAUDE.md): no coordinates, no unit ids, names spaced out.

/// <summary>The overlay's words: the game's names and the bot's steps said as a player would.</summary>
public static class OverlayText
{
    /// <summary>Names as words: "Act3KhalimsWill" -> "Act 3 Khalims Will", "FlayerJungle" -> "Flayer Jungle", "Act3" -> "Act 3".</summary>
    public static string Pretty(string text) =>
        Regex.Replace(text, @"(?<=[a-z])(?=[A-Z0-9])|(?<=[0-9])(?=[A-Z])", " ");

    /// <summary>
    /// An event's text with the game's names as words, their trailing number dropped: "Killed CouncilMember2" ->
    /// "Killed Council Member", "Picked up GreaterHealingPotion" -> "Picked up Greater Healing Potion".
    /// </summary>
    public static string Words(string text) =>
        Pretty(DropNameNumbers(text));

    // A name's trailing number that is the game's, not the player's: "Meshif2" -> "Meshif", "CouncilMember2" ->
    // "CouncilMember". An area's number is the player's (the floor she is on: "PitLevel1", "TowerCellarLevel4",
    // "TalRashasTomb3"), so an area's name keeps it.
    private static string DropNameNumbers(string text) =>
        Regex.Replace(text, @"\b([A-Za-z]\w*?[a-z])\d\b",
            m => Enum.TryParse<AreaId>(m.Value, out _) ? m.Value : m.Groups[1].Value);

    /// <summary>
    /// What she does, in a few words: "walking to Point { X = 1, Y = 2 } (picking up) (picking up Gold)" -> "Picking up Gold".
    /// </summary>
    public static string Short(string step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var parts = Regex.Matches(step, @"\(([^()]*)\)").Select(m => m.Groups[1].Value)
            // (Not the click's coordinates, "(686, 449)" inside "(input at (...))", nor the walk's own details.)
            .Where(p => !p.StartsWith("input at") && !p.StartsWith("moving to") && !p.Contains("steps left")
                        && !Regex.IsMatch(p, @"^[\d\s,.-]*$")).ToList();
        var head = Regex.Replace(step, @"\s*\(.*$", "");
        // What she does and what for together ("Walking to Akara: finding the path"), in a player's words: no
        // coordinates, no unit ids, names spaced out ("RogueEncampment" -> "Rogue Encampment", "Meshif2" -> "Meshif").
        var text = parts.Count > 0 && head.Length > 0 && !parts[^1].StartsWith(head, StringComparison.OrdinalIgnoreCase)
            ? $"{head}: {parts[^1]}"
            : parts.Count > 0 ? parts[^1] : head;
        text = Regex.Replace(text, @"\s*\bat Point \{[^}]*\}", "");
        text = Regex.Replace(text, @"Point \{[^}]*\}", "a spot");
        text = Regex.Replace(text, @"\s\d{4,}\b", "");
        // (The id of the unit she fights, "fighting DevilkinShaman 284": an offline game numbers its units from 1,
        // so it is short.)
        text = Regex.Replace(text, @"(?<=\bfighting [A-Za-z]\w*)\s\d+\b", "", RegexOptions.IgnoreCase);
        text = DropNameNumbers(text);
        text = Pretty(text);
        return text.Length == 0 ? "" : char.ToUpperInvariant(text[0]) + text[1..];
    }
}
