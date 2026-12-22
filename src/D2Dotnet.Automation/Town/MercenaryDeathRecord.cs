using System.Globalization;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Town;

/// <summary>
/// Whether the mercenary was dead when last seen to in town, per character and difficulty
/// (<c>mercenary-dead-&lt;character&gt;[-&lt;difficulty&gt;].txt</c>): a bot started anew with them dead stood 5 s looking for
/// them before the character went to have them brought back. A file that cannot be read or written costs that look, no more.
/// </summary>
/// <param name="folder">The folder of the file; null to remember nothing.</param>
public sealed class MercenaryDeathRecord(DataFolder? folder = null)
{
    /// <summary>Whether they were dead; null when it is not known.</summary>
    public bool? WasDead(string character, Difficulty difficulty)
    {
        try
        {
            return folder is not null && DataFolder.ReadAllLines(PathOf(folder, character, difficulty)) is [var line, ..] && bool.TryParse(line, out var dead) ? dead : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Keeps whether they are dead.</summary>
    public void Keep(string character, Difficulty difficulty, bool dead)
    {
        try
        {
            if (folder is not null && WasDead(character, difficulty) != dead)
                DataFolder.WriteAllText(PathOf(folder, character, difficulty), dead.ToString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// When they were last brought back and when they died after it (<c>mercenary-life-…</c>); null when not known. A life of a
    /// few minutes is no bargain at what the next one costs (<see cref="MercenaryService.WorthBringingBack"/>).
    /// </summary>
    public (DateTime Back, DateTime? Died)? LastLife(string character, Difficulty difficulty)
    {
        try
        {
            if (folder is null || DataFolder.ReadAllLines(LifeOf(folder, character, difficulty)) is not [var back, .. var rest] || Time(back) is not { } from)
                return null;
            return (from, rest is [var died, ..] ? Time(died) : null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        static DateTime? Time(string line) => DateTime.TryParse(line, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) ? at : null;
    }

    /// <summary>They were brought back at <paramref name="at"/>.</summary>
    public void BroughtBack(string character, Difficulty difficulty, DateTime at) => KeepLife(character, difficulty, [at.ToString("O", CultureInfo.InvariantCulture)]);

    /// <summary>They died at <paramref name="at"/>: kept once for each time they were brought back.</summary>
    public void Died(string character, Difficulty difficulty, DateTime at)
    {
        if (LastLife(character, difficulty) is { Died: null } life && at > life.Back)
            KeepLife(character, difficulty, [life.Back.ToString("O", CultureInfo.InvariantCulture), at.ToString("O", CultureInfo.InvariantCulture)]);
    }

    private void KeepLife(string character, Difficulty difficulty, string[] lines)
    {
        try
        {
            if (folder is not null)
                DataFolder.WriteAllLines(LifeOf(folder, character, difficulty), lines);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string LifeOf(DataFolder folder, string character, Difficulty difficulty) =>
        folder.PathOf(StoreKey.ForCharacterDifficulty("mercenary-life", character, difficulty), ".txt");

    private static string PathOf(DataFolder folder, string character, Difficulty difficulty) =>
        folder.PathOf(StoreKey.ForCharacterDifficulty("mercenary-dead", character, difficulty), ".txt");
}
