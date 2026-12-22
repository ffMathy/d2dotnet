using System.Text.RegularExpressions;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Overlay;

// Moved verbatim from the SampleBot's Overlay.OverlayForm (Pretty, Words, DropNameNumbers, Short) at stage 68 of
// .claude/rules/design.md. The panel speaks to people (.claude/rules): no coordinates, no unit ids, names spaced out.

/// <summary>The overlay's words: the game's names and the bot's steps said as a player would.</summary>
public static class OverlayText
{
    /// <summary>Names as words: "Act3KhalimsWill" -> "Act 3 Khalim's Will", "FlayerJungle" -> "Flayer Jungle", "Act3" -> "Act 3".</summary>
    public static string Pretty(string text) => NameWords.Of(text);

    /// <summary>
    /// An event's text with the game's names as words, their trailing number dropped: "Killed CouncilMember2" ->
    /// "Killed Council Member", "Picked up GreaterHealingPotion" -> "Picked up Greater Healing Potion".
    /// </summary>
    public static string Words(string text) =>
        Pretty(DropNameNumbers(text));

    /// <summary>
    /// A task of the panel's tree in short: its headline, the words before its first colon ("gold to spare: the shops looked
    /// over for something..." is "gold to spare"); the whole reason stays in the log.
    /// </summary>
    /// <param name="task">The task's reason as reported.</param>
    public static string Task(string task)
    {
        ArgumentNullException.ThrowIfNull(task);
        var colon = task.IndexOf(": ", StringComparison.Ordinal);
        return Words(colon > 0 ? task[..colon] : task);
    }

    /// <summary>
    /// What is true now, when the game says more than the step does: the game loading, them dead, or a menu open at the end
    /// of a walk whose step still names the walk ("walking to Fara (finding the path)" with their shop open: "trading with Fara").
    /// </summary>
    /// <param name="step">The step reported.</param>
    /// <param name="menus">The game's menus now.</param>
    /// <param name="loading">Whether an area is loading (<see cref="LoadWatch"/>; the menus' own flag is also up at a teleport).</param>
    /// <param name="dead">Whether the character lies dead.</param>
    public static string Now(string step, OpenMenus menus, bool loading, bool dead)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (loading)
            return "waiting for the game to load";
        if (dead)
            return "dead: back to town next";
        if (!Regex.IsMatch(step, "^(walking|opening|clicking|going up to|coming at) "))
            return step;
        var who = Regex.Match(step, @"^(?:walking to where|walking to|opening|clicking|going up to|coming at) (\w+?)\d?(?:'s dialog.*| \(.*| from another side| stands|)$") is { Success: true } m
            && Enum.GetNames<MonsterId>().Any(n => Regex.Replace(n, @"\d$", "") == m.Groups[1].Value) ? m.Groups[1].Value : null;
        return menus switch
        {
            { NpcShop: true } => who is null ? "trading" : $"trading with {who}",
            { Cube: true } => "at the Horadric Cube",
            { Stash: true } => "at the stash",
            { Waypoint: true } => "at the waypoint",
            { Anvil: true } => "at the anvil",
            { NpcInteract: true } => who is null ? "talking" : $"talking to {who}",
            _ => step,
        };
    }

    // A name's trailing number that is the game's, not the player's: "Meshif2" -> "Meshif", "CouncilMember2" ->
    // "CouncilMember". An area's number is the player's (the floor the character is on: "PitLevel1", "TowerCellarLevel4",
    // "TalRashasTomb3"), so an area's name keeps it.
    private static string DropNameNumbers(string text) =>
        Regex.Replace(text, @"\b([A-Za-z]\w*?[a-z])\d\b",
            m => Enum.TryParse<AreaId>(m.Value, out _) ? m.Value : m.Groups[1].Value);

    /// <summary>
    /// What the character does, in a few words: "walking to Point { X = 1, Y = 2 } (picking up) (picking up Gold)" -> "Picking up Gold".
    /// </summary>
    public static string Short(string step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var parts = Regex.Matches(step, @"\(([^()]*)\)").Select(m => m.Groups[1].Value)
            // (Not the click's coordinates, "(686, 449)" inside "(input at (...))", nor the walk's own details.)
            .Where(p => !p.StartsWith("input at") && !p.StartsWith("moving to") && !p.Contains("steps left")
                        && !Regex.IsMatch(p, @"^[\d\s,.-]*$")).ToList();
        var head = Regex.Replace(step, @"\s*\(.*$", "");
        // What the character does and what for together ("Walking to Akara: finding the path"), in a player's words: no
        // coordinates, no unit ids, names spaced out ("RogueEncampment" -> "Rogue Encampment", "Meshif2" -> "Meshif").
        var text = parts.Count > 0 && head.Length > 0 && !parts[^1].StartsWith(head, StringComparison.OrdinalIgnoreCase)
            ? $"{head}: {parts[^1]}"
            : parts.Count > 0 ? parts[^1] : head;
        text = Regex.Replace(text, @"\s*\bat Point \{[^}]*\}", "");
        text = Regex.Replace(text, @"Point \{[^}]*\}", "a spot");
        text = Regex.Replace(text, @"\s\d{4,}\b", "");
        // (The id of the unit the character fights, "fighting DevilkinShaman 284": an offline game numbers its units from 1,
        // so it is short.)
        text = Regex.Replace(text, @"(?<=\bfighting [A-Za-z]\w*)\s\d+\b", "", RegexOptions.IgnoreCase);
        text = DropNameNumbers(text);
        text = Pretty(text);
        return text.Length == 0 ? "" : char.ToUpperInvariant(text[0]) + text[1..];
    }
}
