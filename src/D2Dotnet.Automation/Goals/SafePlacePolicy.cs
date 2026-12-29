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
/// Says what is foreseen of the place a quest is fought in (<see cref="IPlaceDanger"/>), and never holds it back for that: the
/// level is <paramref name="inner"/>'s, which only their real tries raise.
/// </summary>
/// <param name="inner">The quest's own level and what its tries said.</param>
/// <param name="danger">What a place is to them.</param>
/// <param name="difficulty">The difficulty played.</param>
/// <param name="character">Them as the memory has them; null when the character is not read.</param>
/// <param name="logger">The log lines.</param>
public sealed partial class SafePlacePolicy(IRequiredLevelPolicy inner, IPlaceDanger danger, Func<Difficulty> difficulty, Func<MainPlayer?> character, ILogger<SafePlacePolicy>? logger = null)
    : IRequiredLevelPolicy, ICountsTries
{
    private readonly IRequiredLevelPolicy _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    private readonly IPlaceDanger _danger = danger ?? throw new ArgumentNullException(nameof(danger));
    private readonly Func<Difficulty> _difficulty = difficulty ?? throw new ArgumentNullException(nameof(difficulty));
    private readonly Func<MainPlayer?> _them = character ?? throw new ArgumentNullException(nameof(character));
    private readonly ILogger _logger = logger ?? (ILogger)NullLogger.Instance;
    private string? _said;

    /// <inheritdoc/>
    public int RequiredLevel(IActivity activity, ActivityContext context)
    {
        var level = _inner.RequiredLevel(activity, context);
        // (An errand, a reward or a waypoint, is not the fight.)
        if (activity is not IQuestActivity { IsErrand: false } quest || QuestPlaces.Of(quest.Quest) is not var (place, name) || _them() is not { } player
            || _danger.TooDangerous(player, place, _difficulty()) is not { } verdict)
            return level;
        // Never held back by the forecast alone: what is foreseen is said, and the character tries it as the character is; only what their tries
        // really took (the inner policy's tries) holds a quest back. (The user, 17 December 2026: "we should never chicken
        // out just based on predictions".)
        var foreseen = verdict.Lacking is var (element, has, wanted)
            ? $"{name}: tried as the character is, though {Named(element)} resistance {has} is foreseen short of {wanted}"
            : $"{name}: tried as the character is, though the monsters there are foreseen to take {verdict.LifeShare * 100:F0}% of their life in one fight";
        if (_said != foreseen)
            Log(_logger, $"{_said = foreseen} ({verdict.Reason ?? "no more known"}).");
        return level;
    }

    /// <inheritdoc/>
    public void Record(IActivity activity, TryOutcome outcome) => _inner.Record(activity, outcome);

    int ICountsTries.DrivenOut(IActivity activity) => (_inner as ICountsTries)?.DrivenOut(activity) ?? 0;

    private static string Named(Element element) => element.ToString().ToLowerInvariant();

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
