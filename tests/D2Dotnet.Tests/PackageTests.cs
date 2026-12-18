using System.Xml.Linq;

namespace D2Dotnet.Tests;

/// <summary>The library's package carries the licences of the code it ports (MIT requires the notice with the code).</summary>
public class PackageTests
{
    private static string RepoRoot
    {
        get
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "D2Dotnet.slnx")))
                    return dir.FullName;
            }

            Assert.Fail($"D2Dotnet.slnx not found above {AppContext.BaseDirectory}");
            return "";
        }
    }

    private static string LibraryDirectory => Path.Combine(RepoRoot, "src", "D2Dotnet");

    private static string Relative(string path) => Path.GetRelativePath(LibraryDirectory, path).Replace('\\', '/');

    [Fact]
    public void EveryThirdPartyLicence_AndTheNotices_ArePacked()
    {
        var project = XDocument.Load(Path.Combine(LibraryDirectory, "D2Dotnet.csproj"));
        var packed = project.Descendants("None")
            .Where(e => (string?)e.Attribute("Pack") == "true" && (string?)e.Attribute("PackagePath") == "")
            .Select(e => ((string?)e.Attribute("Include") ?? "").Replace('\\', '/'))
            .ToHashSet(StringComparer.Ordinal);

        var licences = Directory.EnumerateFiles(LibraryDirectory, "LICENSE-*", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(Relative)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["Files/Casc/LICENSE-CascLib", "Maps/LICENSE-libd2", "Memory/LICENSE-d2go"], licences);
        foreach (var licence in licences)
            Assert.Contains(licence, packed);
        Assert.Contains("../../THIRD-PARTY-NOTICES.md", packed);
    }

    [Theory]
    [InlineData("Files/Casc/LICENSE-CascLib", "Copyright (c) 2014 Ladislav Zezula")]
    [InlineData("Maps/LICENSE-libd2", "Copyright (c) 2026 jaenster")]
    [InlineData("Memory/LICENSE-d2go", "Copyright (c) 2023 Héctor Giménez")]
    public void TheNotices_NameEachLicence(string licence, string copyright)
    {
        var notices = File.ReadAllText(Path.Combine(RepoRoot, "THIRD-PARTY-NOTICES.md"));
        Assert.Contains("src/D2Dotnet/" + licence, notices, StringComparison.Ordinal);
        Assert.Contains(copyright, notices, StringComparison.Ordinal);
        Assert.Contains(copyright, File.ReadAllText(Path.Combine(LibraryDirectory, licence)), StringComparison.Ordinal);
    }

    // (MapAssist's repository is gone: the credit stays, without its dead link.)
    [Fact]
    public void TheNotices_CreditMapAssist_WithoutItsDeadLink()
    {
        var notices = File.ReadAllText(Path.Combine(RepoRoot, "THIRD-PARTY-NOTICES.md"));
        Assert.Contains("- MapAssist (by OneXDeveloper, GPL-3.0;", notices, StringComparison.Ordinal);
        Assert.DoesNotContain("github.com/OneXDeveloper", notices, StringComparison.Ordinal);
    }

    /// <summary>
    /// Every package, the core library included, has the one version of Directory.Build.props, a preview, and says where it
    /// comes from (the core library had no version, so it would have shipped as a stable 1.0.0 beside its previews).
    /// </summary>
    [Fact]
    public void EveryPackage_HasTheOnePreviewVersion_AndTheRepository()
    {
        var shared = XDocument.Load(Path.Combine(RepoRoot, "Directory.Build.props"));
        string? Property(string property) => shared.Descendants(property).Select(e => e.Value).SingleOrDefault();
        Assert.StartsWith("0.", Property("VersionPrefix"), StringComparison.Ordinal);
        Assert.Equal("preview", Property("VersionSuffix"));
        Assert.Equal("https://github.com/ffMathy/d2dotnet", Property("RepositoryUrl"));
        Assert.Equal("https://github.com/ffMathy/d2dotnet", Property("PackageProjectUrl"));

        var projects = Directory.EnumerateDirectories(Path.Combine(RepoRoot, "src")).SelectMany(d => Directory.EnumerateFiles(d, "*.csproj")).ToArray();
        Assert.Contains(projects, p => Path.GetFileName(p) == "D2Dotnet.csproj");
        Assert.All(projects, p => Assert.DoesNotContain(XDocument.Load(p).Descendants(),
            e => e.Name.LocalName is "Version" or "VersionPrefix" or "VersionSuffix" or "PackageVersion"));
    }

    /// <summary>The diagnostic commands are run from the repository: a .NET tool cannot target net10.0-windows (NETSDK1146).</summary>
    [Fact]
    public void TheTools_AreNoPackage()
    {
        var project = XDocument.Load(Path.Combine(RepoRoot, "src", "D2Dotnet.Tools", "D2Dotnet.Tools.csproj"));
        Assert.Equal("false", project.Descendants("IsPackable").Single().Value);
        Assert.Empty(project.Descendants("PackAsTool"));
    }

    /// <summary>
    /// The automation packages (.claude/rules/projects-and-layers.md) sit beside the library, never inside it (so the
    /// licence list above stays the library's own), are packed as previews, track their public surface, and take
    /// only the dependencies section 3.1 gives each: none of them references Microsoft.Extensions.Hosting.
    /// </summary>
    [Theory]
    [InlineData("D2Dotnet.Automation", "Microsoft.Extensions.Logging.Abstractions,WolverineFx")]
    [InlineData("D2Dotnet.Automation.Windows", "Microsoft.Extensions.DependencyInjection.Abstractions")]
    // (The commands' bus, Wolverine, and the compiler of its handlers' code: .claude/rules/actions-as-commands.md.)
    [InlineData("D2Dotnet.Extensions.DependencyInjection",
        "JasperFx.RuntimeCompiler,Microsoft.Extensions.DependencyInjection.Abstractions,Microsoft.Extensions.Logging,WolverineFx")]
    [InlineData("D2Dotnet.Overlay", "Microsoft.Extensions.DependencyInjection.Abstractions")]
    public void EachAutomationPackage_SitsBesideTheLibrary_AsAPreview_WithItsPublicApiTracked(string name, string packages)
    {
        var directory = Path.Combine(RepoRoot, "src", name);
        var project = XDocument.Load(Path.Combine(directory, name + ".csproj"));
        string? Property(string property) => project.Descendants(property).Select(e => e.Value).SingleOrDefault();

        Assert.Equal("true", Property("IsPackable"));

        var references = project.Descendants("PackageReference")
            .Select(e => (string?)e.Attribute("Include") ?? "")
            .ToArray();
        Assert.Contains("Microsoft.CodeAnalysis.PublicApiAnalyzers", references);
        Assert.Equal(
            packages.Split(',', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal),
            references.Where(r => r != "Microsoft.CodeAnalysis.PublicApiAnalyzers").Order(StringComparer.Ordinal));
        Assert.Empty(project.Descendants("AdditionalFiles"));
        Assert.DoesNotContain(references, r => r.StartsWith("Microsoft.Extensions.Hosting", StringComparison.Ordinal));

        // (The analyzers' package adds the two files to the compilation itself: listed again, each is there twice.)
        foreach (var file in new[] { "PublicAPI.Shipped.txt", "PublicAPI.Unshipped.txt" })
        {
            Assert.StartsWith("#nullable enable", File.ReadAllText(Path.Combine(directory, file)), StringComparison.Ordinal);
        }
    }
}
