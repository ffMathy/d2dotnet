namespace D2Dotnet.Automation.Tests.DiagnosticTools;

using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Tests.Architecture;
using D2Dotnet.Data;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using D2Dotnet.Tools;
using D2Dotnet.Tools.Commands;

/// <summary>
/// The commands of stage 67 (.claude/rules/design.md): `d2dotnet run ...` on the GameAgent, the read-only raw probes of
/// `d2dotnet re ...`, and the commands that play the game, which the tool hands to the SampleBot as its D2_RUN; the
/// SampleBot no longer reads the probes' variables, and the probes that aimed by screen position are gone.
/// </summary>
public sealed class GameCommandsTests
{
    // A launcher that records what it was asked and returns its exit code.
    private sealed class FakeLauncher(int exitCode = 0) : ISampleBotLauncher
    {
        public List<(string Executable, string InstallPath, string Script)> Runs { get; } = [];

        public Task<int> RunAsync(string executable, string installPath, string script, CancellationToken cancellationToken = default)
        {
            Runs.Add((executable, installPath, script));
            return Task.FromResult(exitCode);
        }
    }

    // A lock held by another (a playing bot), which counts the takes.
    private sealed class HeldLock : ISingleInstanceLock
    {
        public int Taken { get; private set; }

        public IDisposable? TryAcquire()
        {
            Taken++;
            return null;
        }
    }

    // The game as the session's reader sees it: them, the monsters and what the character carries, from the fake bot.
    private sealed class FakeReads(Quests.FakeQuestBot bot) : IGameReadSource
    {
        public T Read<T>(string read) => (T)(read switch
        {
            "Save" => null,
            "MainPlayer" => bot.Player(),
            "Monsters" => (object)bot.ReadMonsters().ToList(),
            "Inventory" => new Inventory(),
            _ => throw new InvalidOperationException($"A read of {read}, which this fake does not hold."),
        })!;
    }

    private sealed class NoFiles : IGameFileProvider
    {
        public bool Exists(string path) => false;

        public byte[]? ReadFile(string path) => null;

        public IEnumerable<string> EnumerateFiles(string directory) => [];
    }

    private sealed class NoMemory : IProcessMemory
    {
        public uint ProcessId => 0;

        public nuint ModuleBaseAddress => 0;

        public uint ModuleSize => 0;

        public bool TryRead(nuint address, Span<byte> buffer) => throw new InvalidOperationException($"A read of the process at {address:X}.");

        public void Dispose()
        {
        }
    }

    // A session round the agent tests' rig: the fake bot's steps, the fake town's visit and retreat, the output written down.
    private sealed class Session
    {
        public Session(AreaId area)
        {
            Rig = new GameAgentFakes.Rig(area);
            Town = new GameAgentFakes.FakeTown(Rig.Bot);
            var data = new GameDatabase(new NoFiles());
            var reader = new GameReader(new GameProcess(new NoMemory()), data, default(GameOffsets)) { Source = new FakeReads(Rig.Bot) };
            var agent = Rig.AgentWith(Town);
            Value = new GameSession(agent, reader, Rig.Bot.Clock, GearEvaluator.FromProfiles(data, D2Dotnet.Automation.Characters.CharacterProfileProvider.Default),
                () => throw new InvalidOperationException("No grid in this test."), _ => null, Output, new EmptyServices());
        }

        public GameAgentFakes.Rig Rig { get; }

        public GameAgentFakes.FakeTown Town { get; }

        public StringWriter Output { get; } = new();

        public GameSession Value { get; }

        public Task<int> RunAsync(string script)
        {
            var (command, arguments) = new GameCommandRunner(GameCommands.All()).Find(script)!.Value;
            return command.RunAsync(Value, arguments);
        }

        private sealed class EmptyServices : IServiceProvider
        {
            public object? GetService(Type serviceType) => null;
        }
    }

    [Fact]
    public void A_script_without_a_group_is_a_run_command_and_line_breaks_keep_spaces_in_a_word()
    {
        Assert.Equal(["run", "act", "2"], GameCommandRunner.Words("act 2"));
        Assert.Equal(["run", "goto", "ColdPlains:5,5"], GameCommandRunner.Words("run goto ColdPlains:5,5"));
        Assert.Equal(["re", "move", "5,5;6,6", "--dump=C:\\a folder\\x.txt"], GameCommandRunner.Words("re\nmove\n5,5;6,6\n--dump=C:\\a folder\\x.txt"));
        Assert.Empty(GameCommandRunner.Words("  "));
    }

    [Fact]
    public void The_runner_finds_the_command_and_its_arguments_and_names_every_command_when_none_matches()
    {
        var runner = new GameCommandRunner(GameCommands.All());

        var (command, arguments) = runner.Find("goto ColdPlains:5000,6000 --via StonyField")!.Value;
        Assert.IsType<GotoCommand>(command);
        Assert.Equal(["ColdPlains:5000,6000"], arguments.Positional);
        Assert.Equal("StonyField", arguments.Option("via"));

        Assert.Null(runner.Find("dance"));
        Assert.Null(runner.Find("re move 5,5"));
        var said = runner.NoSuchCommand("dance");
        Assert.Contains("act N, quest <QuestId>", said, StringComparison.Ordinal);
        Assert.Contains("run goto", said, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => new GameCommandRunner([new GotoCommand(), new GotoCommand()]));
    }

    [Fact]
    public void The_scripts_run_as_the_bot_s_run_and_the_probes_at_once()
    {
        Assert.All(GameCommands.All(), c => Assert.Equal(c is AgentScriptCommand, c.IsRun));
        Assert.Equal(["run act", "run quest", "run level", "run travel", "run talk", "run kill", "run town", "run runeword", "run game"],
            GameCommands.All().Where(c => c.IsRun).Select(c => c.Name));
    }

    [Fact]
    public async Task Run_travel_travels_and_is_done_once_there()
    {
        var session = new Session(AreaId.RogueEncampment);

        Assert.Equal(0, await session.RunAsync("travel ColdPlains"));
        Assert.Equal(["TravelTo ColdPlains"], session.Rig.Bot.Calls);
    }

    [Theory]
    [InlineData("Act4TerrorsEnd", " Meant: \"quest Act4TerrorsEnd\"? Playing the normal run instead.")]
    [InlineData("act4terrorsend", " Meant: \"quest Act4TerrorsEnd\"? Playing the normal run instead.")]
    [InlineData("dance", " Playing the normal run instead.")]
    [InlineData("12345", " Playing the normal run instead.")]
    public void The_bot_s_wrong_words_name_the_quest_meant_and_the_normal_run_follows(string script, string ending)
    {
        var refused = new GameCommandRunner(GameCommands.All()).RefusedForTheNormalRun(script);
        Assert.StartsWith($"D2_RUN: \"{script}\" is no command (act N", refused, StringComparison.Ordinal);
        Assert.EndsWith(ending, refused, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_script_s_wrong_words_are_said_with_the_scripts_list_and_exit_2()
    {
        var session = new Session(AreaId.RogueEncampment);

        Assert.Equal(2, await session.RunAsync("act 7"));
        Assert.Contains("is no command (act N", session.Output.ToString(), StringComparison.Ordinal);
        Assert.Empty(session.Rig.Bot.Calls);
    }

    [Fact]
    public async Task Run_goto_goes_through_the_via_area_and_walks_up_to_the_point()
    {
        var session = new Session(AreaId.RogueEncampment);

        Assert.Equal(0, await session.RunAsync("goto ColdPlains:5000,6000 --via StonyField"));

        Assert.Equal(["TravelTo StonyField", "TravelTo ColdPlains", "WalkTo (5000, 6000) within 3"], session.Rig.Bot.Calls);
        Assert.Contains("in ColdPlains.", session.Output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_home_is_their_own_retreat()
    {
        var session = new Session(AreaId.BloodMoor);

        Assert.Equal(0, await session.RunAsync("home"));

        Assert.Equal(["portal home: A probe", "heal below 90"], session.Town.Calls);
    }

    [Fact]
    public async Task Run_chores_goes_to_town_and_visits_it_then_names_the_mercenary()
    {
        var session = new Session(AreaId.BloodMoor);

        Assert.Equal(0, await session.RunAsync("chores"));

        Assert.Equal(["TravelTo RogueEncampment"], session.Rig.Bot.Calls);
        Assert.Equal(["heal below 90", "visit Full"], session.Town.Calls);
        Assert.Contains("Mercenary: none", session.Output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_visit_someone_goes_to_their_town_and_up_to_them()
    {
        var session = new Session(AreaId.ColdPlains);
        session.Rig.Bot.MonsterPresets[MonsterId.Akara] = new Point(1100, 1050);

        // Akara is placed, not in sight: the character walks up to where the level places them, and says Akara is not in sight.
        Assert.Equal(1, await session.RunAsync("visit Akara"));

        Assert.Equal(["TravelTo RogueEncampment", "WalkTo (1100, 1050) within 5"], session.Rig.Bot.Calls);
        Assert.Contains("Akara not in sight", session.Output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_argument_shows_the_usage_and_takes_no_step()
    {
        var session = new Session(AreaId.RogueEncampment);

        Assert.Equal(1, await session.RunAsync("goto"));

        Assert.StartsWith("Usage: d2dotnet run goto <Area:x,y>", session.Output.ToString(), StringComparison.Ordinal);
        Assert.Empty(session.Rig.Bot.Calls);
    }

    [Fact]
    public void The_script_the_SampleBot_is_given_keeps_the_words_and_the_command_s_options_but_the_tool_s()
    {
        var command = new SampleBotCommand("re move", "a probe");
        var arguments = DiagnosticArguments.Parse(["5,5;6,6", "--tele", "--install", @"D:\Diablo II", "--bot", @"D:\bot\SampleBot.exe"]);

        var script = command.Script(arguments);

        Assert.Equal("re\nmove\n5,5;6,6\n--tele=true", script);
        var words = GameCommandRunner.Words(script);
        Assert.Equal(["re", "move"], words.Take(2));
        var again = DiagnosticArguments.Parse(words.Skip(2).ToList());
        Assert.Equal(["5,5;6,6"], again.Positional);
        Assert.True(again.Flag("tele"));
    }

    [Fact]
    public async Task A_game_command_starts_the_SampleBot_found_with_its_script_and_the_game_s_folder_beside_a_playing_bot()
    {
        var folder = Directory.CreateTempSubdirectory("d2dotnet-tool-").FullName;
        try
        {
            var bot = Path.Combine(folder, SampleBotLocator.FileName);
            await File.WriteAllTextAsync(bot, "");
            var launcher = new FakeLauncher(exitCode: 3);
            var held = new HeldLock();
            var runner = new DiagnosticCommandRunner(DiagnosticCommands.All(launcher, folder), held);
            var context = new DiagnosticContext(TextWriter.Null, TextWriter.Null, @"D:\Diablo II", new D2Dotnet.Automation.Diagnostics.DataFolder(folder));

            var exit = await runner.RunAsync(["run", "goto", "ColdPlains:5,5", "--via", "StonyField"], _ => context, TextWriter.Null);

            // The tool sends nothing, so it takes no lock: the SampleBot it starts takes its own.
            Assert.Equal(3, exit);
            Assert.Equal(0, held.Taken);
            var run = Assert.Single(launcher.Runs);
            Assert.Equal(bot, run.Executable);
            Assert.Equal(@"D:\Diablo II", run.InstallPath);
            Assert.Equal("run\ngoto\nColdPlains:5,5\n--via=StonyField", run.Script);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task No_SampleBot_found_is_said_and_nothing_is_started()
    {
        var launcher = new FakeLauncher();
        var error = new StringWriter();
        var command = new SampleBotCommand("run home", "a probe", launcher, Path.GetTempPath());
        using var context = new DiagnosticContext(TextWriter.Null, error, null, new D2Dotnet.Automation.Diagnostics.DataFolder(Path.GetTempPath()));

        var exit = await command.RunAsync(context, DiagnosticArguments.Parse(["--bot", @"Z:\no bot here\SampleBot.exe"]));

        Assert.Equal(1, exit);
        Assert.Empty(launcher.Runs);
        Assert.Contains("The SampleBot was not found", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_SampleBot_is_the_one_given_else_beside_the_tool_else_the_newest_build_of_the_repository()
    {
        var root = Directory.CreateTempSubdirectory("d2dotnet-repo-").FullName;
        try
        {
            var tool = Path.Combine(root, "src", "D2Dotnet.Tools", "bin", "Debug", "net10.0-windows");
            Directory.CreateDirectory(tool);
            Assert.Null(SampleBotLocator.Find(null, tool));

            string Built(string configuration, DateTime written)
            {
                var folder = Path.Combine(root, "src", "SampleBot", "bin", configuration, "net10.0-windows");
                Directory.CreateDirectory(folder);
                var exe = Path.Combine(folder, SampleBotLocator.FileName);
                File.WriteAllText(exe, "");
                File.SetLastWriteTimeUtc(exe, written);
                return exe;
            }

            Built("Debug", new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            var release = Built("Release", new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc));
            Assert.Equal(release, SampleBotLocator.Find(null, tool));

            var beside = Path.Combine(tool, SampleBotLocator.FileName);
            File.WriteAllText(beside, "");
            Assert.Equal(beside, SampleBotLocator.Find(null, tool));

            Assert.Equal(release, SampleBotLocator.Find(release, tool));
            Assert.Null(SampleBotLocator.Find(Path.Combine(root, "none.exe"), tool));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Every_command_that_plays_the_game_is_started_by_the_tool_and_none_of_the_tool_s_sends_input()
    {
        var all = DiagnosticCommands.All();
        var played = GameCommands.All().Select(c => c.Name).ToList();
        foreach (var name in played)
            Assert.IsType<SampleBotCommand>(Assert.Single(all, c => c.Name == name));
        Assert.Equal(24 + 11 + played.Count, all.Count); // (probe flight: where a missile goes; probe shop and probe life: 90f32b6; data strings: 8131515; probe widgets: 97a6c945)
        Assert.Equal(all.Count, all.Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(all, c => Assert.False(c.SendsInput));
        Assert.All(all, c => Assert.False(string.IsNullOrWhiteSpace(c.Usage)));
    }

    // The read-only raw probes, by the SampleBot's variable they replace.
    public static TheoryData<string, string> ReadOnly => new()
    {
        { "D2_UI_FLAGS", "re ui-flags" },
        { "D2_WARPS", "re warps" },
        { "D2_MERCS", "re mercs" },
        { "D2_CURSOR", "re cursor" },
        { "D2_QUESTS", "re quests" },
        { "D2_COLL", "re collision" },
        { "D2_LEVELS", "re levels" },
        { "D2_LEVELSCAN", "re level-rooms" },
        { "D2_ROOM2", "re room2" },
        { "D2_ROOM", "re room" },
    };

    [Theory]
    [MemberData(nameof(ReadOnly))]
    public void Each_read_only_raw_probe_is_a_live_look_of_the_tool_the_SampleBot_no_longer_reads(string variable, string name)
    {
        var command = Assert.Single(DiagnosticCommands.All(), c => c.Name == name);
        Assert.IsAssignableFrom<LiveProbeCommand>(command);
        Assert.Empty(SampleBotSourcesReading(variable));
    }

    [Fact]
    public void The_walls_and_ui_flags_flags_are_the_tool_s_re_walls_and_re_ui_flags()
    {
        Assert.IsType<WallsProbe>(Assert.Single(DiagnosticCommands.All(), c => c.Name == "re walls"));
    }

    // The probes that play the game, by the SampleBot's variable they replace.
    public static TheoryData<string, string> Played => new()
    {
        { "D2_GOTO", "run goto" },
        { "D2_VIA", "run goto" },
        { "D2_VISIT", "run visit" },
        { "D2_DUMP", "run visit" },
        { "D2_HOME", "run home" },
        { "D2_CHORES", "run chores" },
    };

    [Theory]
    [MemberData(nameof(Played))]
    public void Each_probe_that_plays_the_game_is_a_game_command_the_SampleBot_no_longer_reads_from_the_environment(string variable, string name)
    {
        Assert.Single(GameCommands.All(), c => c.Name == name);
        Assert.Empty(SampleBotSourcesReading(variable));
    }

    // The SampleBot's own probes that sent input (stage 67), deleted with the bot's probes at stage 69: no command of the
    // tool, none of the SampleBot, and no source reads their variables.
    [Theory]
    [InlineData("D2_ORIFICE", "run orifice")]
    [InlineData("D2_MOVE", "re move")]
    [InlineData("D2_TP", "re tp")]
    [InlineData("D2_HOVERCAST", "re hovercast")]
    [InlineData("D2_POTSTAT", "re potstat")]
    [InlineData("D2_BIND", "re bind")]
    public void The_SampleBot_s_own_probes_are_gone(string variable, string name)
    {
        Assert.Empty(SampleBotSourcesReading(variable));
        Assert.DoesNotContain(DiagnosticCommands.All(), c => c.Name == name);
        Assert.DoesNotContain(GameCommands.All(), c => c.Name == name);
    }

    [Theory]
    [InlineData("D2_HOVERCLICK", "hoverclick")]
    [InlineData("D2_CLICKWARP", "clickwarp")]
    [InlineData("D2_OPENDOOR", "opendoor")]
    [InlineData("D2_CLICKBOX", "clickbox")]
    [InlineData("D2_SWEEP", "sweep")]
    [InlineData("D2_HOOK", "hook")]
    public void The_probes_that_aimed_by_screen_position_or_wrote_the_hover_by_hand_are_gone(string variable, string name)
    {
        Assert.Empty(SampleBotSourcesReading(variable));
        Assert.DoesNotContain(ArchitectureRule.SourcesOf("D2Dotnet.Tools"), f => File.ReadAllText(f).Contains(variable, StringComparison.Ordinal));
        Assert.DoesNotContain(DiagnosticCommands.All(), c => c.Name.EndsWith(" " + name, StringComparison.Ordinal));
        Assert.DoesNotContain(GameCommands.All(), c => c.Name.EndsWith(" " + name, StringComparison.Ordinal));
    }

    [Fact]
    public void The_SampleBot_reads_no_probe_s_variable_by_name_D2_RUN_and_D2_HANG_coming_through_its_options()
    {
        var reads = ArchitectureRule.SourcesOf("SampleBot")
            .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "GetEnvironmentVariable\\(\"(D2_[A-Z0-9_]+)\"\\)").Select(m => m.Groups[1].Value))
            .Distinct();
        Assert.Empty(reads);
    }

    private static IEnumerable<string> SampleBotSourcesReading(string variable) =>
        ArchitectureRule.SourcesOf("SampleBot")
            .Where(f => File.ReadAllText(f).Contains($"GetEnvironmentVariable(\"{variable}\")", StringComparison.Ordinal))
            .Select(ArchitectureRule.Shown);
}
