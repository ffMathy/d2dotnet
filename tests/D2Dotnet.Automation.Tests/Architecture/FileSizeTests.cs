namespace D2Dotnet.Automation.Tests.Architecture;

/// <summary>
/// Goal G2 of the architecture's migration: no file of the automation, the overlay, the tools or the bot is over 800 lines. (Not the
/// core library: its map engine is a line-for-line port, kept as its source is to be compared with it.)
/// </summary>
public sealed class FileSizeTests
{
    private const int Most = 800;

    [Fact]
    public void No_file_of_the_automation_projects_is_over_800_lines()
    {
        var src = Path.Combine(RepoRoot(), "src");
        var over = Directory.EnumerateDirectories(src).Where(p => Path.GetFileName(p) != "D2Dotnet")
            .SelectMany(p => Directory.EnumerateFiles(p, "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(f => (File: Path.GetRelativePath(src, f), Lines: File.ReadLines(f).Count()))
            .Where(f => f.Lines > Most).Select(f => $"{f.File}: {f.Lines} lines").ToList();
        Assert.True(over.Count == 0, "Split each by what it does:\n" + string.Join("\n", over));
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "D2Dotnet.slnx")))
                return dir.FullName;
        }

        throw new InvalidOperationException($"D2Dotnet.slnx not found above {AppContext.BaseDirectory}");
    }
}
