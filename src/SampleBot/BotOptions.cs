using D2Dotnet;
using D2Dotnet.Game;
using System.Collections.Frozen;

/// <summary>
/// The SampleBot's options, bound from the host's configuration section <see cref="Section"/>. The command line keeps its
/// old names (the flags below, and the game's folder as the first word that is no flag); <see cref="Arguments"/> turns them
/// into configuration, as <c>AddCommandLine</c> alone would take the word after a flag for its value (<c>--plan --trail</c>
/// set Plan to "--trail"). D2_RUN and D2_HANG come in through <see cref="FromEnvironment"/>.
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

    /// <summary><c>--spend-points</c>: spends the unspent stat and skill points by the class's build, and stops.</summary>
    public bool SpendPoints { get; set; }

    /// <summary><c>--new-game</c>: saves and exits, and starts a new game with the same character.</summary>
    public bool NewGame { get; set; }

    /// <summary><c>--screenshot</c>: saves a picture of the game window.</summary>
    public bool Screenshot { get; set; }

    /// <summary><c>--town</c>: goes to town and does the town chores.</summary>
    public bool Town { get; set; }

    /// <summary><c>--trail</c>: a screenshot every <see cref="TrailSeconds"/> and at each key moment.</summary>
    public bool Trail { get; set; }

    /// <summary>How often the trail takes a screenshot, in seconds.</summary>
    public int TrailSeconds { get; set; } = 3;

    /// <summary><c>--quest-log</c>: pictures the quest log, and stops.</summary>
    public bool QuestLog { get; set; }

    /// <summary><c>--record</c>: writes down what the bot reads and the input it sends, as JSON lines for replaying in tests.</summary>
    public bool Record { get; set; }

    /// <summary><c>--hell-respec</c>: the Sorceress reset for good to Frozen Orb and Fire Ball at Hell's Den of Evil; kept on from then.</summary>
    public bool HellRespec { get; set; }

    /// <summary><c>--this-difficulty-only</c>: every quest of the difficulty the character plays, then stops, not on to the next difficulty.</summary>
    public bool ThisDifficultyOnly { get; set; }

    /// <summary><c>--allow-sleep</c>: the computer and its screen may sleep from the start, until Insert is pressed (<see cref="D2Dotnet.Automation.Windows.KeepAwake"/>).</summary>
    public bool AllowSleep { get; set; }

    /// <summary><c>--character=&lt;name&gt;</c>: plays the offline character of that name (the one played last when not given).</summary>
    public string? Character { get; set; }

    /// <summary><c>--new-class=&lt;class&gt;</c>: with <c>--character</c>, makes them as a new offline character of that class when there is no save of their name.</summary>
    public CharacterClass? NewClass { get; set; }

    /// <summary><c>--difficulty=&lt;difficulty&gt;</c>: the difficulty the run starts on, a game on another one left for it (the one played last when not given).</summary>
    public Difficulty? Difficulty { get; set; }

    /// <summary><c>--last=&lt;quests&gt;</c>: the quests of these names, divided by commas, are done after all the others.</summary>
    public string? Last { get; set; }

    /// <summary>D2_RUN: a script or a command of <c>d2dotnet run</c> ("act 2", "run goto ..."), or null.</summary>
    public string? Run { get; set; }

    /// <summary>D2_HANG: seconds the bot stands sending and logging nothing before it plays, or null.</summary>
    public int? HangSeconds { get; set; }

    // Each flag is its option's name in kebab case (HellRespec: --hell-respec); the valued ones are given as --character=Name.
    private static readonly FrozenDictionary<string, string> Flags = Kebab(nameof(Plan), nameof(SpendPoints), nameof(NewGame), nameof(Screenshot),
        nameof(Town), nameof(Trail), nameof(QuestLog), nameof(Record), nameof(HellRespec), nameof(ThisDifficultyOnly), nameof(AllowSleep));

    private static readonly FrozenDictionary<string, string> Valued = Kebab(nameof(Character), nameof(NewClass), nameof(Difficulty), nameof(Last));

    private static FrozenDictionary<string, string> Kebab(params string[] names) => names.ToFrozenDictionary(
        n => "--" + string.Concat(n.Select((c, i) => char.IsUpper(c) && i > 0 ? $"-{char.ToLowerInvariant(c)}" : $"{char.ToLowerInvariant(c)}")), StringComparer.Ordinal);

    private const string InstallSwitch = "--install";

    /// <summary>The switch mappings of <c>AddCommandLine</c>: each flag to its key in <see cref="Section"/> (made anew: it takes a mutable one).</summary>
    public static IDictionary<string, string> Switches =>
        Flags.Concat(Valued).Append(new(InstallSwitch, nameof(InstallPath)))
            .ToDictionary(f => f.Key, f => $"{Section}:{f.Value}", StringComparer.Ordinal);

    /// <summary>
    /// The command line as <c>AddCommandLine</c> takes it with <see cref="Switches"/>: each flag as <c>--flag=true</c>, the
    /// first word that is no flag as <c>--install=&lt;folder&gt;</c>; any other word is left out.
    /// </summary>
    public static string[] Arguments(IEnumerable<string> args)
    {
        var arguments = new List<string>();
        var install = false;
        foreach (var arg in args)
        {
            if (arg.Split('=')[0] is var flag && Valued.ContainsKey(flag) && arg.Length > flag.Length)
                arguments.Add(arg);
            else if (Flags.ContainsKey(arg))
                arguments.Add($"{arg}=true");
            else if (!install && !arg.StartsWith("--", StringComparison.Ordinal))
            {
                arguments.Add($"{InstallSwitch}={arg}");
                install = true;
            }
        }

        return [.. arguments];
    }

    /// <summary>The environment's D2_RUN (a script, when not empty) and D2_HANG (seconds, when a whole number) as configuration.</summary>
    public static IEnumerable<KeyValuePair<string, string?>> FromEnvironment(Func<string, string?> variable)
    {
        ArgumentNullException.ThrowIfNull(variable);
        if (variable("D2_RUN") is { Length: > 0 } run)
            yield return new($"{Section}:{nameof(Run)}", run);
        if (variable("D2_HANG") is { Length: > 0 } hang && int.TryParse(hang, out var seconds))
            yield return new($"{Section}:{nameof(HangSeconds)}", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
