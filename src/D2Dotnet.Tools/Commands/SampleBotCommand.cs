// The commands that play the game, as the tool runs them (stage 67 of docs/architecture.md): `d2dotnet run ...` and the
// raw probes of `d2dotnet re ...` that send input. Until stage 69 only the SampleBot can make what they play with (the
// GameAgent and the steps under it are built round its bot), so the tool starts the SampleBot with the command as its
// D2_RUN script and waits for it, its output on this console and its exit code the command's. The tool itself sends the
// game nothing: the SampleBot it starts sends the input under its own single-instance lock, and refuses beside another
// bot in the SampleBot's words, so the tool takes no lock for them.
using System.Diagnostics;

namespace D2Dotnet.Tools.Commands;

/// <summary>Starts the SampleBot with a script and waits for it.</summary>
public interface ISampleBotLauncher
{
    /// <summary>
    /// Runs the SampleBot at <paramref name="executable"/> on the game in <paramref name="installPath"/> with
    /// <paramref name="script"/> as its D2_RUN; its exit code.
    /// </summary>
    Task<int> RunAsync(string executable, string installPath, string script, CancellationToken cancellationToken = default);
}

/// <summary>Starts the SampleBot as a child process on this console (its output is the tool's) and waits for its exit.</summary>
public sealed class ProcessSampleBotLauncher : ISampleBotLauncher
{
    /// <inheritdoc />
    public async Task<int> RunAsync(string executable, string installPath, string script, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(executable);
        ArgumentNullException.ThrowIfNull(installPath);
        ArgumentNullException.ThrowIfNull(script);
        var start = new ProcessStartInfo(executable) { UseShellExecute = false };
        // The game's folder is the SampleBot's first word that is no flag (BotOptions.Arguments).
        start.ArgumentList.Add(installPath);
        start.Environment["D2_RUN"] = script;
        using var bot = Process.Start(start) ?? throw new InvalidOperationException($"{executable} did not start.");
        // (Ctrl+C reaches the SampleBot on this console too, and stops its run with its own exit code: the tool waits for
        // that rather than leave it running, so the token is not handed to the wait.)
        await bot.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        return bot.ExitCode;
    }
}

/// <summary>Where the SampleBot's executable is.</summary>
public static class SampleBotLocator
{
    /// <summary>The executable's file name.</summary>
    public const string FileName = "SampleBot.exe";

    /// <summary>
    /// The SampleBot: <paramref name="given"/> when given (<c>--bot</c>); else beside the tool; else the newest build of
    /// the repository the tool was built in (<c>src/SampleBot/bin/&lt;configuration&gt;/net10.0-windows</c> of a folder
    /// above the tool). Null when none is found.
    /// </summary>
    public static string? Find(string? given, string toolFolder)
    {
        ArgumentNullException.ThrowIfNull(toolFolder);
        if (given is { Length: > 0 })
            return File.Exists(given) ? Path.GetFullPath(given) : null;
        var beside = Path.Combine(toolFolder, FileName);
        if (File.Exists(beside))
            return beside;
        for (var folder = new DirectoryInfo(toolFolder); folder is not null; folder = folder.Parent)
        {
            var bin = Path.Combine(folder.FullName, "src", "SampleBot", "bin");
            if (!Directory.Exists(bin))
                continue;
            var built = Directory.EnumerateDirectories(bin)
                .Select(configuration => Path.Combine(configuration, "net10.0-windows", FileName))
                .Where(File.Exists)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
            if (built is not null)
                return built;
        }

        return null;
    }
}

/// <summary>
/// A command that plays the game, run by the SampleBot (see the file's head): the tool's <c>d2dotnet run ...</c> and the
/// input-sending <c>d2dotnet re ...</c>. <c>--bot &lt;SampleBot.exe&gt;</c> says where the SampleBot is.
/// </summary>
public sealed class SampleBotCommand : IDiagnosticCommand
{
    /// <summary>The option naming the SampleBot's executable.</summary>
    public const string BotOption = "bot";

    private readonly ISampleBotLauncher _launcher;
    private readonly string _toolFolder;

    /// <summary>The command <paramref name="name"/>, which the SampleBot runs.</summary>
    /// <param name="name">The command's words (<c>"run goto"</c>).</param>
    /// <param name="usage">What it does, with its arguments.</param>
    /// <param name="launcher">Starts the SampleBot (null: as a child process).</param>
    /// <param name="toolFolder">Where the tool is, to find the SampleBot from (null: the tool's own folder).</param>
    public SampleBotCommand(string name, string usage, ISampleBotLauncher? launcher = null, string? toolFolder = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(usage);
        (Name, Usage) = (name, usage);
        _launcher = launcher ?? new ProcessSampleBotLauncher();
        _toolFolder = toolFolder ?? AppContext.BaseDirectory;
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public string Usage { get; }

    /// <inheritdoc />
    /// <remarks>False: the tool sends nothing; the SampleBot it starts sends the input under its own lock.</remarks>
    public bool SendsInput => false;

    /// <summary>
    /// The script the SampleBot is given for this command and <paramref name="arguments"/>: the command's words, its
    /// positional arguments, then its options as <c>--name=value</c> (but <c>--install</c> and <c>--bot</c>, the tool's),
    /// one a line, so an argument may hold spaces (<see cref="GameCommandRunner.Words"/>).
    /// </summary>
    public string Script(DiagnosticArguments arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var options = arguments.OptionNames
            .Where(o => !string.Equals(o, DiagnosticCommandRunner.InstallOption, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(o, BotOption, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .Select(o => $"--{o}={arguments.Option(o)}");
        return string.Join('\n', Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Concat(arguments.Positional).Concat(options));
    }

    /// <inheritdoc />
    public Task<int> RunAsync(DiagnosticContext context, DiagnosticArguments arguments, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(arguments);
        if (SampleBotLocator.Find(arguments.Option(BotOption), _toolFolder) is not { } executable)
        {
            context.Error.WriteLine($"The SampleBot was not found (it plays `d2dotnet {Name}`): build it, or give --{BotOption} <path to {SampleBotLocator.FileName}>.");
            return Task.FromResult(1);
        }

        return _launcher.RunAsync(executable, context.InstallPath, Script(arguments), cancellationToken);
    }
}

/// <summary>
/// The commands that play the game but are still the SampleBot's own (stage 67 of docs/architecture.md): their bodies use
/// its bot (its keys, panels, clicks and screenshots) beyond what the GameAgent offers, so they stay in the SampleBot,
/// named here so the tool can start them, until stage 69 deletes the probes left there. The SampleBot's hosted commands
/// are exactly these (a test holds them together).
/// </summary>
public static class SampleBotCommands
{
    /// <summary>The SampleBot's own commands, by name, with their usage.</summary>
    public static IReadOnlyList<(string Name, string Usage)> Hosted { get; } =
    [
        ("run orifice", ": to the true tomb, the Horadric Orifice used: the widgets it opens, screenshots with the staff held"),
        ("re move", "<x,y;x,y...> [--tele]: force-moves (or teleports) to each point in turn, where she ends up, a screenshot"),
        ("re moves", ": a force move 6 subtiles each way, where she ends up"),
        ("re telerange", "[--pixels 250,330,...] [--directions up,left,...]: how far one Teleport reaches each way on screen"),
        ("re tp", ": a town portal opened and stepped through, timed"),
        ("re trapdoor", ": the nearest opened trap door clicked through the game's memory, where she is after"),
        ("re enter", "<Area> [--step dx,dy]: the level's exit to the area entered, where she is after"),
        ("re hovercast", ": the hover override's proof: the nearest monster held as hovered, casts aimed the other way"),
        ("re recover", ": to town, the quest items lying there picked up"),
        ("re press", "<hex,hex...>: keys pressed with the cursor on her, what the game shows after"),
        ("re hire", "<option>: the hireling NPC's menu, its option chosen, what it opens"),
        ("re emptycube", ": everything taken out of the Horadric Cube"),
        ("re potstat", "[--column n] [--twice]: her healing stats every 400 ms round a potion from the belt"),
        ("re potscan", "[--column n]: the memory round her that shrinks or grows as a healing potion works"),
        ("re potlists", "[--column n]: her chain of stat lists before and after a healing potion"),
        ("re states", ": her stat block before and after an antidote (where the state flags are)"),
        ("re players", ": the players the game lists, by the stash, with their bytes, and a screenshot"),
        ("re inv", "[--tables n]: what she carries, the item units, and the inventory's screenshot"),
        ("re stashtabs", ": the gems and runes tabs: the stacks read, one gem taken out"),
        ("re bind", ": the skills bound to keys (bound first as the bot binds them), her skills and waypoints"),
    ];
}
