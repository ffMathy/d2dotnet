using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;

namespace D2Dotnet.Tools;

/// <summary>
/// The running game, attached read only (stage 66 of docs/architecture.md): no hook is installed and no input is
/// sent, so a probe runs beside a playing bot. It reads what the SampleBot's <c>Bot</c> read for the probes (the
/// player, her act's generated map, the walkable grid of her level with the game's collision laid over it, the gear
/// and runeword judgements), made here from the library's types, as the tool cannot use the SampleBot.
/// </summary>
public sealed class LiveGame : IDisposable
{
    private readonly GameInstall _install;
    private readonly TextWriter _notes;
    private GeneratedAct? _act;
    private MapGrid? _grid;
    private RunewordPlanner? _runewords;

    private LiveGame(GameInstall install, GameProcess process, GameReader reader, DataFolder folder, TextWriter notes)
    {
        _install = install;
        _notes = notes;
        Process = process;
        Reader = reader;
        Folder = folder;
        // (The SampleBot's Bot.Items, made as the bot makes it: the classes' profiles, the strength goal.)
        Gear = GearEvaluator.FromProfiles(install.Data, CharacterProfileProvider.Default, new GearStrengthGoal());
    }

    /// <summary>The game's process.</summary>
    public GameProcess Process { get; }

    /// <summary>The reader of the game's memory, with the offsets the bot found (or scanned for now).</summary>
    public GameReader Reader { get; }

    /// <summary>The folder of the bot's learned files.</summary>
    public DataFolder Folder { get; }

    /// <summary>The game's tables.</summary>
    public D2Dotnet.Data.GameDatabase Data => _install.Data;

    /// <summary>What the bot thinks of items (the SampleBot's <c>Bot.Items</c>).</summary>
    public GearEvaluator Gear { get; }

    /// <summary>
    /// Attaches to the running game, its offsets loaded from (or scanned and saved to) <paramref name="folder"/>, as the
    /// SampleBot does; the offsets this game build lacks are named on <paramref name="notes"/>.
    /// </summary>
    public static LiveGame Attach(GameInstall install, DataFolder folder, TextWriter notes)
    {
        ArgumentNullException.ThrowIfNull(install);
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(notes);
        var process = GameProcess.Attach();
        try
        {
            var reader = new GameReader(process, install.Data, GameOffsets.LoadOrScan(process, new GameOffsetsFileStore(folder)));
            foreach (var missing in reader.Offsets.Missing)
                notes.WriteLine($"warning: the {missing} offset was not found in this game build; what depends on it is unavailable.");
            return new LiveGame(install, process, reader, folder, notes);
        }
        catch
        {
            process.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Whether she is in an offline game, as the SampleBot required before its probes ran; if not, says why on
    /// <paramref name="output"/> in the SampleBot's words.
    /// </summary>
    public bool CheckInGame(TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (Reader.ReadMapContext() is null)
        {
            output.WriteLine("Not in a game: start one with the character first.");
            return false;
        }

        if (Reader.IsOnline() || !SavedCharacters.IsOffline(Reader.ReadMainPlayer()?.Name))
        {
            output.WriteLine($"This bot is for offline games only (\"{Reader.ReadMainPlayer()?.Name}\" has no offline save here).");
            return false;
        }

        return true;
    }

    /// <summary>The main player (read now).</summary>
    public MainPlayer Player() => Reader.ReadMainPlayer() ?? throw new InvalidOperationException("Not in a game any more.");

    /// <summary>The generated map of the act she is in, generated again when the act or the game changes.</summary>
    // (The SampleBot's Bot.Act, with what its getter set on the gear: the difficulty, and the runeword bases.)
    public GeneratedAct Act
    {
        get
        {
            var context = Reader.ReadMapContext() ?? throw new InvalidOperationException("Not in a game any more.");
            var act = Data.Levels.Find(context.Area)?.Act ?? throw new InvalidOperationException($"{context.Area} is in no act.");
            if (_act is null || _act.Act != act || _act.Seed != context.Seed || _act.Difficulty != context.Difficulty)
            {
                _act = _install.Maps.Generate(context.Seed, context.Difficulty, act);
                Gear.Difficulty = context.Difficulty;
                Gear.IsRunewordBase ??= item => Runewords.IsWorthyBase(item);
            }

            return _act;
        }
    }

    /// <summary>
    /// The walkable grid of her level, with the game's collision of the loaded rooms laid over it (the SampleBot's
    /// <c>Bot.GridHere</c>); where the game's collision differs from the map is noted, as the bot logged it.
    /// </summary>
    public MapGrid GridHere()
    {
        var level = Act[Player().Area];
        if (_grid?.Levels[0] != level)
            _grid = new MapGrid(level);
        foreach (var room in Reader.ReadRoomCollisions())
        {
            if (!_grid.Levels.Any(l => l.Id == room.Area))
                continue;
            var differ = _grid.Overlay(room.Bounds, room.Cells);
            if (differ.Count > 0)
                _notes.WriteLine($"The game's collision differs from the map in {differ.Count} subtiles of {room.Area}'s room at {room.Bounds.X},{room.Bounds.Y} ({room.Bounds.Width}x{room.Bounds.Height}).");
        }

        return _grid;
    }

    /// <summary>
    /// The runewords her runes make and the bases for them (the SampleBot's <c>Bot.Runewords</c>), the sockets
    /// remembered in the bot's own file.
    /// </summary>
    public RunewordPlanner Runewords => _runewords ??=
        new RunewordPlanner(Reader, Data, Gear, new SocketCountFileStore(Folder), new ReadOnlyTownServices(this), TimeProvider.System);

    /// <inheritdoc />
    public void Dispose() => Process.Dispose();
}
