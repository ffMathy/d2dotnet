namespace D2Dotnet.Automation.Tests.Architecture;

/// <summary>
/// Every picture the overlay shows (skill icons, items, the panels' frames, the pointer) is read from the game's own files
/// while it runs (<c>SkillArt</c>, <c>ItemArt</c>, <c>InterfaceArt</c>), never shipped with the code. The user, 17 December
/// 2026: "make sure any UI asset that's graphical comes from the game itself, and is dynamically extracted".
/// </summary>
public sealed class GameArtTests
{
    private static readonly string[] Pictures = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".ico", ".svg", ".dds", ".tga", ".webp", ".resx"];

    [Fact]
    public void No_picture_ships_with_the_code()
    {
        var src = Path.Combine(RepoRoot(), "src");
        var shipped = Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => Pictures.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .Select(f => Path.GetRelativePath(src, f)).ToList();
        Assert.True(shipped.Count == 0, "Read it from the game's files instead:\n" + string.Join("\n", shipped));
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
