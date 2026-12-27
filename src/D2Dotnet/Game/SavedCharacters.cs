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
    // (Stage 69 of the architecture's migration: read only, no mutable static; another folder is given to the overloads that take one.)
    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Saved Games", "Diablo II Resurrected");

    /// <summary>True when <paramref name="name"/> is an offline character of this computer (its .d2s is saved here).</summary>
    public static bool IsOffline(string? name) => IsOffline(name, Folder);

    /// <summary>True when <paramref name="name"/> is an offline character saved in <paramref name="folder"/>.</summary>
    public static bool IsOffline(string? name, string folder) =>
        !string.IsNullOrWhiteSpace(name)
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && File.Exists(Path.Combine(folder, name + ".d2s"));

    /// <summary>
    /// The offline character played last: the one whose .d2s the game wrote most recently (it saves while a game runs).
    /// Null when there is none.
    /// </summary>
    public static string? LastPlayed() => LastPlayed(Folder);

    /// <summary>The offline character saved in <paramref name="folder"/> played last, or null.</summary>
    public static string? LastPlayed(string folder)
    {
        if (!Directory.Exists(folder))
            return null;
        return new DirectoryInfo(folder).EnumerateFiles("*.d2s")
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Select(f => Path.GetFileNameWithoutExtension(f.Name))
            .FirstOrDefault();
    }

    /// <summary>
    /// The highest difficulty the character may play, by its save's progression byte (in the expansion 5 once Normal is
    /// beaten, 10 once Nightmare is, 15 once Hell is). Normal when unknown.
    /// </summary>
    public static Difficulty HighestDifficulty(string? name) => HighestDifficulty(name, Folder);

    /// <summary>The highest difficulty the character saved in <paramref name="folder"/> may play. Normal when unknown.</summary>
    // (Offset 37 up to version 103; the header of version 104 on starts 16 bytes earlier, without the name. Read at 37 there, every character was taken for one who
    // may play Hell: the byte is 0xFF; compared over the eight saves of 27 December 2026.)
    public static Difficulty HighestDifficulty(string? name, string folder)
    {
        if (!IsOffline(name, folder))
            return Difficulty.Normal;
        try
        {
            using var file = File.Open(Path.Combine(folder, name + ".d2s"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var header = new byte[38];
            if (file.Read(header, 0, header.Length) < header.Length || BitConverter.ToUInt32(header, 0) != 0xAA55AA55)
                return Difficulty.Normal;
            return header[BitConverter.ToUInt32(header, 4) >= 104 ? 21 : 37] switch
            {
                >= 10 => Difficulty.Hell,
                >= 5 => Difficulty.Nightmare,
                _ => Difficulty.Normal,
            };
        }
        catch (IOException)
        {
            return Difficulty.Normal;
        }
    }
}
