using D2Dotnet.Automation.Persistence;

/// <summary>
/// Where the bot keeps what it learns and saves on this machine (the known sockets, waypoints, Cairn Stones, the respec
/// used, trade heights, click points, the corpse marker, offsets, screenshots, recordings):
/// <c>%LOCALAPPDATA%\D2Dotnet</c>, or the folder <c>D2DOTNET_DATA</c> names. The variable is read once, when the bot
/// starts; the bot never sets it. The tests set it to a folder of their own, so they neither read what the live bot
/// learned nor write into its files. What it learns is read and written through the stores of <see cref="BotStores"/>
/// (D2Dotnet.Automation.Persistence, stage 13), at the same paths and in the same formats.
/// </summary>
internal static class BotFiles
{
    /// <summary>The folder of the bot's files.</summary>
    public static string Folder { get; } = DataFolder.DefaultPath();
}
