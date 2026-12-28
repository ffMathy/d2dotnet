using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Game;

namespace D2Dotnet.Docs.Samples.Roles;

internal static class SessionRoles
{
    #region INewGames
    public static Task FreshMapAsync(INewGames games, CancellationToken cancellationToken) =>
        games.NewGameAsync(cancellationToken: cancellationToken);
    #endregion

    #region IPointSpender
    public static Task LevelledUpAsync(IPointSpender points, CancellationToken cancellationToken) => points.SpendPointsAsync(cancellationToken);
    #endregion

    #region IAutomationEvents
    // A line for each area the character enters; disposing the subscription ends it.
    public static IDisposable LogAreas(IAutomationEvents events, TextWriter output) =>
        events.Subscribe<AreaEntered>(e => output.WriteLine($"now in {e.Area}"));
    #endregion

    #region IActivityReporter
    // The reason shows in the panel until the scope is left.
    public static void Explain(IActivityReporter reporter, Action chore)
    {
        using (reporter.Because("the belt is nearly empty"))
            chore();
    }
    #endregion

    #region IScreenshots
    public static string? Picture(IScreenshots screenshots) => screenshots.Screenshot("the Countess is dead");
    #endregion

    #region IScreenRecording
    // The last seconds before a fight was given up, kept to look at later: the folder of frames, or null when not recording.
    public static string? GaveUp(IScreenRecording recording) => recording.Dump("gave up on the Council");
    #endregion

    #region ISpotDescriber
    // "Akara", "the way into the Tower Cellar": never a coordinate.
    public static string Going(ISpotDescriber spots, Point target) => $"walking to {spots.Describe(target)}";
    #endregion
}

#region IScreenshotLayer
// Nothing laid over the pictures.
public sealed class BarePictures : IScreenshotLayer
{
    public ScreenshotLayer? Layer => null;
}
#endregion

#region IGameLifecycleHandler
// Counts the games. The handlers are registered as an IReadOnlyList<IGameLifecycleHandler>, which replaces the library's.
public sealed class GameCounter : IGameLifecycleHandler
{
    public int Games { get; private set; }

    public int Order => 300;

    public ValueTask BeforeLeavingAsync(GameLifecycleContext context, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    public ValueTask AfterEnteringAsync(GameLifecycleContext context, CancellationToken cancellationToken = default)
    {
        Games++;
        return ValueTask.CompletedTask;
    }
}
#endregion
