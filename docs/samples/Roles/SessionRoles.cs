using D2Dotnet.Automation.Steps.Routines;
using System.Text.Json.Serialization.Metadata;
using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Persistence;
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

    #region IAreaDifficultyStore
    public static bool IsTooHard(IAreaDifficultyStore store, AreaId area, int level) =>
        store.Load().Any(kept => kept.Area == area && kept.Level >= level);
    #endregion

    #region IAreaYieldStore
    public static AreaId? TheBestArea(IAreaYieldStore store, string character, Difficulty difficulty) =>
        store.Load(character, difficulty).MaxBy(kept => kept.Experience / kept.Time.TotalMinutes)?.Area;
    #endregion

    #region IChosenDifficultyStore
    public static void PlayNightmareNext(IChosenDifficultyStore store) => store.Save(Difficulty.Nightmare);
    #endregion

    #region ICharacterDifficultyStore
    public static Difficulty WhereTheCharacterLeftOff(ICharacterDifficultyStore store, string character) => store.Load(character);
    #endregion

    #region ICorpseStore
    public static string? LeftBehind(ICorpseStore store) =>
        store.Pending ? string.Join(Environment.NewLine, store.PendingLines()) : null;
    #endregion

    #region IPersistentStore
    // Something of one's own kept over restarts, per character (the resolver knows the types: a JsonSerializerContext of yours).
    public static int CountRun(DataFolder folder, IJsonTypeInfoResolver types, string character)
    {
        IPersistentStore store = new JsonFileStore(folder, types);
        var key = StoreKey.ForCharacter("countess-runs", character);
        var runs = store.Get<int>(key) + 1;
        store.Set(key, runs);
        return runs;
    }
    #endregion

    #region IHardTriesStore
    public static int TimesDrivenOut(IHardTriesStore store, string character) =>
        store.Load(character, Difficulty.Nightmare).Sum(quest => quest.Tries);
    #endregion

    #region ILearnedClickStore
    // Where Trade is in Akara's menu, when it was learned.
    public static int? TradeHeight(ILearnedClickStore learned) =>
        learned.TryGetTradeHeight(MonsterId.Akara, out var height) ? height : null;
    #endregion

    #region IQuestProgressStore
    public static bool RespecLeft(IQuestProgressStore progress) => !progress.RespecUsed(Difficulty.Normal);
    #endregion

    #region ICharacterRespecs
    public static bool RespecLeft(ICharacterRespecs respecs, string character) => !respecs.RespecUsed(character, Difficulty.Normal);
    #endregion

    #region ISocketCountStore
    public static int? SocketsOf(ISocketCountStore sockets, string fingerprint) =>
        sockets.TryGet(fingerprint, out var count) ? count : null;
    #endregion

    #region IUiCalibrationStore
    public static UiCalibration For(IUiCalibrationStore store, int width, int height) => store.Load(width, height);
    #endregion

    #region IWaypointStore
    public static int Known(IWaypointStore store, string character) => store.Load(character, Difficulty.Normal).Count;
    #endregion

    #region IWieldStore
    public static bool HoldsAQuestWeapon(IWieldStore store, string character) => store.OldWeapon(character) is not null;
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
