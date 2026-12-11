using System.Text.RegularExpressions;
using Xunit.Abstractions;

namespace D2Dotnet.Automation.Tests.Architecture;

/// <summary>
/// The layers' one rule (docs/architecture.md, principle 1 and section 3.2): L1 World, L2 Steps, L3 Actions, L4
/// Activities, L5 Goals. A layer may use only its own layer and the layers below it, plus the cross-cutting namespaces
/// (<c>Characters</c>, <c>Diagnostics</c>, <c>Persistence</c>), which themselves use nothing above L1. The migration
/// seams (<c>D2Dotnet.Automation.Migration</c>, section 12.1) are the only exception: anything may use them while they
/// last. The facts library (the files of <c>src/D2Dotnet</c>, chosen by folder, not by namespace) uses no automation
/// namespace at all. The consumers outside <c>D2Dotnet.Automation</c> (the Overlay, the DI extensions) may use any of
/// it. Checked on the <c>using</c> directives of each file, by the namespace the file declares, as
/// <c>NoRealInputTests</c> checks the input APIs.
/// Enforcing from stage 69 (the migration seams stay the exception while the SampleBot's Bot still implements them).
/// </summary>
public sealed class LayeringTests(ITestOutputHelper output)
{
    private const bool Enforcing = true;

    private const string Automation = "D2Dotnet.Automation";

    // Cross-cutting: usable from every layer; they use nothing above L1.
    private const int CrossCutting = 0;

    // The migration seams: usable from every layer, and free themselves until they go.
    private const int Seam = -1;

    // The layer of each namespace under D2Dotnet.Automation, by its first part (Steps.Panels is Steps, Quests.Act1 is
    // Quests). The root namespace holds the facade (GameAgent) over all of them. D2Dotnet.Automation.Windows is the
    // Windows implementation of the L2 steps (input, targeting, the game window).
    private static readonly Dictionary<string, int> Layers = new(StringComparer.Ordinal)
    {
        [""] = 6,
        ["World"] = 1,
        ["Steps"] = 2,
        ["Windows"] = 2,
        ["Movement"] = 3,
        ["Navigation"] = 3,
        ["Interaction"] = 3,
        ["Combat"] = 3,
        ["Survival"] = 3,
        ["Town"] = 3,
        ["Items"] = 3,
        ["Session"] = 3,
        ["Build"] = 3,
        ["Activities"] = 4,
        ["Quests"] = 4,
        ["Farming"] = 4,
        ["Goals"] = 5,
        ["Characters"] = CrossCutting,
        ["Diagnostics"] = CrossCutting,
        ["Persistence"] = CrossCutting,
        ["Migration"] = Seam,
    };

    // The facts library's project folder: its files may use no automation namespace.
    private const string FactsProject = "D2Dotnet";

    // The project folders the rule reads. The automation ones appear from stage 7; until then only the facts library
    // has files to check.
    private static readonly string[] Projects =
        [FactsProject, "D2Dotnet.Automation", "D2Dotnet.Automation.Windows", "D2Dotnet.Extensions.DependencyInjection", "D2Dotnet.Overlay"];

    private static readonly Regex NamespaceDeclaration = new(@"^\s*namespace\s+([\w.]+)", RegexOptions.Multiline);

    // using X; global using X; using static X.Y; using A = X.Y; (not a using statement or declaration).
    private static readonly Regex UsingDirective =
        new(@"^\s*(?:global\s+)?using\s+(?:static\s+)?(?:\w+\s*=\s*)?([\w.]+)\s*;", RegexOptions.Multiline);

    [Fact]
    public void Each_layer_uses_only_the_layers_below_it()
    {
        var offences = new List<string>();
        var checkedFiles = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var project in Projects)
        {
            foreach (var file in ArchitectureRule.SourcesOf(project))
                Check(project, ArchitectureRule.Shown(file), File.ReadAllText(file), offences, checkedFiles);
        }

        var summary = checkedFiles.Count == 0
            ? "no file to check"
            : string.Join(", ", checkedFiles.Select(c => $"{c.Value} file(s) in {c.Key}"));
        ArchitectureRule.Report(output, nameof(LayeringTests), Enforcing, summary, offences);
    }

    // A facts-library file and an Overlay file that both use the automation's diagnostics: only the first is an offence
    // (the Overlay is a consumer of the automation, section 3.1).
    [Fact]
    public void The_facts_rule_is_chosen_by_project_not_by_namespace()
    {
        const string code = "using D2Dotnet.Automation.Diagnostics;\n\nnamespace D2Dotnet.Overlay;\n";
        var offences = new List<string>();
        var checkedFiles = new SortedDictionary<string, int>(StringComparer.Ordinal);
        Check("D2Dotnet.Overlay", "D2Dotnet.Overlay/OverlayForm.cs", code, offences, checkedFiles);
        Assert.Empty(offences);
        Check(FactsProject, "D2Dotnet/Probe.cs", code.Replace("D2Dotnet.Overlay;", "D2Dotnet.Memory;"), offences, checkedFiles);
        Assert.Equal(["D2Dotnet/Probe.cs:1: the facts library (D2Dotnet.Memory) uses D2Dotnet.Automation.Diagnostics"], offences);
    }

    private static void Check(string project, string shown, string text, List<string> offences, SortedDictionary<string, int> checkedFiles)
    {
        var declared = NamespaceDeclaration.Match(text);
        if (!declared.Success)
            return;
        var ns = declared.Groups[1].Value;
        var usings = UsingDirective.Matches(text).Select(m => (Name: m.Groups[1].Value, Line: LineOf(text, m.Index))).ToList();

        if (project == FactsProject)
        {
            // The facts library depends on nothing: no automation namespace.
            checkedFiles["facts (D2Dotnet)"] = checkedFiles.GetValueOrDefault("facts (D2Dotnet)") + 1;
            foreach (var (name, line) in usings.Where(u => IsAutomation(u.Name)))
                offences.Add($"{shown}:{line}: the facts library ({ns}) uses {name}");
            return;
        }

        // Outside the automation's namespaces (the Overlay, the DI extensions): a consumer, free to use any layer.
        if (!IsAutomation(ns))
            return;

        var part = PartOf(ns);
        checkedFiles[part.Length == 0 ? "(root)" : part] = checkedFiles.GetValueOrDefault(part.Length == 0 ? "(root)" : part) + 1;
        if (!Layers.TryGetValue(part, out var layer))
        {
            offences.Add($"{shown}: {ns} is no layer of the plan (section 3.2)");
            return;
        }

        if (layer == Seam)
            return;
        foreach (var (name, line) in usings.Where(u => IsAutomation(u.Name)))
        {
            var usedPart = PartOf(name);
            if (!Layers.TryGetValue(usedPart, out var used))
            {
                offences.Add($"{shown}:{line}: uses {name}, no layer of the plan (section 3.2)");
                continue;
            }

            if (Allowed(layer, used))
                continue;
            offences.Add($"{shown}:{line}: {Describe(part, layer)} uses {name} ({Describe(usedPart, used)})");
        }
    }

    // A layer may use its own, the layers below, the cross-cutting namespaces and the seams; a cross-cutting namespace
    // may use L1 World, the others cross-cutting and the seams.
    private static bool Allowed(int layer, int used) =>
        used == Seam || used == CrossCutting || (layer == CrossCutting ? used <= 1 : used <= layer);

    private static bool IsAutomation(string ns) =>
        ns == Automation || ns.StartsWith(Automation + ".", StringComparison.Ordinal);

    // The first part after D2Dotnet.Automation ("" for the root namespace).
    private static string PartOf(string ns) =>
        ns.Length <= Automation.Length ? "" : ns[(Automation.Length + 1)..].Split('.')[0];

    private static string Describe(string part, int layer) => layer switch
    {
        CrossCutting => $"cross-cutting {part}",
        Seam => "a migration seam",
        6 => "the facade",
        _ => $"L{layer} {(part.Length == 0 ? "(root)" : part)}",
    };

    private static int LineOf(string text, int index) => text.AsSpan(0, index).Count('\n') + 1;
}
