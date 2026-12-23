using D2Dotnet.Tools.Commands;

namespace D2Dotnet.Tools;

/// <summary>
/// The tool's commands (stage 66 of the architecture's migration: the offline probes and the read-only live ones; stage 67: the
/// read-only raw probes, and the commands that play the game, which the SampleBot runs).
/// </summary>
public static class DiagnosticCommands
{
    /// <summary>Every command of the tool, a new instance of each.</summary>
    public static IReadOnlyList<IDiagnosticCommand> All() => All(launcher: null);

    /// <summary>Every command of the tool, the SampleBot started for those that play the game by <paramref name="launcher"/>.</summary>
    /// <param name="launcher">Starts the SampleBot (null: as a child process).</param>
    /// <param name="toolFolder">Where the tool is, to find the SampleBot from (null: the tool's own folder).</param>
    public static IReadOnlyList<IDiagnosticCommand> All(ISampleBotLauncher? launcher, string? toolFolder = null) =>
    [
        // The game's files and tables (was D2_LAYOUT, D2_FILES, D2_COLUMNS, D2_ROWS, D2_TYPES).
        new LayoutCommand(),
        new FilesCommand(),
        new StringsCommand(),
        new ColumnsCommand(),
        new RowsCommand(),
        new TypesCommand(),
        // The generated maps (was D2_ACTMAP, D2_LEVELMAP, D2_ROOMS, D2_RAW, D2_PRESETS, D2_ACT2).
        new ActMapCommand(),
        new LevelMapCommand(),
        new RoomsCommand(),
        new RawCommand(),
        new PresetsCommand(),
        new Act2Command(),
        // Read-only looks at the running game (was D2_STATS, D2_KEYS, D2_GEAR, D2_RUNEWORDS, D2_PATH, D2_NEAR, D2_FLAGS,
        // D2_SOCKETS).
        new StatsProbe(),
        new KeysProbe(),
        new GearProbe(),
        new RunewordsProbe(),
        new PathProbe(),
        new NearProbe(),
        new ShopProbe(),
        new FlightProbe(),
        new WidgetsProbe(),
        new LifeProbe(),
        new FlagsProbe(),
        new SocketsProbe(),
        // The raw reverse-engineering probes that only read (stage 67: was D2_UI_FLAGS and --ui-flags, --walls, D2_WARPS,
        // D2_MERCS, D2_CURSOR, D2_QUESTS, D2_COLL, D2_LEVELS, D2_LEVELSCAN, D2_ROOM2, D2_ROOM).
        new UiFlagsProbe(),
        new WallsProbe(),
        new WarpsProbe(),
        new MercsProbe(),
        new CursorProbe(),
        new QuestsProbe(),
        new CollisionProbe(),
        new LevelsProbe(),
        new LevelRoomsProbe(),
        new Room2Probe(),
        new RoomProbe(),
        // The commands that play the game (stage 67: `run ...` on the library's types), run by the SampleBot the tool
        // starts. (Stage 69: the SampleBot's own probes, `run orifice` and the input-sending `re ...`, were deleted.)
        .. GameCommands.All().Select(c => new SampleBotCommand(c.Name, c.Usage, launcher, toolFolder)),
    ];
}
