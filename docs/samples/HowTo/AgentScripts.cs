using D2Dotnet.Automation;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Town;
using D2Dotnet.Game;

namespace D2Dotnet.Docs.Samples.HowTo;

internal static class AgentScripts
{
    #region Runs
    /// <summary>Three runs at Andariel, a new game each, sold up between them.</summary>
    public static async Task AndarielRunsAsync(GameAgent agent, CancellationToken cancellationToken)
    {
        for (var run = 0; run < 3; run++)
        {
            await agent.Town.VisitAsync(TownVisitProfile.Full, cancellationToken);
            await agent.Travel.ToAsync(AreaId.CatacombsLevel4, cancellationToken);
            await agent.Combat.KillAsync(MonsterId.Andariel, cancellationToken);
            await agent.Items.PickUpNearbyAsync(cancellationToken: cancellationToken);
            if (!await agent.Town.PortalHomeAsync(cancellationToken))
                await agent.Travel.ToAsync(agent.State.Town, cancellationToken);
            await agent.Session.NewGameAsync(agent.State.Difficulty, cancellationToken);
        }
    }
    #endregion

    #region TownAndBack
    /// <summary>Sold up and healed in the middle of a level, and back to where the character was.</summary>
    public static async Task SellAndGoOnAsync(GameAgent agent, CancellationToken cancellationToken)
    {
        var area = agent.State.Player.Area;
        if (await agent.Town.PortalHomeAsync(cancellationToken))
            await agent.Town.VisitAsync(TownVisitProfile.Selling, cancellationToken);
        if (!await agent.Town.PortalBackAsync(cancellationToken))
            await agent.Travel.ToAsync(area, cancellationToken);
    }
    #endregion

    #region Goals
    /// <summary>Larger errands: one quest, one act, a runeword.</summary>
    public static async Task ErrandsAsync(GameAgent agent, CancellationToken cancellationToken)
    {
        await agent.Quests.CompleteAsync(QuestId.Act1DenOfEvil, cancellationToken);
        await agent.Acts.CompleteAsync(ActId.Act1, QuestScope.RequiredQuests, cancellationToken);
        await agent.Runewords.ObtainAsync("Insight", forMercenary: true, cancellationToken);
    }
    #endregion

    #region Look
    /// <summary>What the character is and has, read without a click.</summary>
    public static string Describe(GameAgent agent) =>
        $"{agent.State.Player.Name}, level {agent.State.Player.Level}, in {agent.State.Player.Area}; "
        + $"{agent.State.Items.Count} items, Den of Evil {agent.State.Quest(QuestId.Act1DenOfEvil)}";
    #endregion

    #region Goal
    /// <summary>A goal of one's own, run with the library's recovery.</summary>
    public static Task<bool> ToLevel20Async(GameAgent agent, IGoal goal, CancellationToken cancellationToken) =>
        agent.RunGoalAsync(goal, cancellationToken);
    #endregion
}
