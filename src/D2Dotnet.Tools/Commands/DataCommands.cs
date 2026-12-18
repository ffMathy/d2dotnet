// The game's files and tables (stage 66 of the architecture's migration): the SampleBot's offline probes D2_LAYOUT, D2_FILES,
// D2_COLUMNS, D2_ROWS and D2_TYPES, moved verbatim from Program.cs (GoalHost.Run.cs at stage 65) with their comments; the
// environment variable's value is the command's argument, the console the context's output.
namespace D2Dotnet.Tools.Commands;

/// <summary><c>d2dotnet data layout &lt;text&gt;</c> (was D2_LAYOUT).</summary>
public sealed class LayoutCommand : OfflineCommand
{
    /// <inheritdoc />
    public override string Name => "data layout";

    /// <inheritdoc />
    public override string Usage => "<text>: the game's UI layout files whose name holds the text, to find where a button is";

    /// <inheritdoc />
    protected override int RequiredArguments => 1;

    /// <inheritdoc />
    protected override int Run(DiagnosticContext context, DiagnosticArguments arguments)
    {
        var game = context.Install;
        var layoutName = arguments.At(0)!;
        // Prints the game's UI layout files whose name holds the text (data/global/ui/layouts), to find where a button is.
        foreach (var file in game.Files.EnumerateFiles("data/global/ui/layouts").Where(f => f.Contains(layoutName, StringComparison.OrdinalIgnoreCase)))
            context.Output.WriteLine($"==== {file}\n{System.Text.Encoding.UTF8.GetString(game.Files.ReadFile(file)!)}");
        return 0;
    }
}

/// <summary><c>d2dotnet data files &lt;folder&gt;</c> (was D2_FILES).</summary>
public sealed class FilesCommand : OfflineCommand
{
    /// <inheritdoc />
    public override string Name => "data files";

    /// <inheritdoc />
    public override string Usage => "<folder>: the game's files under a folder (data/hd/ui/fonts...)";

    /// <inheritdoc />
    protected override int RequiredArguments => 1;

    /// <inheritdoc />
    protected override int Run(DiagnosticContext context, DiagnosticArguments arguments)
    {
        var game = context.Install;
        // Lists the game's files under a folder (data/hd/ui/fonts...).
        foreach (var file in game.Files.EnumerateFiles(arguments.At(0)!))
            context.Output.WriteLine(file);
        return 0;
    }
}

/// <summary><c>d2dotnet data columns &lt;table&gt;</c> (was D2_COLUMNS).</summary>
public sealed class ColumnsCommand : OfflineCommand
{
    /// <inheritdoc />
    public override string Name => "data columns";

    /// <inheritdoc />
    public override string Usage => "<table>: the columns of a table of the game's data (levels, skills...)";

    /// <inheritdoc />
    protected override int RequiredArguments => 1;

    /// <inheritdoc />
    protected override int Run(DiagnosticContext context, DiagnosticArguments arguments)
    {
        context.Output.WriteLine(string.Join(", ", context.Install.Data.GetRequiredTable(arguments.At(0)!).Columns));
        return 0;
    }
}

/// <summary><c>d2dotnet data rows &lt;table:col1,col2,...&gt;</c> (was D2_ROWS).</summary>
public sealed class RowsCommand : OfflineCommand
{
    /// <inheritdoc />
    public override string Name => "data rows";

    /// <inheritdoc />
    public override string Usage => "<table:col1,col2,...>: those columns of every row (rows whose second and later columns are all empty skipped)";

    /// <inheritdoc />
    protected override int RequiredArguments => 1;

    /// <inheritdoc />
    protected override int Run(DiagnosticContext context, DiagnosticArguments arguments)
    {
        // "table:col1,col2,...": those columns of every row (rows whose second and later columns are all empty skipped).
        var parts = arguments.At(0)!.Split(':');
        if (parts.Length < 2)
        {
            context.Error.WriteLine($"Usage: d2dotnet {Name} {Usage}");
            return 1;
        }

        var columns = parts[1].Split(',');
        foreach (var row in context.Install.Data.GetRequiredTable(parts[0]).Rows)
        {
            var values = columns.Select(c => row[c]).ToArray();
            if (values.Skip(1).Any(v => v.Length > 0 && v != "0"))
                context.Output.WriteLine(string.Join("	", values));
        }

        return 0;
    }
}

/// <summary><c>d2dotnet data types</c> (was D2_TYPES=1).</summary>
public sealed class TypesCommand : OfflineCommand
{
    /// <inheritdoc />
    public override string Name => "data types";

    /// <inheritdoc />
    public override string Usage => ": the item types that have a class (code=class)";

    /// <inheritdoc />
    protected override int Run(DiagnosticContext context, DiagnosticArguments arguments)
    {
        context.Output.WriteLine(string.Join(", ", context.Install.Data.ItemTypes.Where(t => t.Class.Length > 0).Select(t => $"{t.Code}={t.Class}")));
        return 0;
    }
}

/// <summary><c>d2dotnet data strings &lt;text&gt;</c>: the game's strings whose key or English text holds the text.</summary>
public sealed class StringsCommand : OfflineCommand
{
    /// <inheritdoc />
    public override string Name => "data strings";

    /// <inheritdoc />
    public override string Usage => "<text>: the game's strings (data/local/lng/strings) whose key or English text holds the text";

    /// <inheritdoc />
    protected override int RequiredArguments => 1;

    /// <inheritdoc />
    protected override int Run(DiagnosticContext context, DiagnosticArguments arguments)
    {
        var game = context.Install;
        var text = arguments.At(0)!;
        foreach (var file in game.Files.EnumerateFiles("data/local/lng/strings").Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
        {
            var bytes = game.Files.ReadFile(file)!;
            // (The files begin with a byte order mark.)
            var start = bytes.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0;
            using var json = System.Text.Json.JsonDocument.Parse(bytes.AsMemory(start), new System.Text.Json.JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = System.Text.Json.JsonCommentHandling.Skip });
            foreach (var entry in json.RootElement.EnumerateArray())
            {
                var key = entry.TryGetProperty("Key", out var k) ? k.GetString() ?? "" : "";
                var english = entry.TryGetProperty("enUS", out var e) ? e.GetString() ?? "" : "";
                if (key.Contains(text, StringComparison.OrdinalIgnoreCase) || english.Contains(text, StringComparison.OrdinalIgnoreCase))
                    context.Output.WriteLine($"{file}: {key} = {english.ReplaceLineEndings(" | ")}");
            }
        }

        return 0;
    }
}
