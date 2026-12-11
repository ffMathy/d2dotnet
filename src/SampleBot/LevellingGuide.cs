using D2Dotnet;
using D2Dotnet.Automation.Activities;

// Stage 52 of docs/architecture.md: the guide's levels and places moved verbatim to the library's
// Activities.GuideLevellingPlan; these are one-line forwarders until stage 69.
internal static class LevellingGuide
{
    /// <summary>The level to reach before the act boss's quest (Andariel, Duriel, Mephisto, Diablo, Baal); 0 for another quest.</summary>
    public static int BossLevel(Difficulty difficulty, QuestId quest) => GuideLevellingPlan.Instance.BossLevel(difficulty, quest);

    /// <summary>The guides' levelling areas of the act for the level, or none when they name none there.</summary>
    public static IReadOnlyList<AreaId> Areas(Difficulty difficulty, ActId act, int characterLevel) =>
        GuideLevellingPlan.Instance.Areas(difficulty, act, characterLevel);
}
