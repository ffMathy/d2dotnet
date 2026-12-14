using System.Runtime.CompilerServices;
using D2Dotnet.Files;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// The golden files: what a decision of the SampleBot answered over the recorded moments, one line per question, kept
/// in <c>Golden/*.txt</c>. A test fails when the answers now differ; <c>D2DOTNET_UPDATE_GOLDEN=1</c> writes them anew
/// (only when a decision is changed on purpose: a <c>behaviour:</c> commit, its new answers reviewed in the diff).
/// </summary>
internal static class GoldenFile
{
    /// <summary>The Golden folder of the source tree.</summary>
    public static string Folder { get; } = SourceFolder();

    private static string SourceFolder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    /// <summary>True when the golden files are to be written rather than checked.</summary>
    public static bool Updating => Environment.GetEnvironmentVariable("D2DOTNET_UPDATE_GOLDEN") == "1";

    /// <summary>Checks <paramref name="actual"/> against the golden file <paramref name="name"/> (or writes it, see <see cref="Updating"/>).</summary>
    public static void Verify(string name, IEnumerable<string> actual)
    {
        var lines = actual.ToList();
        var path = Path.Combine(Folder, name + ".txt");
        if (Updating)
        {
            File.WriteAllText(path, string.Concat(lines.Select(l => l + '\n'))); // (LF, as the repository keeps text)
            return;
        }

        Assert.True(File.Exists(path), $"No golden file {path}: run the test with D2DOTNET_UPDATE_GOLDEN=1 to write it.");
        var expected = File.ReadAllLines(path);
        for (var i = 0; i < Math.Min(expected.Length, lines.Count); i++)
        {
            if (expected[i] != lines[i])
                Assert.Fail($"{name}, line {i + 1} differs from the golden file.\nGolden: {expected[i]}\nNow:    {lines[i]}");
        }

        Assert.True(expected.Length == lines.Count, $"{name}: {lines.Count} lines now, {expected.Length} in the golden file.");
    }
}

/// <summary>
/// The installed game the golden tests take the game's data from, as the bot does (its tables are Blizzard's: never
/// committed). Where it is not installed (CI), the golden tests are skipped (<see cref="GoldenFactAttribute"/>), so a
/// run shows that they did not check anything.
/// </summary>
internal static class GoldenGame
{
    /// <summary>Where the game is looked for: <c>D2DOTNET_GAME</c>, else the default install folder.</summary>
    public static string InstallPath { get; } =
        Environment.GetEnvironmentVariable("D2DOTNET_GAME") is { Length: > 0 } path ? path : @"C:\Program Files (x86)\Diablo II Resurrected";

    private static readonly Lazy<GameInstall?> _install = new(() => Directory.Exists(InstallPath) ? GameInstall.Open(InstallPath) : null);

    /// <summary>The installed game, or null when it is not installed here.</summary>
    public static GameInstall? Install => _install.Value;

    /// <summary>True when the game is installed where it is looked for (without opening it).</summary>
    public static bool IsInstalled => Directory.Exists(InstallPath);
}

/// <summary>
/// A golden test: skipped, with the reason, where the game is not installed (<see cref="GoldenGame"/>), rather than
/// passed with nothing checked.
/// </summary>
public sealed class GoldenFactAttribute : FactAttribute
{
    public GoldenFactAttribute()
    {
        if (!GoldenGame.IsInstalled)
            Skip = $"The game is not installed at {GoldenGame.InstallPath}: the golden tests need its data (D2DOTNET_GAME names another folder).";
    }
}

/// <summary>A golden theory: skipped, with the reason, where the game is not installed, as <see cref="GoldenFactAttribute"/>.</summary>
public sealed class GoldenTheoryAttribute : TheoryAttribute
{
    public GoldenTheoryAttribute()
    {
        if (!GoldenGame.IsInstalled)
            Skip = $"The game is not installed at {GoldenGame.InstallPath}: the golden tests need its data (D2DOTNET_GAME names another folder).";
    }
}
