namespace D2Dotnet.Tools;

/// <summary>
/// Picks the game command a script names (stage 67 of the architecture's migration): the SampleBot's D2_RUN, which
/// <c>d2dotnet run ...</c> and <c>d2dotnet re ...</c> set when they start it. The words are split at line breaks when
/// there are any (as the tool passes them, so an argument may hold spaces), else at spaces (as a person types
/// <c>D2_RUN="act 2"</c>); words that start with neither <c>run</c> nor <c>re</c> are a <c>run</c> command, as D2_RUN's
/// scripts of stage 59 were.
/// </summary>
public sealed class GameCommandRunner
{
    /// <summary>The old scripts' list of commands, said when a script names none.</summary>
    public const string ScriptCommands =
        "act N, quest <QuestId>, travel <AreaId>, talk <MonsterId>, kill <MonsterId>, town, runeword best, runeword <name> [mercenary], game";

    private readonly IReadOnlyList<IGameCommand> _commands;

    /// <summary>A runner of <paramref name="commands"/>.</summary>
    public GameCommandRunner(IEnumerable<IGameCommand> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        _commands = commands.ToList();
        CommandNames.RefuseDuplicates(_commands.Select(c => c.Name), nameof(commands));
    }

    /// <summary>The commands.</summary>
    public IReadOnlyList<IGameCommand> Commands => _commands;

    /// <summary>The words of <paramref name="script"/>, a <c>run</c> command's when it names no group.</summary>
    public static IReadOnlyList<string> Words(string script)
    {
        ArgumentNullException.ThrowIfNull(script);
        var words = script.Contains('\n', StringComparison.Ordinal)
            ? script.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : script.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return words.Length > 0 && words[0] is not ("run" or "re") ? ["run", .. words] : words;
    }

    /// <summary>The command <paramref name="script"/> names and its arguments; null when it names none.</summary>
    public (IGameCommand Command, DiagnosticArguments Arguments)? Find(string script)
    {
        var words = Words(script);
        if (CommandNames.Find(_commands, c => c.Name, words) is not var (command, taken))
            return null;
        return (command, DiagnosticArguments.Parse(words.Skip(taken).ToList()));
    }

    /// <summary>What to say when <paramref name="script"/> names no command (the old scripts' words, then every command).</summary>
    public string NoSuchCommand(string script) =>
        $"D2_RUN: \"{script.Replace('\n', ' ')}\" is no command ({ScriptCommands}; or one of: {string.Join(", ", _commands.Select(c => c.Name).Order(StringComparer.Ordinal))}).";

    /// <summary>
    /// What to say when <paramref name="script"/> names no command and the normal run is played instead (an exit made the
    /// supervisor start the bot 30 times in six minutes, 15 December 2026, for "Act4TerrorsEnd" in place of "quest
    /// Act4TerrorsEnd"): the commands, the quest it may have meant, and that the normal run follows.
    /// </summary>
    public string RefusedForTheNormalRun(string script)
    {
        ArgumentNullException.ThrowIfNull(script);
        var meant = Enum.TryParse<QuestId>(script.Trim(), ignoreCase: true, out var quest) && Enum.IsDefined(quest) ? $" Meant: \"quest {quest}\"?" : "";
        return $"{NoSuchCommand(script)}{meant} Playing the normal run instead.";
    }
}
