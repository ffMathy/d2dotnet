using D2Dotnet.Automation.World;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Goals;

/// <summary>Why an activity waits for a level, in a player's words, beside an <see cref="IRequiredLevelPolicy"/> that knows more than the level.</summary>
/// <remarks>Default <see cref="SafePlacePolicy"/>, the registered <see cref="IRequiredLevelPolicy"/>.</remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="IWaitReason"/></example>
public interface IWaitReason
{
    /// <summary>What <paramref name="activity"/> waited for when its level was last asked; null when there is no more to say than the level.</summary>
    string? Why(IActivity activity);
}

/// <summary>
/// Holds a quest back while the place it is fought in is too dangerous for her as she is (<see cref="IPlaceDanger"/>): one level
/// more is wanted, and judged anew each time, so that gear or resistances found on the way open it at once. Else the level is
/// <paramref name="inner"/>'s.
/// </summary>
/// <param name="inner">The quest's own level and what its tries said.</param>
/// <param name="danger">What a place is to her.</param>
/// <param name="difficulty">The difficulty played.</param>
/// <param name="her">Her as the memory has her; null when she is not read.</param>
/// <param name="logger">The log lines.</param>
public sealed partial class SafePlacePolicy(IRequiredLevelPolicy inner, IPlaceDanger danger, Func<Difficulty> difficulty, Func<MainPlayer?> her, ILogger<SafePlacePolicy>? logger = null)
    : IRequiredLevelPolicy, IWaitReason
{
    private readonly IRequiredLevelPolicy _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    private readonly IPlaceDanger _danger = danger ?? throw new ArgumentNullException(nameof(danger));
    private readonly Func<Difficulty> _difficulty = difficulty ?? throw new ArgumentNullException(nameof(difficulty));
    private readonly Func<MainPlayer?> _her = her ?? throw new ArgumentNullException(nameof(her));
    private readonly ILogger _logger = logger ?? (ILogger)NullLogger.Instance;
    private readonly Dictionary<IActivity, string> _why = [];
    private string? _said;

    /// <summary>
    /// Whether a quest is still within its first tries, which are made as she is whatever the place's danger is foreseen to
    /// be (the forecast holds it back only once they failed); null: the forecast holds it back from the first.
    /// </summary>
    public Func<IActivity, bool>? StillTrying { get; init; }

    /// <inheritdoc/>
    public int RequiredLevel(IActivity activity, ActivityContext context)
    {
        var level = _inner.RequiredLevel(activity, context);
        _why.Remove(activity);
        // (An errand, a reward or a waypoint, is not the fight.)
        if (activity is not IQuestActivity { IsErrand: false } quest || QuestPlaces.Of(quest.Quest) is not var (place, name) || _her() is not { } player
            || _danger.TooDangerous(player, place, _difficulty()) is not { } verdict)
            return level;
        if (StillTrying?.Invoke(activity) == true)
        {
            var trying = $"{name}: tried as she is although the monsters there are foreseen to take {verdict.LifeShare * 100:F0}% of her life in one fight (its first tries are made whatever is foreseen)";
            if (_said != trying)
                Log(_logger, $"{_said = trying} ({verdict.Reason ?? "no more known"}).");
            return level;
        }

        var why = verdict.Lacking is var (element, has, wanted)
            ? $"{name} waits: {Named(element)} resistance {has}, {wanted} wanted"
            // (Not "99 %" for a fight that takes her life twenty times over: Diablo's did, 15 December 2026.)
            : verdict.LifeShare >= 2 ? $"{name} waits: the monsters there would take more than her life, over {Math.Floor(verdict.LifeShare):F0} times, in one fight"
            : verdict.LifeShare >= 1 ? $"{name} waits: the monsters there would take more than all her life in one fight"
            : $"{name} waits: the monsters there take {verdict.LifeShare * 100:F0}% of her life in one fight";
        _why[activity] = why;
        if (_said != why)
            Log(_logger, $"{_said = why} (they take {verdict.LifeShare * 100:F0}% of her life in one fight now; {verdict.Reason ?? "no more known"}).");
        return Math.Max(level, player.Level + 1);
    }

    /// <inheritdoc/>
    public void Record(IActivity activity, TryOutcome outcome) => _inner.Record(activity, outcome);

    /// <inheritdoc/>
    public string? Why(IActivity activity) => _why.GetValueOrDefault(activity);

    private static string Named(Element element) => element.ToString().ToLowerInvariant();

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
