using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Tests.Architecture;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Docs.Samples;
using D2Dotnet.Docs.Samples.HowTo;
using D2Dotnet.Docs.Samples.Roles;
using D2Dotnet.Game;
using D2Dotnet.Extensions.DependencyInjection;
using D2Dotnet.Maps;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Docs;

/// <summary>
/// The documentation site's rules that its build does not check (.claude/rules/docs-current.md): every public
/// interface of the automation says its summary, its default and an example; every sample shown is a region of the compiled
/// samples, and none is left unused; the samples' registrations resolve. And the README's (stage 71): its code is compiled
/// too, its links resolve, and its diagram is the architecture's, of types that exist.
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
    public void The_READMEs_code_is_compiled_too()
    {
        foreach (var readme in new[] { Readme, PackageReadme })
            AssertCompiled(Path.GetFileName(readme), Read(readme));
    }

    private static void AssertCompiled(string name, string text)
    {
        var samples = Directory.EnumerateFiles(Path.Combine(Docs, "samples"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !BuildOutput(f)).Select(f => Squeezed(Read(f))).ToList();
        var blocks = Fenced.Matches(text);
        Assert.NotEmpty(blocks);
        foreach (Match found in blocks)
            Assert.True(samples.Any(s => s.Contains(Squeezed(found.Groups[1].Value))), $"{name}: not in docs/samples:\n{found.Groups[1].Value}");
    }

    [Fact]
    public void Every_link_of_the_README_to_the_repository_resolves()
    {
        var links = Link.Matches(Read(Readme)).Select(m => m.Groups[1].Value).Where(l => !l.StartsWith("https://", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(links);
        Assert.All(links, l =>
        {
            var parts = l.Split('#');
            var file = Path.Combine(ArchitectureRule.RepositoryRoot(), parts[0]);
            Assert.True(File.Exists(file), $"README.md: no file {l}.");
            if (parts.Length > 1)
                Assert.Contains(Read(file).Split('\n'), h => h.StartsWith('#') && h.TrimStart('#', ' ').ToLowerInvariant().Replace(' ', '-') == parts[1]);
        });

        // NuGet shows no diagram, and knows no file of the repository.
        Assert.DoesNotContain("mermaid", Read(PackageReadme), StringComparison.Ordinal);
        Assert.All(Link.Matches(Read(PackageReadme)), m => Assert.StartsWith("https://", m.Groups[1].Value, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("README.md")]
    [InlineData("docs/index.md")]
    [InlineData("docs/getting-started.md")]
    [InlineData("docs/docfx.json")] // (every page of the site)
    [InlineData("src/PACKAGE.md")]
    [InlineData("src/Directory.Build.targets")] // (every package's description)
    [InlineData("src/SampleBot/README.md")] // (and the SampleBot's --help)
    public void Every_place_a_user_starts_from_warns_in_the_same_words_not_to_play_online(string file)
    {
        static string Words(string text) => string.Join(' ', text.Replace("<strong>", "").Replace("</strong>", "").Split([' ', '\n', '>'], StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains(Words(OfflineOnly.Notice), Words(Read(Path.Combine(ArchitectureRule.RepositoryRoot(), file))), StringComparison.Ordinal);
    }

    [Fact]
    public void The_diagram_of_the_whole_system_is_one_and_names_types_that_exist()
    {
        var diagram = Assert.Single(Diagram.Matches(Read(Readme))).Groups[1].Value;
        Assert.Contains(Diagram.Matches(Read(Path.Combine(Docs, "explanation", "layers.md"))), m => m.Groups[1].Value == diagram);

        var sources = Path.Combine(ArchitectureRule.RepositoryRoot(), "src");
        var known = Directory.EnumerateFiles(sources, "*.cs", SearchOption.AllDirectories).Where(f => !BuildOutput(f))
            .SelectMany(f => Declared.Matches(Read(f)).Select(m => m.Groups[1].Value).Append(Path.GetFileNameWithoutExtension(f)))
            .Concat(Directory.EnumerateDirectories(sources).SelectMany(d => Path.GetFileName(d).Split('.')))
            .ToHashSet();
        var named = TypeLike.Matches(diagram).Select(m => m.Value).Distinct().ToList();
        Assert.True(named.Count > 80, $"Only {named.Count} types found in the diagram.");
        Assert.Empty(named.Except(known));
    }

    // (A diagram's links are the page's own addresses, .html: the site's build reads none of them.)
    [Fact]
    public void Every_link_in_a_diagram_leads_to_a_page_a_heading_or_a_public_type()
    {
        var pages = new Dictionary<string, string> { ["samplebot/README.html"] = "../src/SampleBot/README.md", ["game-files/README.html"] = "../src/D2Dotnet/Files/README.md" };
        var sources = Directory.EnumerateFiles(Path.Combine(ArchitectureRule.RepositoryRoot(), "src"), "*.cs", SearchOption.AllDirectories).Where(f => !BuildOutput(f)).Select(Read).ToList();
        var types = sources.SelectMany(s => Declared.Matches(s).Select(m => $"{Namespace.Match(s).Groups[1].Value}.{m.Groups[1].Value}")).ToHashSet();
        var namespaces = sources.Select(s => Namespace.Match(s).Groups[1].Value).ToHashSet();
        var links = 0;
        foreach (var article in Articles())
        {
            foreach (Match link in Diagram.Matches(Read(article)).SelectMany(d => DiagramLink.Matches(d.Groups[1].Value)))
            {
                links++;
                var parts = link.Groups[1].Value.Split('#');
                if (parts[0].Split("api/") is [_, var api])
                {
                    Assert.True(types.Contains(api[..^".html".Length]) || namespaces.Contains(api[..^".html".Length]), $"{Path.GetFileName(article)}: no type {api}.");
                    continue;
                }

                var file = parts[0].Length == 0 ? article : Path.Combine(Path.GetDirectoryName(article)!, pages.GetValueOrDefault(parts[0], Path.ChangeExtension(parts[0], ".md")));
                Assert.True(File.Exists(file), $"{Path.GetFileName(article)}: no page {parts[0]}.");
                if (parts.Length > 1)
                    Assert.Contains(Read(file).Split('\n'), h => h.StartsWith('#') && h.TrimStart('#', ' ').ToLowerInvariant().Replace(' ', '-') == parts[1]);
            }
        }

        Assert.True(links > 40, $"Only {links} links in the diagrams.");
    }

    // (The sidebar, the home page, "All pages" and the search know a page by its line in docs/toc.yml alone.)
    [Fact]
    public void Every_page_is_listed_once_with_a_line_that_says_what_it_is_for()
    {
        var toc = Read(Path.Combine(Docs, "toc.yml"));
        var listed = TocPage.Matches(toc).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(listed.Count, listed.Distinct().Count());
        Assert.Equal(listed.Count(h => h != "api/"), TocDescribedPage.Count(toc));

        string[] own = ["index.md", "all-pages.md"];
        var pages = Directory.EnumerateFiles(Docs, "*.md", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Docs, f).Replace('\\', '/'))
            .Where(f => f.Split('/')[0] is not ("_site" or "api" or "samples" or "template")).Except(own);
        Assert.Empty(pages.Except(listed));

        // Its related pages are pages: the site would leave a wrong one out without a word.
        var readmes = new Dictionary<string, string> { ["samplebot/README.md"] = "../src/SampleBot/README.md", ["game-files/README.md"] = "../src/D2Dotnet/Files/README.md" };
        var related = TocRelated.Matches(toc).SelectMany(m => m.Groups[1].Value.Split(", ")).Select(r => readmes.GetValueOrDefault(r, r)).ToList();
        Assert.NotEmpty(related);
        Assert.Empty(related.Except(listed));
    }

    [Fact]
    public async Task The_samples_registrations_resolve()
    {
        await using var provider = Provider(s => s.AddMyAttack().AddMyBossTactics().AddMyTownVisits().AddMyQuest());
        Assert.Equal("FinishWithFireBolt", provider.GetRequiredService<IAttackStrategy>().GetType().Name);
        Assert.Same(provider.GetRequiredService<BossFighter>(), provider.GetRequiredService<IBossFight>());
        // (The visit's routine is the sample's: the library's tasks and the chat with Cain.)
        Assert.Contains("ChatWithCain", provider.GetRequiredService<TownRoutine>().Tasks.Keys);
        Assert.NotEmpty(provider.GetServices<PlacedActivity>());
        Assert.NotNull(provider.GetRequiredService<QuestRunner>());
    }

    [Fact]
    public async Task The_architectures_choices_win_over_the_librarys()
    {
        await using var provider = Provider(s => s.AddMyChoices());
        Assert.IsType<CarefulSurvival>(provider.GetRequiredService<ISurvivalPolicy>());
        Assert.Equal(15, provider.GetRequiredService<SurvivalOptions>().HardestBlow.Normal);
        // (The visit's routine is the sample's: the library's tasks and the chat with Cain.)
        Assert.Contains("ChatWithCain", provider.GetRequiredService<TownRoutine>().Tasks.Keys);
    }

    [Theory]
    [InlineData(29, false)]
    [InlineData(30, true)]
    public async Task The_sample_goal_of_level_30_has_nothing_left_to_do_at_level_30(int level, bool achieved)
    {
        await using var provider = Provider(LevelThirty.Register);
        var state = DispatchProxy.Create<IGameState, AtLevel>();
        ((AtLevel)(object)state).Level = level;
        var goal = new LevelThirty(provider.GetRequiredService<QuestCatalog>(), state);
        var context = provider.GetRequiredService<ActivityContext>();

        Assert.Equal(achieved, goal.IsAchieved(context));
        Assert.Equal(achieved, !goal.Candidates(context).Any());
    }

    // (End, the way to stop it the page names, throws out of the run: uncaught, the first bot ended in a stack trace.)
    [Fact]
    public void The_first_bot_catches_the_stop_the_End_key_is() =>
        Assert.Matches(@"try\s*\{[^}]*QuestRunner[^}]*\}\s*catch \(AutomationStoppedException", Read(Path.Combine(Docs, "samples", "HowTo", "GettingStarted.cs")));

    // (The README once said every role is replaced by registering it: a boss tactic registered alone did nothing.)
    [Fact]
    public void The_README_says_how_a_member_of_a_fixed_list_is_added() =>
        Assert.Contains("docs/explanation/layers.md#roles", Read(Readme), StringComparison.Ordinal);

    // The architecture lives in the rules (.claude/rules): the options records and the events they name are there.
    [Fact]
    public void The_architecture_rules_name_options_and_events_that_exist()
    {
        var rules = Path.Combine(ArchitectureRule.RepositoryRoot(), ".claude", "rules");
        var known = DeclaredTypes();

        var options = OptionsName.Matches(Between(Read(Path.Combine(rules, "roles-and-registration.md")), "\n## Options records", "\n## Roles that")).Select(m => m.Value).ToHashSet();
        Assert.True(options.Count > 5);
        Assert.Empty(options.Except(known));

        var events = Backticked.Matches(Between(Read(Path.Combine(rules, "architecture.md")), "Typed events", "what the character does and why")).Select(m => m.Groups[1].Value).ToList();
        Assert.True(events.Count > 3);
        Assert.Empty(events.Except(known));
    }

    private static string Between(string text, string from, string to)
    {
        var start = text.IndexOf(from, StringComparison.Ordinal);
        return text[start..text.IndexOf(to, start, StringComparison.Ordinal)];
    }

    private static HashSet<string> DeclaredTypes() =>
        [.. Directory.EnumerateFiles(Path.Combine(ArchitectureRule.RepositoryRoot(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !BuildOutput(f)).SelectMany(f => Declared.Matches(Read(f)).Select(m => m.Groups[1].Value))];

    // ---- What the tests are written with ----


    [GeneratedRegex(@"\b[A-Z]\w+Options\b")]
    private static partial Regex OptionsName { get; }

    [GeneratedRegex(@"`([A-Z]\w+)`")]
    private static partial Regex Backticked { get; }



    [GeneratedRegex(@"^ *href: (\S+)$", RegexOptions.Multiline)]
    private static partial Regex TocPage { get; }

    [GeneratedRegex(@"^ *href: \S+\n *description: \S", RegexOptions.Multiline)]
    private static partial Regex TocDescribedPage { get; }

    [GeneratedRegex(@"^ *related: (.+)$", RegexOptions.Multiline)]
    private static partial Regex TocRelated { get; }

    private static readonly string Readme = Path.Combine(ArchitectureRule.RepositoryRoot(), "README.md");

    private static readonly string PackageReadme = Path.Combine(ArchitectureRule.RepositoryRoot(), "src", "PACKAGE.md");

    [GeneratedRegex(@"\]\(([^)\s]+)\)")]
    private static partial Regex Link { get; }

    [GeneratedRegex("^```mermaid\n(.*?)^```", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex Diagram { get; }

    [GeneratedRegex("^ *click \\w+ \"([^\"]+)\"", RegexOptions.Multiline)]
    private static partial Regex DiagramLink { get; }

    [GeneratedRegex(@"^namespace ([\w.]+)", RegexOptions.Multiline)]
    private static partial Regex Namespace { get; }

    // A word of two humps or more: a type's, or an Add...'s, in the diagram.
    [GeneratedRegex(@"\b[A-Z][a-z0-9]*(?:[A-Z][a-z0-9]+)+\b")]
    private static partial Regex TypeLike { get; }

    [GeneratedRegex(@"\b(?:class|interface|struct|record|enum|IServiceCollection) (\w+)")]
    private static partial Regex Declared { get; }

    private static bool BuildOutput(string file) => file.Split(Path.DirectorySeparatorChar).Any(d => d is "bin" or "obj");

    private static string Read(string file) => File.ReadAllText(file).ReplaceLineEndings("\n");

    private static IEnumerable<string> Articles() => Directory.EnumerateFiles(Docs, "*.md", SearchOption.AllDirectories)
        .Where(f => Path.GetRelativePath(Docs, f).Split(Path.DirectorySeparatorChar)[0] is not ("_site" or "api"));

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

    // The game read: only their level.
    public class AtLevel : DispatchProxy
    {
        public int Level { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod!.Name == "get_Player"
            ? new MainPlayer { Stats = new StatList([new Stat(StatId.Level, Level)]) }
            : throw new NotSupportedException(targetMethod.Name);
    }

    // A role that does nothing: every member answers its default.
    public class Nothing : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod!.ReturnType is { IsValueType: true } type && type != typeof(void) ? Activator.CreateInstance(type) : null;
    }
}
