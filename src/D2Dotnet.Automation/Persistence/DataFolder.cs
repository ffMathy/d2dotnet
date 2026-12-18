namespace D2Dotnet.Automation.Persistence;

/// <summary>
/// The folder the bot keeps what it learns in: <c>%LOCALAPPDATA%\D2Dotnet</c>, or the folder <c>D2DOTNET_DATA</c>
/// names (the tests point it at a copy of their own). The file stores of this namespace read and write their files in
/// it, each at the path and in the format the SampleBot's own file had before stage 13 of the architecture's migration, so no
/// learned data is lost.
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

    /// <summary>The path of <paramref name="fileName"/> in the folder (a relative path, such as <c>offsets\X.txt</c>).</summary>
    public string PathOf(string fileName) => System.IO.Path.Combine(Path, fileName);

    /// <summary>The path of the file of <paramref name="key"/>, with <paramref name="extension"/> (such as <c>.txt</c>).</summary>
    public string PathOf(StoreKey key, string extension) => PathOf(key.FileStem + extension);

    // The writes of the stores: the file's folder made first.
    internal static void WriteAllText(string file, string text)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    internal static void WriteAllLines(string file, IEnumerable<string> lines)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        File.WriteAllLines(file, lines);
    }

    // The lines of a file, none when it is not there.
    internal static string[] ReadAllLines(string file) => File.Exists(file) ? File.ReadAllLines(file) : [];
}
