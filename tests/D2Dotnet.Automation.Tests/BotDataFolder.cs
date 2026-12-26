using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Tests.Golden;

namespace D2Dotnet.Automation.Tests;

/// <summary>
/// Keeps the tests off the live bot's files. Before any test runs, <c>D2DOTNET_DATA</c> (<c>BotFiles.Folder</c>)
/// points at a new folder of this test run, holding a copy of <c>Golden/data</c>: the stores the decisions read (the
/// known sockets, the respec used, the levels too hard to level in) as they were when the golden answers were written.
/// So a golden answer changes only with the code or that committed copy, never with what the bot learned since, and
/// what a test makes the bot write (a socket count it reads off a recorded item) lands in the copy, not in
/// <c>%LOCALAPPDATA%\D2Dotnet</c>, where the running bot keeps its own.
/// </summary>
internal static class BotDataFolder
{
    /// <summary>The folder of this test run.</summary>
    public static string Folder { get; } = Path.Combine(Path.GetTempPath(), "D2Dotnet-tests", Guid.NewGuid().ToString("N"));

    /// <summary>A folder of its own under it, as a test run starts with: what one replay learns and keeps no other reads.</summary>
    public static string Fresh()
    {
        var folder = Directory.CreateDirectory(Path.Combine(Folder, "own", Guid.NewGuid().ToString("N"))).FullName;
        Seed(folder);
        return folder;
    }

    private static void Seed(string folder)
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(GoldenFile.Folder, "data")))
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
    }

    [ModuleInitializer]
    internal static void Point()
    {
        // (Spare pool threads from the start: the pool adds one only every half second or so once all are blocked, which the
        // tests that block one for another's sake waited out on a machine of two cores.)
        ThreadPool.SetMinThreads(32, 32);
        Directory.CreateDirectory(Folder);
        Seed(Folder);
        Environment.SetEnvironmentVariable("D2DOTNET_DATA", Folder);
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                Directory.Delete(Folder, recursive: true);
            }
            catch (IOException)
            {
                // (a file still open: the temp folder's cleanup takes it)
            }
            catch (UnauthorizedAccessException)
            {
            }
        };
    }
}
