namespace D2Dotnet.Automation.Tests.DiagnosticTools;

using D2Dotnet.Automation.Tests.Architecture;
using D2Dotnet.Tools;
using D2Dotnet.Tools.Commands;

/// <summary>
/// The diagnostic commands of stage 66 (.claude/rules/design.md): the <c>d2dotnet</c> tool picks a command by its words,
/// takes the single-instance lock exactly when the command sends input, and holds the SampleBot's offline probes and
/// read-only live ones, which the SampleBot no longer reads from the environment.
/// </summary>
public sealed class DiagnosticToolsTests
{
    // A command that records its runs (and what it was given) and returns its exit code.
    private sealed class FakeCommand(string name, bool sendsInput, int exitCode = 0) : IDiagnosticCommand
    {
        public string Name => name;

        public string Usage => "a fake";

        public bool SendsInput => sendsInput;

        public List<(DiagnosticContext Context, DiagnosticArguments Arguments)> Runs { get; } = [];

        public Task<int> RunAsync(DiagnosticContext context, DiagnosticArguments arguments, CancellationToken cancellationToken = default)
        {
            Runs.Add((context, arguments));
            return Task.FromResult(exitCode);
        }
    }

    // A lock that is free or held by another, and counts the takes.
    private sealed class FakeLock(bool free) : ISingleInstanceLock
    {
        public int Taken { get; private set; }

        public int Released { get; private set; }

        public IDisposable? TryAcquire()
        {
            Taken++;
            return free ? new Release(this) : null;
        }

        private sealed class Release(FakeLock owner) : IDisposable
        {
            public void Dispose() => owner.Released++;
        }
    }

    private static DiagnosticContext NewContext(string? install) =>
        new(TextWriter.Null, TextWriter.Null, install ?? @"Z:\no game here", new D2Dotnet.Automation.Persistence.DataFolder(Path.GetTempPath()));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_lock_is_taken_exactly_when_the_command_sends_input(bool sendsInput)
    {
        var command = new FakeCommand("run thing", sendsInput);
        var singleInstance = new FakeLock(free: true);
        var runner = new DiagnosticCommandRunner([command], singleInstance);

        var code = await runner.RunAsync(["run", "thing"], NewContext, TextWriter.Null);

        Assert.Equal(0, code);
        Assert.Single(command.Runs);
        Assert.Equal(sendsInput ? 1 : 0, singleInstance.Taken);
        Assert.Equal(sendsInput ? 1 : 0, singleInstance.Released);
    }

    [Fact]
    public async Task A_command_that_sends_input_does_not_run_beside_a_bot()
    {
        var command = new FakeCommand("run thing", sendsInput: true);
        var runner = new DiagnosticCommandRunner([command], new FakeLock(free: false));
        var output = new StringWriter();

        var code = await runner.RunAsync(["run", "thing"], NewContext, output);

        Assert.Equal(1, code);
        Assert.Empty(command.Runs);
        Assert.Contains("Another SampleBot is running", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_read_only_command_runs_beside_a_bot()
    {
        var command = new FakeCommand("probe thing", sendsInput: false, exitCode: 0);
        var singleInstance = new FakeLock(free: false);
        var runner = new DiagnosticCommandRunner([command], singleInstance);

        var code = await runner.RunAsync(["probe", "thing"], NewContext, TextWriter.Null);

        Assert.Equal(0, code);
        Assert.Single(command.Runs);
        Assert.Equal(0, singleInstance.Taken);
    }

    [Fact]
    public async Task The_longest_name_the_words_spell_is_run_with_the_rest_as_its_arguments()
    {
        var act = new FakeCommand("map act", sendsInput: false);
        var act2 = new FakeCommand("map act2", sendsInput: false);
        var runner = new DiagnosticCommandRunner([act, act2], new FakeLock(free: true));

        await runner.RunAsync(["MAP", "act2", "3CF40E7A", "--seed", "12", "--install", @"D:\D2R"], NewContext, TextWriter.Null);

        Assert.Empty(act.Runs);
        var (context, arguments) = Assert.Single(act2.Runs);
        Assert.Equal(["3CF40E7A"], arguments.Positional);
        Assert.Equal("12", arguments.Option("seed"));
        Assert.Equal(@"D:\D2R", context.InstallPath);
    }

    [Fact]
    public async Task No_such_command_lists_the_commands()
    {
        var runner = new DiagnosticCommandRunner([new FakeCommand("probe thing", false), new FakeCommand("run thing", true)], new FakeLock(free: true));
        var output = new StringWriter();

        Assert.Equal(1, await runner.RunAsync(["probe", "nothing"], NewContext, output));
        Assert.Equal(0, await runner.RunAsync(["help"], NewContext, TextWriter.Null));
        Assert.Contains("probe thing", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("run thing", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("sends input", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Two_commands_of_one_name_are_refused() =>
        Assert.Throws<ArgumentException>(() => new DiagnosticCommandRunner(
            [new FakeCommand("probe thing", false), new FakeCommand("Probe Thing", false)], new FakeLock(free: true)));

    [Fact]
    public async Task A_missing_argument_shows_the_usage_without_opening_the_game()
    {
        var runner = new DiagnosticCommandRunner(DiagnosticCommands.All(), new FakeLock(free: true));
        var error = new StringWriter();

        // (The install is never opened: the context's folder does not exist, and opening it would throw.)
        var code = await runner.RunAsync(["data", "rows"], _ => new DiagnosticContext(TextWriter.Null, error, @"Z:\no game here"), TextWriter.Null);

        Assert.Equal(1, code);
        Assert.Contains("Usage: d2dotnet data rows", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Arguments_are_positional_words_and_options()
    {
        var arguments = DiagnosticArguments.Parse(["10,20", "--block-row", "1,5,30", "--seed=ABC", "--stats", "--scan", "3", "last"]);

        Assert.Equal(["10,20", "last"], arguments.Positional);
        Assert.Equal("1,5,30", arguments.Option("block-row"));
        Assert.Equal("ABC", arguments.Option("seed"));
        Assert.True(arguments.Flag("stats"));
        Assert.Equal("3", arguments.Option("scan"));
        Assert.False(arguments.Flag("missing"));
        Assert.Null(arguments.At(5));
    }

    [Fact]
    public void A_switch_never_takes_the_next_word()
    {
        var arguments = DiagnosticArguments.Parse(["--stats", "word"], new HashSet<string> { "stats" });

        Assert.True(arguments.Flag("stats"));
        Assert.Equal(["word"], arguments.Positional);
    }

    [Fact]
    public void The_mutex_lets_one_holder_in_at_a_time()
    {
        var singleInstance = new MutexSingleInstanceLock($@"Local\D2Dotnet.Tests.{Guid.NewGuid():N}");

        using (var first = singleInstance.TryAcquire())
        {
            Assert.NotNull(first);
            Assert.Null(singleInstance.TryAcquire());
        }

        using var again = singleInstance.TryAcquire();
        Assert.NotNull(again);
        Assert.Equal(@"Local\D2Dotnet.SampleBot", MutexSingleInstanceLock.SampleBotName);
    }

    // The probes of stage 66, by the SampleBot's variable they replace.
    public static TheoryData<string, string> Moved => new()
    {
        { "D2_LAYOUT", "data layout" },
        { "D2_FILES", "data files" },
        { "D2_COLUMNS", "data columns" },
        { "D2_ROWS", "data rows" },
        { "D2_TYPES", "data types" },
        { "D2_ACTMAP", "map act" },
        { "D2_LEVELMAP", "map level" },
        { "D2_ROOMS", "map rooms" },
        { "D2_RAW", "map raw" },
        { "D2_PRESETS", "map presets" },
        { "D2_ACT2", "map act2" },
        { "D2_STATS", "probe stats" },
        { "D2_KEYS", "probe keys" },
        { "D2_GEAR", "probe gear" },
        { "D2_RUNEWORDS", "probe runewords" },
        { "D2_PATH", "probe path" },
        { "D2_NEAR", "probe near" },
        { "D2_FLAGS", "probe flags" },
        { "D2_SOCKETS", "probe sockets" },
    };

    [Theory]
    [MemberData(nameof(Moved))]
    public void Each_moved_probe_is_a_read_only_command_the_SampleBot_no_longer_reads(string variable, string name)
    {
        var command = Assert.Single(DiagnosticCommands.All(), c => c.Name == name);
        Assert.False(command.SendsInput);
        Assert.Equal(name.StartsWith("probe", StringComparison.Ordinal), command is LiveProbeCommand);
        Assert.Equal(!name.StartsWith("probe", StringComparison.Ordinal), command is OfflineCommand);

        var reads = ArchitectureRule.SourcesOf("SampleBot")
            .Where(f => File.ReadAllText(f).Contains($"GetEnvironmentVariable(\"{variable}\")", StringComparison.Ordinal))
            .Select(ArchitectureRule.Shown);
        Assert.Empty(reads);
    }

    [Fact]
    public void The_commands_have_distinct_names_and_none_of_stage_66_sends_input()
    {
        // (Stage 67 added the `re` and `run` groups: GameCommandsTests.)
        var all = DiagnosticCommands.All().Where(c => c.Name.Split(' ')[0] is "data" or "map" or "probe").ToList();
        Assert.Equal(24, all.Count); // (probe flight: where a missile goes; probe shop and probe life: 90f32b6; data strings: 8131515; probe widgets: 97a6c945)
        Assert.Equal(all.Count, all.Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(all, c => Assert.False(c.SendsInput));
        Assert.All(all, c => Assert.False(string.IsNullOrWhiteSpace(c.Usage)));
    }
}
