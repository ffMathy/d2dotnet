namespace D2Dotnet.Automation.Diagnostics;

/// <summary>
/// The folder of the bot's screenshots and recordings: <c>%LOCALAPPDATA%\D2Dotnet</c>, or the folder <c>D2DOTNET_DATA</c>
/// names (the tests point it at one of their own). Nothing the bot plays by is kept in it.
/// </summary>
public sealed class DataFolder
{
    /// <summary>The variable that names another folder than <c>%LOCALAPPDATA%\D2Dotnet</c>.</summary>
    public const string Variable = "D2DOTNET_DATA";

    /// <summary>A folder at <paramref name="path"/> (made when the first file is written).</summary>
    public DataFolder(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        Path = path;
    }

    /// <summary>The folder.</summary>
    public string Path { get; }

    /// <summary>The folder <c>D2DOTNET_DATA</c> names, else <c>%LOCALAPPDATA%\D2Dotnet</c> (read now).</summary>
    public static string DefaultPath() =>
        Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } folder
            ? folder
            : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "D2Dotnet");

    /// <summary>The path of <paramref name="fileName"/> in the folder (a relative path).</summary>
    public string PathOf(string fileName) => System.IO.Path.Combine(Path, fileName);
}
