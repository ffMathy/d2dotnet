namespace D2Dotnet.Tools;

/// <summary>
/// One diagnostic of the <c>d2dotnet</c> tool (.claude/rules/design.md, stage 66): a look at the game's files, its
/// generated maps or the running game, run by its name's words (<c>d2dotnet probe stats</c>).
/// </summary>
public interface IDiagnosticCommand
{
    /// <summary>The command's words, a group and a name (<c>"data layout"</c>, <c>"probe gear"</c>).</summary>
    string Name { get; }

    /// <summary>What the command shows, with its arguments, for the tool's help.</summary>
    string Usage { get; }

    /// <summary>
    /// Whether the command sends the game input (keys, clicks, a hook). Only such a command takes the single-instance
    /// lock, so two of them, or one and the SampleBot, never fight over the game; a read-only look runs beside a
    /// playing bot.
    /// </summary>
    bool SendsInput { get; }

    /// <summary>Runs the command; its exit code (0 done, 1 failed or not possible now).</summary>
    Task<int> RunAsync(DiagnosticContext context, DiagnosticArguments arguments, CancellationToken cancellationToken = default);
}
