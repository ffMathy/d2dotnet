using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Overlay.Contributors;

// Moved from GoalHost.Run.cs (Overlay.ActQuests) at stage 68 of the architecture's migration.

/// <summary>
/// The act the character is in and its quests in order (the strip along the top): each done once rewarded or completed in the
/// quest log. Read once a second; while the character is not read (a game loading) the last strip stays.
/// </summary>
public sealed class ActQuests : IOverlayContributor
{
    private readonly GameDatabase _data;
    private readonly Throttled<ActQuestStrip?> _strip = new(TimeSpan.FromSeconds(1), null);

    /// <summary>The strip of the act <paramref name="data"/>'s levels table gives their area.</summary>
    public ActQuests(GameDatabase data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _data = data;
    }

    /// <inheritdoc/>
    public void Contribute(OverlayContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        // The act's quests (by their names' act), done once rewarded or completed in the log; read once a second.
        context.Scene.ActQuests = _strip.Get(context.Now, last =>
            context.Player is not { } me || _data.Levels.Find(me.Area)?.Act is not { } act ? last
                // (With the area the character is in beside the act: the user, 15 December 2026.)
                : Strip(act, context.State.Quests) is var strip ? strip with { Act = $"{strip.Act} · {OverlayText.Pretty(me.Area.ToString())}" } : last);
    }

    /// <summary>The quests of <paramref name="act"/> (by their names' act) in order, done or not by <paramref name="states"/>.</summary>
    public static ActQuestStrip Strip(ActId act, IReadOnlyDictionary<QuestId, QuestStatus> states)
    {
        ArgumentNullException.ThrowIfNull(states);
        var prefix = $"Act{(int)act + 1}";
        var done = Enum.GetValues<QuestId>().Where(q => q.ToString().StartsWith(prefix))
            .Select(q => (states.GetValueOrDefault(q) & (QuestStatus.RewardGranted | QuestStatus.UpdateQuestLogCompleted)) != 0).ToArray();
        return new ActQuestStrip($"Act {(int)act + 1}", done);
    }
}
