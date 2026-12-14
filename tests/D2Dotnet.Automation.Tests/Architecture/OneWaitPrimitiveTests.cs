using System.Text.RegularExpressions;

namespace D2Dotnet.Automation.Tests.Architecture;

/// <summary>
/// One wait primitive (docs/architecture.md, principle 3, stage 15): in the SampleBot and the automation projects no
/// code waits but through the game clock. The build bans Thread.Sleep and a Task.Delay without a TimeProvider there
/// (BannedSymbols.Waits.txt, RS0030, an error); this test reads the sources too, so a ban taken out of the build is
/// seen, and checks the ban file still names them. The clock's own Thread.Sleep is the one allowed.
/// </summary>
public sealed class OneWaitPrimitiveTests
{
    private static readonly string[] Projects =
        ["SampleBot", "D2Dotnet.Automation", "D2Dotnet.Automation.Windows", "D2Dotnet.Extensions.DependencyInjection"];

    // Thread.Sleep(...) anywhere; Task.Delay(...) unless a TimeProvider is passed (an argument named time or Time,
    // or TimeProvider.System).
    private static readonly Regex Sleep = new(@"\bThread\.Sleep\s*\(");
    private static readonly Regex Delay = new(@"\bTask\.Delay\s*\((?<args>[^;]*)\)");

    [Fact]
    public void No_code_waits_but_through_the_clock()
    {
        var offences = new List<string>();
        foreach (var file in ArchitectureRule.SourcesOf(Projects))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                    continue;
                var clockOwn = Path.GetFileName(file) == "GameClock.cs";
                if (Sleep.IsMatch(line) && !clockOwn)
                    offences.Add($"{Path.GetFileName(file)}:{i + 1}: {line.Trim()}");
                foreach (Match m in Delay.Matches(line))
                    if (!Regex.IsMatch(m.Groups["args"].Value, @"\b(Time|time|TimeProvider\.System)\b"))
                        offences.Add($"{Path.GetFileName(file)}:{i + 1}: {line.Trim()}");
            }
        }

        Assert.True(offences.Count == 0, string.Join(Environment.NewLine, offences));
    }

    [Fact]
    public void The_ban_names_thread_sleep_and_the_bare_task_delays()
    {
        var ban = File.ReadAllText(Path.Combine(ArchitectureRule.RepositoryRoot(), "analyzers", "rules", "BannedSymbols.Waits.txt"));
        foreach (var id in new[]
                 {
                     "M:System.Threading.Thread.Sleep(System.Int32)", "M:System.Threading.Thread.Sleep(System.TimeSpan)",
                     "M:System.Threading.Tasks.Task.Delay(System.Int32)", "M:System.Threading.Tasks.Task.Delay(System.TimeSpan)",
                     "M:System.Threading.Tasks.Task.Delay(System.Int32,System.Threading.CancellationToken)",
                     "M:System.Threading.Tasks.Task.Delay(System.TimeSpan,System.Threading.CancellationToken)",
                 })
            Assert.Contains(id + ";", ban, StringComparison.Ordinal);
        var props = File.ReadAllText(Path.Combine(ArchitectureRule.RepositoryRoot(), "Directory.Build.props"));
        Assert.Contains("BannedSymbols.Waits.txt", props, StringComparison.Ordinal);
    }
}
