using System.Runtime.CompilerServices;

namespace D2Dotnet.Automation.Tests;

/// <summary>
/// Keeps the tests' pictures off the live bot's: before any test runs, <c>D2DOTNET_DATA</c> points at a new folder of this test run.
/// </summary>
internal static class BotDataFolder
{
    /// <summary>The folder of this test run.</summary>
    public static string Folder { get; } = Path.Combine(Path.GetTempPath(), "D2Dotnet-tests", Guid.NewGuid().ToString("N"));

    [ModuleInitializer]
    internal static void Point()
    {
        // (Spare pool threads from the start: the pool adds one only every half second or so once all are blocked, which the
        // tests that block one for another's sake waited out on a machine of two cores.)
        ThreadPool.SetMinThreads(32, 32);
        Directory.CreateDirectory(Folder);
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
