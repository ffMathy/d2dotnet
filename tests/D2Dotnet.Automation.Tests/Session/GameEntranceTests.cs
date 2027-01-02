using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Session;
using D2Dotnet.Data;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

namespace D2Dotnet.Automation.Tests.Session;

/// <summary>
/// The way into a game (stage 69 of the architecture's migration, step 22; was the SampleBot's GoalHost.Run.cs): its steps in
/// order, what is refused, the lines it says and its pictures.
/// </summary>
public sealed class GameEntranceTests : IDisposable
{
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "D2Dotnet-entrance", Guid.NewGuid().ToString("N"))).FullName;
    private readonly Screens _game = new();
    private readonly Windows _windows = new();
    private readonly StringWriter _output = new();

    public GameEntranceTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "screenshots"));
        File.WriteAllText(Path.Combine(_folder, "Ayla.d2s"), "");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private Task<MapContext?> EnterAsync(CharacterChoice? character = null) =>
        new GameEntrance(_game.Reader, _windows, new FakeClock(), new ChosenDifficulties(_folder), new ActivityLog(new ActivityReporter(), new AutomationEventBus(), TextWriter.Null),
            new DataFolder(_folder), _output, characters: _folder) { Character = character }.EnterAsync();

    private string[] Pictures() => Directory.GetFiles(Path.Combine(_folder, "screenshots")).Select(f => Path.GetFileNameWithoutExtension(f)[16..]).Order().ToArray();

    private static readonly MapContext Camp = new(0x1234, Difficulty.Normal, AreaId.RogueEncampment);

    [Fact]
    public async Task In_an_offline_game_already_the_character_stays_there_and_no_window_is_opened()
    {
        (_game.Map, _game.Character) = (Camp, "Ayla");

        Assert.Equal(Camp, await EnterAsync());
        Assert.Equal((0, ""), (_windows.Opened, _output.ToString()));
    }

    [Fact]
    public async Task In_a_game_on_another_difficulty_than_the_one_wanted_the_character_leaves_it_and_begins_one_there()
    {
        (_game.Map, _game.Character, _game.Selected) = (Camp, "Ayla", "Ayla");
        _windows.Input.OnKey = _ => _game.QuitMenu = true;
        _windows.Input.OnClick = _ =>
        {
            // Save and Exit, then Play (this fake's Play goes straight in), on the difficulty asked for by the run.
            (_game.Map, _game.Selecting, _game.QuitMenu) = _game.Selecting
                ? ((MapContext?)(Camp with { Difficulty = Difficulty.Nightmare }), false, false)
                : (null, true, false);
        };

        Assert.Equal(Difficulty.Nightmare, (await EnterAsync(new CharacterChoice("Ayla") { Difficulty = Difficulty.Nightmare }))?.Difficulty);
        Assert.Contains("In a game on Normal, Nightmare wanted: Save and Exit.", _output.ToString(), StringComparison.Ordinal);
    }

    // (Every waypoint of Hell taken for missing: run4681 14:03:46, 2 January 2027.)
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    public async Task A_game_just_started_that_holds_no_save_yet_is_left_once_and_entered_again(bool holdsOne, int games)
    {
        (_game.Character, _game.Selected) = ("Ayla", "Ayla");
        var save = new CharacterSave("Ayla", [], null);
        _game.Save = holdsOne ? save : null;
        var entered = 0;
        // A key passes the title screen, and opens the quit menu in a game.
        _windows.Input.OnKey = _ => (_game.Selecting, _game.QuitMenu) = (_game.Map is null, _game.Map is not null);
        _windows.Input.OnClick = _ =>
        {
            if (_game.Selecting)
            {
                entered++;
                (_game.Map, _game.Selecting, _game.QuitMenu) = (Camp, false, false);
            }
            else
            {
                (_game.Map, _game.Selecting, _game.QuitMenu, _game.Save) = (null, true, false, save);
            }
        };

        Assert.Equal(Camp, await EnterAsync(new CharacterChoice("Ayla") { Difficulty = Difficulty.Normal }));
        Assert.Equal(games, entered);
    }

    [Fact]
    public async Task In_a_game_on_the_difficulty_wanted_the_character_stays()
    {
        (_game.Map, _game.Character) = (Camp with { Difficulty = Difficulty.Nightmare }, "Ayla");

        Assert.Equal(_game.Map, await EnterAsync(new CharacterChoice("Ayla") { Difficulty = Difficulty.Nightmare }));
        Assert.Equal((0, ""), (_windows.Opened, _output.ToString()));
    }

    [Fact]
    public async Task A_character_without_an_offline_save_is_refused()
    {
        (_game.Map, _game.Character) = (Camp, "Ladder");

        Assert.Null(await EnterAsync());
        Assert.Equal($"This bot is for offline games only (\"Ladder\" has no offline save here).{Environment.NewLine}", _output.ToString());
    }

    [Fact]
    public async Task An_online_game_is_refused()
    {
        (_game.Map, _game.Character, _game.Online) = (Camp, "Ayla", true);

        Assert.Null(await EnterAsync());
        Assert.StartsWith("This bot is for offline games only", _output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_look_only_sends_nothing_and_says_there_is_no_game()
    {
        _windows.IsReadOnly = true;

        Assert.Null(await EnterAsync());
        Assert.Equal(0, _windows.Opened);
        Assert.Equal(["not-in-a-game"], Pictures());
        Assert.Contains("Not in a game: start one with the character first.", _output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task At_the_title_screen_a_key_is_sent_until_the_character_is_past_it()
    {
        _windows.Input.OnKey = _ =>
        {
            if (_windows.Input.Keys.Count == 3)
                (_game.Map, _game.Character) = (Camp, "Ayla");
        };

        Assert.Equal(Camp, await EnterAsync());
        // (Space and Escape in turn: Escape also backs out of a character creation the reader may not see, run3605.)
        Assert.Equal([0x20, 0x1B, 0x20], _windows.Input.Keys);
        Assert.Equal(1, _windows.Opened);
    }

    [Fact]
    public async Task At_the_selection_with_no_offline_character_to_select_nothing_is_started()
    {
        // (A name no save has, here nor in the computer's own folder.)
        var online = $"Online{Guid.NewGuid():N}";
        (_game.Selecting, _game.Selected) = (true, online);

        Assert.Null(await EnterAsync());
        Assert.Equal(1, _windows.Opened);
        Assert.Equal(["no-offline-character-selected"], Pictures());
        Assert.Contains($"The selected character \"{online}\" is not an offline character of this computer, and no offline one could be selected: not starting a game.",
            _output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_picture_that_cannot_be_taken_is_left_out()
    {
        _windows.IsReadOnly = true;
        _windows.Picture = () => throw new InvalidOperationException("No window.");

        Assert.Null(await EnterAsync());
        Assert.Empty(Pictures());
        Assert.Equal($"Not in a game: start one with the character first.{Environment.NewLine}", _output.ToString());
    }

    private sealed class Windows : IGameEntryWindows
    {
        public bool IsReadOnly { get; set; }

        public int Opened { get; private set; }

        public KeptInput Input { get; } = new();

        public Func<Screenshot> Picture { get; set; } = () => new Screenshot(16, 16, new byte[16 * 16 * 4]);

        public GameEntryWindow Open()
        {
            Opened++;
            return new GameEntryWindow(new Area(), Input, Picture);
        }

        public Screenshot Capture() => Picture();
    }

    private sealed class Area : IClientArea
    {
        public (int X, int Y, int Width, int Height) ClientArea() => (0, 0, 3840, 2160);
    }

    // What the game shows: a game, the character selection, or (neither) the title screen.
    private sealed class Screens : IGameReadSource
    {
        public Screens() => Reader = new GameReader(new GameProcess(new NoMemory()), new GameDatabase(new NoFiles()), default(GameOffsets)) { Source = this };

        public GameReader Reader { get; }

        public MapContext? Map { get; set; }

        public string Character { get; set; } = "";

        public bool Online { get; set; }

        public CharacterSave? Save { get; set; }

        public bool QuitMenu { get; set; }

        public bool Selecting { get; set; }

        public string Selected { get; set; } = "";

        public T Read<T>(string read) => (T)(read switch
        {
            "Map" => Map,
            "IsInGame" => Map is not null,
            "Menus" => new OpenMenus { QuitMenu = QuitMenu },
            "IsOnline" => (object)Online,
            "Save" => Save,
            "MainPlayer" => new MainPlayer { Name = Character, IsMainPlayer = true },
            "CharacterSelectionName" => Selected,
            "Widgets" => Selecting
                ? new Dictionary<string, Widget> { ["CharacterSelectPanel"] = new("CharacterSelectPanel", true, true) }
                : new Dictionary<string, Widget>(),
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

        public bool TryRead(nuint address, Span<byte> buffer) => throw new InvalidOperationException("A read of no process.");

        public void Dispose()
        {
        }
    }
}
