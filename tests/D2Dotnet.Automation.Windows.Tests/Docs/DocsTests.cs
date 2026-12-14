using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Tests.Architecture;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Docs.Samples.HowTo;
using D2Dotnet.Extensions.DependencyInjection;
using D2Dotnet.Maps;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Docs;

/// <summary>
/// The documentation site's rules that its build does not check (docs/architecture.md, section 11, stage 70): every public
/// interface of the automation says its summary, its default and an example; every sample shown is a region of the compiled
/// samples, and none is left unused; the samples' registrations resolve.
/// </summary>
public sealed partial class DocsTests
{
    private static readonly string Docs = Path.Combine(ArchitectureRule.RepositoryRoot(), "docs");

    [GeneratedRegex(@"^public (?:partial )?interface (\w+)", RegexOptions.Multiline)]
    private static partial Regex PublicInterface { get; }

    [GeneratedRegex("<example><code source=\"([^\"]+)\" region=\"(\\w+)\"/></example>")]
    private static partial Regex Example { get; }

    [GeneratedRegex(@"\[!code-csharp\[\]\(([^)#]+)#(\w+)\)\]")]
    private static partial Regex Included { get; }

    [GeneratedRegex(@"^[ ]*```csharp\n(.*?)^[ ]*```", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Fenced { get; }

    [Fact]
    public void Every_public_interface_names_its_default_and_shows_a_compiled_example()
    {
        var wrong = new List<string>();
        var seen = 0;
        foreach (var file in ArchitectureRule.SourcesOf("D2Dotnet.Automation"))
        {
            var source = Read(file);
            foreach (Match found in PublicInterface.Matches(source))
            {
                seen++;
                var name = found.Groups[1].Value;
                var comment = CommentAbove(source, found.Index);
                if (!comment.Contains("<summary>") || !comment.Contains("<remarks>"))
                    wrong.Add($"{name}: no <summary> or no <remarks>");
                if (Example.Match(comment) is not { Success: true } example)
                    wrong.Add($"{name}: no <example>");
                else if (example.Groups[2].Value != name || !Regions(Path.Combine(Path.GetDirectoryName(file)!, example.Groups[1].Value)).Contains(name))
                    wrong.Add($"{name}: its example is no region {name} of {example.Groups[1].Value}");
            }
        }

        Assert.True(seen > 100, $"Only {seen} interfaces found.");
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public void Every_sample_of_an_article_is_a_region_and_every_how_to_region_is_shown()
    {
        var shown = new HashSet<string>();
        foreach (var article in Articles())
        {
            foreach (Match found in Included.Matches(Read(article)))
            {
                var file = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(article)!, found.Groups[1].Value));
                Assert.True(Regions(file).Contains(found.Groups[2].Value), $"{Path.GetFileName(article)}: {found.Value} is no region.");
                shown.Add($"{Path.GetFileName(file)}#{found.Groups[2].Value}");
            }
        }

        var all = Directory.EnumerateFiles(Path.Combine(Docs, "samples", "HowTo"), "*.cs").SelectMany(f => Regions(f).Select(r => $"{Path.GetFileName(f)}#{r}"));
        Assert.Empty(all.Except(shown));
    }

    [Fact]
    public void Code_written_in_an_article_is_compiled_too()
    {
        // (maps.md, memory.md and design.md are read on GitHub, which shows no regions: Library.cs holds their code too.)
        var compiled = Squeezed(Read(Path.Combine(Docs, "samples", "Library.cs")));
        foreach (var article in Articles())
        {
            foreach (Match found in Fenced.Matches(Read(article)))
            {
                var code = string.Join('\n', found.Groups[1].Value.Split('\n').Where(l => !l.StartsWith("using D2Dotnet", StringComparison.Ordinal)));
                Assert.True(compiled.Contains(Squeezed(code)), $"{Path.GetFileName(article)}: not in docs/samples/Library.cs:\n{code}");
            }
        }
    }

    [Fact]
    public void The_samples_registrations_resolve()
    {
        using var provider = Provider(s => s.AddMyAttack().AddMyBossTactics().AddMyTownVisits().AddMyQuest());
        Assert.Equal("FinishWithFireBolt", provider.GetRequiredService<IAttackStrategy>().GetType().Name);
        Assert.Same(provider.GetRequiredService<BossFighter>(), provider.GetRequiredService<IBossFight>());
        Assert.Equal("MyTownVisits", provider.GetRequiredService<ITownVisits>().GetType().Name);
        Assert.NotEmpty(provider.GetServices<PlacedActivity>());
        Assert.NotNull(provider.GetRequiredService<QuestRunner>());
    }

    // ---- What the tests are written with ----

    private static string Read(string file) => File.ReadAllText(file).ReplaceLineEndings("\n");

    private static IEnumerable<string> Articles() => Directory.EnumerateFiles(Docs, "*.md", SearchOption.AllDirectories)
        .Where(f => Path.GetFileName(f) != "architecture.md" && Path.GetRelativePath(Docs, f).Split(Path.DirectorySeparatorChar)[0] is not ("_site" or "api"));

    private static HashSet<string> Regions(string file) =>
        [.. Read(file).Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("#region ", StringComparison.Ordinal)).Select(l => l["#region ".Length..])];

    // The /// lines right above a type (its attributes passed over).
    private static string CommentAbove(string source, int at) => string.Join('\n', source[..at].TrimEnd('\n').Split('\n').Reverse()
        .TakeWhile(l => l.StartsWith("///", StringComparison.Ordinal) || l.StartsWith('[')).Reverse());

    private static string Squeezed(string code) => string.Concat(code.Where(c => !char.IsWhiteSpace(c)));

    private static ServiceProvider Provider(Action<IServiceCollection> first)
    {
        var game = new FakeGame();
        var services = new ServiceCollection();
        first(services);
        services.AddSingleton(new ActivityLog(new ActivityReporter(), new AutomationEventBus(), TextWriter.Null));
        services.AddSingleton(game.Reader).AddSingleton(game.Reader.Database)
            // (No act is generated here, and a generator needs the game's tables: one that only stands for it.)
            .AddSingleton((MapGenerator)RuntimeHelpers.GetUninitializedObject(typeof(MapGenerator)));
        services.AddSingleton(Stand<IGameInput>()).AddSingleton(Stand<IClientArea>()).AddSingleton(Stand<IScreenAim>()).AddSingleton(Stand<IAimCalibration>())
            .AddSingleton(Stand<IUnitTargeter>()).AddSingleton(Stand<IUnitClicks>()).AddSingleton(Stand<ISkillSelection>()).AddSingleton(Stand<IStopKey>())
            .AddSingleton(Stand<IStallWatch>()).AddSingleton(Stand<IScreenshots>());
        services.AddD2Automation().AddCharacterProfiles();
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    private static T Stand<T>()
        where T : class => DispatchProxy.Create<T, Nothing>();

    // A role that does nothing: every member answers its default.
    public class Nothing : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod!.ReturnType is { IsValueType: true } type && type != typeof(void) ? Activator.CreateInstance(type) : null;
    }
}
