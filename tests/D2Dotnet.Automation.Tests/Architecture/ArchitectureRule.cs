using Xunit.Abstractions;

namespace D2Dotnet.Automation.Tests.Architecture;

/// <summary>
/// What the architecture tests share (docs/architecture.md, sections 2 and 12): the repository's sources, and the
/// report of a rule's offences. A rule starts report-only (stage 4): it prints what it finds and passes, so the
/// migration can see what is left. It is switched to enforcing by its stage (<c>NoSwallowedInterruptsTests</c> at stage
/// 51, <c>NoMutableStaticsTests</c> and <c>LayeringTests</c> at stage 69), from which an offence fails the test.
/// </summary>
internal static class ArchitectureRule
{
    /// <summary>The repository's root, the folder of D2Dotnet.slnx above the test run.</summary>
    public static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "D2Dotnet.slnx")))
                return dir.FullName;
        }

        throw new InvalidOperationException($"D2Dotnet.slnx not found above {AppContext.BaseDirectory}");
    }

    /// <summary>The C# sources under <c>src/&lt;project&gt;</c> for each project folder that exists, without bin and obj.</summary>
    public static IEnumerable<string> SourcesOf(params string[] projects)
    {
        var src = Path.Combine(RepositoryRoot(), "src");
        foreach (var project in projects)
        {
            var folder = Path.Combine(src, project);
            if (!Directory.Exists(folder))
                continue;
            foreach (var file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
            {
                var parts = Path.GetRelativePath(folder, file).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (parts.Contains("bin") || parts.Contains("obj"))
                    continue;
                yield return file;
            }
        }
    }

    /// <summary>A path as the report shows it: relative to <c>src</c>, with forward slashes.</summary>
    public static string Shown(string file) =>
        Path.GetRelativePath(Path.Combine(RepositoryRoot(), "src"), file).Replace(Path.DirectorySeparatorChar, '/');

    /// <summary>
    /// Prints the rule's summary and its offences; when <paramref name="enforcing"/>, any offence fails the test.
    /// </summary>
    public static void Report(ITestOutputHelper output, string rule, bool enforcing, string summary, IReadOnlyList<string> offences)
    {
        output.WriteLine($"{rule} ({(enforcing ? "enforcing" : "report-only")}): {summary}");
        output.WriteLine(offences.Count == 0 ? "No offence." : $"{offences.Count} offence(s):");
        foreach (var offence in offences)
            output.WriteLine("  " + offence);
        if (enforcing)
            Assert.True(offences.Count == 0, $"{rule}: {offences.Count} offence(s):\n" + string.Join("\n", offences));
    }
}
