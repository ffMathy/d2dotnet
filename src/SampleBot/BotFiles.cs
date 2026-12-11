/// <summary>
/// Where the bot keeps what it learns and saves on this machine (the known sockets, waypoints, Cairn Stones, the respec
/// used, trade heights, click points, the corpse marker, offsets, screenshots, recordings):
/// <c>%LOCALAPPDATA%\D2Dotnet</c>, or the folder <c>D2DOTNET_DATA</c> names. The variable is read once, when the bot
/// starts; the bot never sets it. The tests set it to a folder of their own, so they neither read what the live bot
/// learned nor write into its files.
/// </summary>
internal static class BotFiles
{
    /// <summary>The folder of the bot's files.</summary>
    public static string Folder { get; } =
        Environment.GetEnvironmentVariable("D2DOTNET_DATA") is { Length: > 0 } folder
            ? folder
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "D2Dotnet");
}
