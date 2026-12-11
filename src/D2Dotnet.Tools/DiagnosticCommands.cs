using D2Dotnet.Tools.Commands;

namespace D2Dotnet.Tools;

/// <summary>The tool's commands (stage 66 of docs/architecture.md: the offline probes and the read-only live ones).</summary>
public static class DiagnosticCommands
{
    /// <summary>Every command of the tool, a new instance of each.</summary>
    public static IReadOnlyList<IDiagnosticCommand> All() =>
    [
        // The game's files and tables (was D2_LAYOUT, D2_FILES, D2_COLUMNS, D2_ROWS, D2_TYPES).
        new LayoutCommand(),
        new FilesCommand(),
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
        new FlagsProbe(),
        new SocketsProbe(),
    ];
}
