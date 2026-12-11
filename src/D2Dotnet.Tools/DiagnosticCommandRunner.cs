namespace D2Dotnet.Tools;

/// <summary>
/// Picks the command the words name (the longest name that the first words spell), parses the rest as its arguments,
/// and runs it. The single-instance lock is taken exactly when the command sends input (stage 66 of
/// docs/architecture.md): a read-only look runs beside a playing bot, a command that sends input never does.
/// </summary>
public sealed class DiagnosticCommandRunner
{
    /// <summary>The option naming the game's folder, which every command takes.</summary>
    public const string InstallOption = "install";

    private readonly IReadOnlyList<IDiagnosticCommand> _commands;
    private readonly ISingleInstanceLock _lock;

    /// <summary>A runner of <paramref name="commands"/>, the lock <paramref name="singleInstance"/> taken for those that send input.</summary>
    public DiagnosticCommandRunner(IEnumerable<IDiagnosticCommand> commands, ISingleInstanceLock singleInstance)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(singleInstance);
        _commands = commands.ToList();
        _lock = singleInstance;
        foreach (var name in _commands.GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            throw new ArgumentException($"Two commands are named \"{name.Key}\".", nameof(commands));
    }

    /// <summary>The commands, by name.</summary>
    public IReadOnlyList<IDiagnosticCommand> Commands => _commands;

    /// <summary>The command the first words name (the longest such name), and how many words its name took; null if none.</summary>
    public (IDiagnosticCommand Command, int Words)? Find(IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(words);
        return _commands
            .Select(c => (Command: c, Words: c.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries)))
            .Where(c => c.Words.Length <= words.Count
                        && c.Words.Select((w, i) => string.Equals(w, words[i], StringComparison.OrdinalIgnoreCase)).All(same => same))
            .OrderByDescending(c => c.Words.Length)
            .Select(c => ((IDiagnosticCommand, int)?)(c.Command, c.Words.Length))
            .FirstOrDefault();
    }

    /// <summary>
    /// Runs the command <paramref name="words"/> name; its exit code. With no such command, the commands are listed on
    /// <paramref name="output"/> (exit 1, or 0 when help was asked for).
    /// </summary>
    /// <param name="words">The command line.</param>
    /// <param name="newContext">Makes the command's context for the game's folder (null: the default one).</param>
    /// <param name="output">Where the help goes, and the refusal when the lock is taken.</param>
    /// <param name="cancellationToken">Stops the command.</param>
    public async Task<int> RunAsync(IReadOnlyList<string> words, Func<string?, DiagnosticContext> newContext, TextWriter output,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(newContext);
        ArgumentNullException.ThrowIfNull(output);
        if (Find(words) is not var (command, taken))
        {
            WriteHelp(output);
            return words.Count > 0 && words[0] is "help" or "--help" or "-h" ? 0 : 1;
        }

        var arguments = DiagnosticArguments.Parse(words.Skip(taken).ToList());
        // Two senders of input at once would fight over the cursor and the keys: one at a time, the SampleBot's lock. A
        // read-only command takes no lock, so it runs beside a playing bot.
        using var held = command.SendsInput ? _lock.TryAcquire() : null;
        if (command.SendsInput && held is null)
        {
            output.WriteLine("Another SampleBot is running; stop it first.");
            return 1;
        }

        using var context = newContext(arguments.Option(InstallOption));
        return await command.RunAsync(context, arguments, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Lists the commands and what each shows.</summary>
    public void WriteHelp(TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(output);
        output.WriteLine("Usage: d2dotnet <command> [arguments] [--install <game folder>]");
        foreach (var command in _commands.OrderBy(c => c.Name, StringComparer.Ordinal))
            output.WriteLine($"  {command.Name,-16} {command.Usage}{(command.SendsInput ? " (sends input: not beside a running bot)" : "")}");
    }
}
