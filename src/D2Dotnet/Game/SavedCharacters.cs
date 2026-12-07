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
}
