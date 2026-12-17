namespace D2Dotnet.Automation.Diagnostics;

// (The user, 17 December 2026: "screen record the last 10 seconds constantly as a continuous buffer, and then only dump it
// whenever a watch triggers"; "I feel like screenshots aren't always enough.")
/// <summary>
/// The last seconds of the game window, kept all the time and written out when something worth seeing again happened: a
/// death, a fight lost, whatever a watch asks for. Screenshots every few seconds miss what happens between them.
/// </summary>
/// <remarks>
/// The default is D2Dotnet.Automation.Windows' <c>GameRecording</c>, registered by <c>AddGameRecording</c> and on with the
/// SampleBot's <c>--trail</c>; it also writes the last seconds out at every death on its own.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="IScreenRecording"/></example>
public interface IScreenRecording
{
    /// <summary>
    /// Writes the frames kept now into a folder of their own, named after <paramref name="reason"/>, and returns it; null
    /// when nothing is kept (not recording, or no frame yet).
    /// </summary>
    /// <param name="reason">Why, in a few words ("died", "driven out of the Council's fight").</param>
    string? Dump(string reason);
}
