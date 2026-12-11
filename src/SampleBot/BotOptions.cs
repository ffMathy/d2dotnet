/// <summary>
/// The SampleBot's options (stage 65 of docs/architecture.md, section 9), bound from the host's configuration section
/// <see cref="Section"/>. The command line keeps its old names (<c>--plan</c>, <c>--trail</c>, <c>--record</c>... and
/// the game's folder as the first word that is no flag); <see cref="Arguments"/> turns them into configuration, as
/// <c>AddCommandLine</c> alone would take the word after a flag for its value (<c>--plan --trail</c> set Plan to
/// "--trail"). The run's two environment variables (D2_RUN, D2_HANG) come in through <see cref="FromEnvironment"/>; the
/// probes' D2_* variables stay read where they are until the tools of stages 66 and 67 take them.
/// </summary>
internal sealed class BotOptions
{
    /// <summary>The configuration section the options are bound from.</summary>
    public const string Section = "Bot";

    /// <summary>Where the game is installed when the command line names no folder.</summary>
    public const string DefaultInstallPath = @"C:\Program Files (x86)\Diablo II Resurrected";

    /// <summary>The game's folder (the command line's first word that is no flag).</summary>
    public string InstallPath { get; set; } = DefaultInstallPath;

    /// <summary><c>--plan</c>: prints the quests the bot knows and their state, and sends no input.</summary>
    public bool Plan { get; set; }

    /// <summary><c>--check-input</c>: checks moving, clicking and casting from the Rogue Encampment or the Blood Moor.</summary>
    public bool CheckInput { get; set; }

    /// <summary><c>--spend-points</c>: spends the unspent stat and skill points by the class's build, and stops.</summary>
    public bool SpendPoints { get; set; }

    /// <summary><c>--probe-trade</c>: lists the goods of the shops.</summary>
    public bool ProbeTrade { get; set; }

    /// <summary><c>--new-game</c>: saves and exits, and starts a new game with the same character.</summary>
    public bool NewGame { get; set; }

    /// <summary><c>--test-character-selection</c>: leaves for the online character selection, to test it.</summary>
    public bool TestCharacterSelection { get; set; }

    /// <summary><c>--screenshot</c>: saves a picture of the game window.</summary>
    public bool Screenshot { get; set; }

    /// <summary><c>--town</c>: goes to town and does the town chores.</summary>
    public bool Town { get; set; }

    /// <summary><c>--walls</c>: prints the collision flags around the player.</summary>
    public bool Walls { get; set; }

    /// <summary><c>--trail</c>: a screenshot every <see cref="TrailSeconds"/> and at each key moment.</summary>
    public bool Trail { get; set; }

    /// <summary>How often the trail takes a screenshot, in seconds.</summary>
    public int TrailSeconds { get; set; } = 3;

    /// <summary><c>--quest-log</c>: pictures the quest log, and stops.</summary>
    public bool QuestLog { get; set; }

    /// <summary><c>--record</c>: writes down what the bot reads of the game and the input it sends.</summary>
    public bool Record { get; set; }

    /// <summary><c>--ui-flags</c>: prints the panel flags' non-zero bytes.</summary>
    public bool UiFlags { get; set; }

    /// <summary>D2_RUN: a script over the library's GameAgent ("act 2", "quest Den of Evil"...), or null.</summary>
    public string? Run { get; set; }

    /// <summary>D2_HANG: seconds the bot stands sending and logging nothing before it plays, or null.</summary>
    public int? HangSeconds { get; set; }

    // The flags of the command line, by their old names, and the option each sets.
    private static readonly Dictionary<string, string> Flags = new(StringComparer.Ordinal)
    {
        ["--plan"] = nameof(Plan),
        ["--check-input"] = nameof(CheckInput),
        ["--spend-points"] = nameof(SpendPoints),
        ["--probe-trade"] = nameof(ProbeTrade),
        ["--new-game"] = nameof(NewGame),
        ["--test-character-selection"] = nameof(TestCharacterSelection),
        ["--screenshot"] = nameof(Screenshot),
        ["--town"] = nameof(Town),
        ["--walls"] = nameof(Walls),
        ["--trail"] = nameof(Trail),
        ["--quest-log"] = nameof(QuestLog),
        ["--record"] = nameof(Record),
        ["--ui-flags"] = nameof(UiFlags),
    };

    private const string InstallSwitch = "--install";

    /// <summary>
    /// The switch mappings of <c>AddCommandLine</c>: each old flag (and <c>--install</c>, the game's folder) to its key
    /// in <see cref="Section"/>.
    /// </summary>
    public static IDictionary<string, string> Switches { get; } =
        Flags.Append(new(InstallSwitch, nameof(InstallPath)))
            .ToDictionary(f => f.Key, f => $"{Section}:{f.Value}", StringComparer.Ordinal);

    /// <summary>
    /// The command line as <c>AddCommandLine</c> takes it with <see cref="Switches"/>: each old flag as
    /// <c>--flag=true</c>, the first word that is no flag as <c>--install=&lt;folder&gt;</c>; any other word is left out,
    /// as the old parsing ignored it.
    /// </summary>
    public static string[] Arguments(IEnumerable<string> args)
    {
        var arguments = new List<string>();
        var install = false;
        foreach (var arg in args)
        {
            if (Flags.ContainsKey(arg))
                arguments.Add($"{arg}=true");
            else if (!install && !arg.StartsWith("--", StringComparison.Ordinal))
            {
                arguments.Add($"{InstallSwitch}={arg}");
                install = true;
            }
        }

        return [.. arguments];
    }

    /// <summary>
    /// The run's environment variables as configuration: D2_RUN (a script, when not empty) and D2_HANG (seconds, when a
    /// whole number; anything else was ignored before and still is).
    /// </summary>
    public static IEnumerable<KeyValuePair<string, string?>> FromEnvironment(Func<string, string?> variable)
    {
        ArgumentNullException.ThrowIfNull(variable);
        if (variable("D2_RUN") is { Length: > 0 } run)
            yield return new($"{Section}:{nameof(Run)}", run);
        if (variable("D2_HANG") is { Length: > 0 } hang && int.TryParse(hang, out var seconds))
            yield return new($"{Section}:{nameof(HangSeconds)}", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
