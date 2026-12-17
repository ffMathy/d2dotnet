using System.Collections.Concurrent;
using D2Dotnet.Data;

namespace D2Dotnet.Automation.Quests;

/// <summary>
/// The quest log's own lines of a quest, as the game words them (quests.json: "qstsa2q6" is The Seven Tombs, "qstsa2q62"
/// its line "Kill Duriel."), so the panel says what the quest asks with the game's words.
/// </summary>
internal sealed class QuestLogLines(Localization strings)
{
    private readonly ConcurrentDictionary<QuestId, string?> _keys = new();

    /// <summary>
    /// Line <paramref name="line"/> (from 1) of <paramref name="quest"/>'s entry in the quest log, or null where the game has
    /// none. The quest's key is found by its name: the game numbers an act's quests in its own order (Terror's End is the
    /// second of Act 4, Hell's Forge the third).
    /// </summary>
    public string? Line(QuestId quest, int line) =>
        Key(quest) is { } key && strings[key + line] is { Length: > 0 } text ? text : null;

    private string? Key(QuestId quest) => _keys.GetOrAdd(quest, q =>
    {
        var name = q.ToString();
        if (name.Length < 4 || !name.StartsWith("Act", StringComparison.Ordinal) || !char.IsAsciiDigit(name[3]))
            return null;
        var title = QuestTitles.Of(q);
        return Enumerable.Range(1, 6).Select(n => $"qstsa{name[3]}q{n}").FirstOrDefault(k => strings[k] == title);
    });
}
