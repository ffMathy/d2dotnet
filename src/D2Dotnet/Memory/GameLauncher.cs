using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace D2Dotnet.Memory;

/// <summary>
/// Starts Diablo II: Resurrected when it is not running: through the Battle.net app (<c>--exec="launch OSI"</c>, OSI
/// being the game's product code), which must be installed and signed in; the game started on its own
/// (<c>D2R.exe</c>) only where no Battle.net app is found. The game opens on its title screen.
/// </summary>
[SupportedOSPlatform("windows")]
public static class GameLauncher
{
    /// <summary>The game's process name.</summary>
    public const string ProcessName = "D2R";

    /// <summary>The game's product code in the Battle.net app.</summary>
    public const string ProductCode = "OSI";

    // How long the app may take from the command to the game's process (2 s once signed in; the app tells no one outside it).
    private static readonly TimeSpan AskAgain = TimeSpan.FromSeconds(15);

    private static void Launch(string battleNet) => Process.Start(OnItsOwn(battleNet, $"--exec=\"launch {ProductCode}\""))?.Dispose();

    // The program started through a command window that is gone at once, so that it is no child of this process: what ends a process with all it started (a debugger's stop, a shell's
    // kill) would end the game with the bot. (A swap of the bot closed the game and the Battle.net app with it: 14:12:45, 2 January 2027.)
    internal static ProcessStartInfo OnItsOwn(string program, string arguments) =>
        new(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c start \"\" /d \"{Path.GetDirectoryName(program)}\" \"{program}\" {arguments}".TrimEnd())
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };

    /// <summary>True when a game process runs.</summary>
    public static bool IsRunning()
    {
        var processes = Process.GetProcessesByName(ProcessName);
        foreach (var p in processes)
            p.Dispose();
        return processes.Length > 0;
    }

    /// <summary>
    /// Starts the game unless it runs, and waits until its window is up (at most <paramref name="timeout"/>).
    /// </summary>
    /// <returns>The game's process id.</returns>
    /// <exception cref="InvalidOperationException">Neither the Battle.net app nor the game is installed, or the
    /// game's window did not come up in time.</exception>
    public static uint Start(TimeSpan timeout)
    {
        if (Find() is { } running)
            return running;

        var battleNet = BattleNetPath();
        var game = GamePath();
        if (battleNet is not null)
            Launch(battleNet);
        else if (game is not null)
            Process.Start(OnItsOwn(game, ""))?.Dispose();
        else
            throw new InvalidOperationException("Neither the Battle.net app nor Diablo II: Resurrected is installed.");

        var deadline = DateTime.UtcNow + timeout;
        var asked = DateTime.UtcNow;
        while (DateTime.UtcNow < deadline)
        {
            if (Find() is { } started)
                return started;
            // The app that was not running yet only opens on the game's page at the command, the game not started: told again once it
            // is up. (06:51:48-06:53:31, 23 December 2026: signed in after 17 s and nothing more until the command came a second time.)
            if (battleNet is not null && !IsRunning() && DateTime.UtcNow - asked > AskAgain)
            {
                Launch(battleNet);
                asked = DateTime.UtcNow;
            }

            Thread.Sleep(500);
        }

        throw new InvalidOperationException($"Diablo II: Resurrected did not open a window within {timeout.TotalSeconds:0} s.");
    }

    // A game process with its window up.
    private static uint? Find()
    {
        uint? found = null;
        foreach (var p in Process.GetProcessesByName(ProcessName))
        {
            using (p)
            {
                if (found is null && p.MainWindowHandle != 0)
                    found = (uint)p.Id;
            }
        }

        return found;
    }

    /// <summary>Where the Battle.net app is installed, or null.</summary>
    public static string? BattleNetPath()
    {
        var x86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        foreach (var candidate in new[]
                 {
                     Path.Combine(x86, "Battle.net", "Battle.net.exe"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Battle.net", "Battle.net.exe"),
                 })
        {
            if (File.Exists(candidate))
                return candidate;
        }

        return InstallLocation("Battle.net") is { } folder && File.Exists(Path.Combine(folder, "Battle.net.exe"))
            ? Path.Combine(folder, "Battle.net.exe")
            : null;
    }

    /// <summary>Where the game's <c>D2R.exe</c> is installed, or null.</summary>
    public static string? GamePath()
    {
        var folder = InstallLocation("Diablo II Resurrected")
                     ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Diablo II Resurrected");
        var exe = Path.Combine(folder, "D2R.exe");
        return File.Exists(exe) ? exe : null;
    }

    // The install folder from the uninstall entry of that name, or null.
    private static string? InstallLocation(string uninstallName)
    {
        foreach (var root in new[] { @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall" })
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"{root}\{uninstallName}");
            if (key?.GetValue("InstallLocation") is string folder && folder.Length > 0)
                return folder;
        }

        return null;
    }
}
