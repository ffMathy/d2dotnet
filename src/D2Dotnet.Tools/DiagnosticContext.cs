using D2Dotnet.Automation.Persistence;
using D2Dotnet.Files;

namespace D2Dotnet.Tools;

/// <summary>
/// What a diagnostic command works with: where it writes, the game's install (opened on first use) and the running
/// game (attached on first use, read only), and the folder of the bot's learned files (the offsets found, the sockets
/// remembered), the SampleBot's own, so a probe reads what the bot reads.
/// </summary>
public sealed class DiagnosticContext : IDisposable
{
    /// <summary>The game's folder when none is given: the SampleBot's default.</summary>
    public const string DefaultInstallPath = @"C:\Program Files (x86)\Diablo II Resurrected";

    private GameInstall? _install;
    private LiveGame? _live;

    /// <summary>A context writing to <paramref name="output"/> and <paramref name="error"/>.</summary>
    /// <param name="output">Where the command's findings go.</param>
    /// <param name="error">Where warnings and failures go.</param>
    /// <param name="installPath">The game's folder (null: <see cref="DefaultInstallPath"/>).</param>
    /// <param name="folder">The bot's data folder (null: <see cref="DataFolder.DefaultPath"/>).</param>
    public DiagnosticContext(TextWriter output, TextWriter error, string? installPath = null, DataFolder? folder = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        Output = output;
        Error = error;
        InstallPath = installPath ?? DefaultInstallPath;
        Folder = folder ?? new DataFolder(DataFolder.DefaultPath());
    }

    /// <summary>Where the command's findings go (the console).</summary>
    public TextWriter Output { get; }

    /// <summary>Where warnings and failures go (the console's error stream).</summary>
    public TextWriter Error { get; }

    /// <summary>The game's folder.</summary>
    public string InstallPath { get; }

    /// <summary>The folder of the bot's learned files.</summary>
    public DataFolder Folder { get; }

    /// <summary>The game's install: its files, tables and map generator (opened on first use).</summary>
    public GameInstall Install => _install ??= GameInstall.Open(InstallPath);

    /// <summary>
    /// The running game, attached read only (on first use): its process and reader, their act's map and the walkable grid.
    /// Throws when the game is not running.
    /// </summary>
    public LiveGame Live => _live ??= LiveGame.Attach(Install, Folder, Error);

    /// <inheritdoc />
    public void Dispose()
    {
        _live?.Dispose();
        _install?.Dispose();
    }
}
