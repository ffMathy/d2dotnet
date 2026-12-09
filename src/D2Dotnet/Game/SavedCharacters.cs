namespace D2Dotnet.Game;

/// <summary>
/// The offline characters, by their save files: an offline character is saved as <c>&lt;name&gt;.d2s</c> in the
/// game's folder under Saved Games; an online one only leaves <c>.keyo</c> and <c>.ctlo</c> files there (its save is
/// on Battle.net's servers). Reliable where the game's online flag in memory is not: the flag d2go reads read 0 while
/// an online character was played.
/// </summary>
public static class SavedCharacters
{
    /// <summary>The game's save folder (<c>%USERPROFILE%\Saved Games\Diablo II Resurrected</c>).</summary>
    public static string Folder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Saved Games", "Diablo II Resurrected");

    /// <summary>True when <paramref name="name"/> is an offline character of this computer (its .d2s is saved here).</summary>
    public static bool IsOffline(string? name) =>
        !string.IsNullOrWhiteSpace(name)
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && File.Exists(Path.Combine(Folder, name + ".d2s"));

    /// <summary>
    /// The offline character played last: the one whose .d2s the game wrote most recently (it saves while a game runs).
    /// Null when there is none.
    /// </summary>
    public static string? LastPlayed()
    {
        if (!Directory.Exists(Folder))
            return null;
        return new DirectoryInfo(Folder).EnumerateFiles("*.d2s")
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Select(f => Path.GetFileNameWithoutExtension(f.Name))
            .FirstOrDefault();
    }
}
