using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace D2Dotnet.Analyzers;

/// <summary>
/// The bot plays the game in the background, unfocused, and never moves the player's real mouse, types on their
/// keyboard or takes the focus (.claude/rules, "Input: never the real mouse or keyboard"). BannedApiAnalyzers bans members
/// by their documentation id, which names the declaring type, so it cannot see a P/Invoke a file declares for itself
/// (<c>[DllImport("user32.dll")] static extern uint SendInput(...)</c> in any class). This analyzer does: any method
/// imported from native code (<c>DllImport</c> or <c>LibraryImport</c>) whose entry point, or name when no entry point
/// is given, is listed in an additional file named <c>BannedNativeImports.txt</c> is an error where it is declared.
/// The input hook names these APIs only as strings to <c>GetProcAddress</c>, to block them in the game, which is no
/// import. <c>NoRealInputTests</c> checks the same rule over the sources as text.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class BannedNativeImportAnalyzer : DiagnosticAnalyzer
{
    public const string Id = "D2D0001";

    private const string ListFileName = "BannedNativeImports.txt";

    private static readonly DiagnosticDescriptor Rule = new(
        Id,
        "Do not import an API that moves the real mouse, sends real input or takes the focus",
        "The native API '{0}' is banned: {1}",
        "Usage",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "The bot plays unfocused, with window messages to the game and the input hook. Nothing may move "
                     + "the real pointer, inject input or bring a window to the front.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        // Generated code too: a generator's imports (CsWin32's PInvoke class) are imports all the same. LibraryImport's
        // generator writes its inner DllImport as a local function, which is no member and is not reported twice.
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var banned = ReadList(start.Options.AdditionalFiles, start.CancellationToken);
            if (banned.Count == 0)
                return;
            // A partial LibraryImport method is one import in two parts (the generator writes the other): reported once.
            var reported = new ConcurrentDictionary<ISymbol, bool>(SymbolEqualityComparer.Default);
            start.RegisterSymbolAction(symbol => Check(symbol, banned, reported), SymbolKind.Method);
        });
    }

    // One API per line, "Name;why", '#' starts a comment.
    private static ImmutableDictionary<string, string> ReadList(ImmutableArray<AdditionalText> files, CancellationToken cancel)
    {
        var builder = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            if (!string.Equals(Path.GetFileName(file.Path), ListFileName, StringComparison.OrdinalIgnoreCase))
                continue;
            var text = file.GetText(cancel);
            if (text is null)
                continue;
            foreach (var line in text.Lines)
            {
                var entry = line.ToString();
                var hash = entry.IndexOf('#');
                if (hash >= 0)
                    entry = entry.Substring(0, hash);
                entry = entry.Trim();
                if (entry.Length == 0)
                    continue;
                var semicolon = entry.IndexOf(';');
                var name = (semicolon >= 0 ? entry.Substring(0, semicolon) : entry).Trim();
                var why = semicolon >= 0 ? entry.Substring(semicolon + 1).Trim() : "real input is not allowed";
                if (name.Length > 0)
                    builder[name] = why;
            }
        }

        return builder.ToImmutable();
    }

    private static void Check(SymbolAnalysisContext context, ImmutableDictionary<string, string> banned,
        ConcurrentDictionary<ISymbol, bool> reported)
    {
        var method = (IMethodSymbol)context.Symbol;
        method = method.PartialDefinitionPart ?? method;
        var entryPoint = EntryPointOf(method);
        if (entryPoint is null)
            return;
        // user32 exports most of these as they are named; a W or A suffix is the same API for strings.
        if (!banned.TryGetValue(entryPoint, out var why)
            && !(entryPoint.Length > 1 && entryPoint[entryPoint.Length - 1] is 'W' or 'A'
                 && banned.TryGetValue(entryPoint.Substring(0, entryPoint.Length - 1), out why)))
            return;
        if (reported.TryAdd(method, true) && method.Locations.Length > 0)
            context.ReportDiagnostic(Diagnostic.Create(Rule, method.Locations[0], entryPoint, why));
    }

    // The native entry point a method imports, or null when it imports none.
    private static string? EntryPointOf(IMethodSymbol method)
    {
        var dllImport = method.GetDllImportData();
        if (dllImport is not null)
            return dllImport.EntryPointName ?? method.Name;
        foreach (var attribute in method.GetAttributes())
        {
            if (attribute.AttributeClass is not { Name: "LibraryImportAttribute" } attributeClass
                || attributeClass.ContainingNamespace?.ToDisplayString() != "System.Runtime.InteropServices")
                continue;
            foreach (var argument in attribute.NamedArguments)
            {
                if (argument.Key == "EntryPoint" && argument.Value.Value is string name)
                    return name;
            }

            return method.Name;
        }

        return null;
    }
}
