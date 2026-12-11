using D2Dotnet;
using D2Dotnet.Automation;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.World;

/// <summary>
/// A script over the library's <see cref="GameAgent"/> (stage 59 of docs/architecture.md): D2_RUN="act 2" completes Act 2,
/// as a bot writer's script would call <c>agent.Acts.CompleteAsync(ActId.Act2)</c>. The commands: <c>act N</c>,
/// <c>quest &lt;QuestId&gt;</c>, <c>travel &lt;AreaId&gt;</c>, <c>talk &lt;MonsterId&gt;</c>, <c>kill &lt;MonsterId&gt;</c>,
/// <c>town</c>, <c>runeword best</c>, <c>runeword &lt;name&gt; [mercenary]</c>, <c>game</c> (every quest up to Hell). The
/// <c>d2dotnet run</c> tool of stage 67 takes them over.
/// </summary>
internal static class AgentScript
{
    /// <summary>Runs <paramref name="spec"/> with <paramref name="agent"/>; 0 when it did what was asked, 1 when not, 2 for a command it does not know.</summary>
    public static async Task<int> RunAsync(GameAgent agent, string spec, CancellationToken cancellationToken = default)
    {
        var words = spec.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var (command, rest) = (words.ElementAtOrDefault(0)?.ToLowerInvariant(), words.Skip(1).ToArray());
        // (Stage 64: each task awaited, the script's caller asynchronous to Main.)
        bool? done = command switch
        {
            "act" when rest.Length == 1 && int.TryParse(rest[0], out var act) && act is >= 1 and <= 5 =>
                await agent.Acts.CompleteAsync((ActId)(act - 1), cancellationToken: cancellationToken),
            "quest" when rest.Length == 1 && Enum.TryParse<QuestId>(rest[0], ignoreCase: true, out var quest) =>
                await agent.Quests.CompleteAsync(quest, cancellationToken: cancellationToken),
            "travel" when rest.Length == 1 && Enum.TryParse<AreaId>(rest[0], ignoreCase: true, out var area) =>
                await DoAsync(() => agent.Travel.ToAsync(area, cancellationToken: cancellationToken), () => agent.State.Player.Area == area),
            "talk" when rest.Length == 1 && Enum.TryParse<MonsterId>(rest[0], ignoreCase: true, out var npc) =>
                await agent.Npcs.TalkToAsync(npc, cancellationToken: cancellationToken),
            "kill" when rest.Length == 1 && Enum.TryParse<MonsterId>(rest[0], ignoreCase: true, out var monster) =>
                await agent.Combat.KillAsync(monster, cancellationToken: cancellationToken),
            "town" when rest.Length == 0 => await DoAsync(() => agent.Town.VisitAsync(TownVisitProfile.Full, cancellationToken: cancellationToken), () => true),
            "runeword" when rest is ["best"] => await agent.Runewords.ObtainBestAsync(cancellationToken: cancellationToken),
            "runeword" when rest.Length is 1 or 2 && (rest.Length == 1 || rest[1] == "mercenary") =>
                await agent.Runewords.ObtainAsync(rest[0], forMercenary: rest.Length == 2, cancellationToken: cancellationToken),
            "game" when rest.Length == 0 =>
                await agent.RunGoalAsync(Goals.CompleteGame(Difficulty.Hell, QuestScope.AllQuests, agent.Catalog), cancellationToken: cancellationToken),
            _ => null,
        };
        if (done is not { } result)
        {
            Console.WriteLine($"D2_RUN: \"{spec}\" is no command (act N, quest <QuestId>, travel <AreaId>, talk <MonsterId>, kill <MonsterId>, town, runeword best, runeword <name> [mercenary], game).");
            return 2;
        }

        Bot.Log($"D2_RUN \"{spec}\": {(result ? "done" : "not done")}.");
        return result ? 0 : 1;
    }

    private static async Task<bool> DoAsync(Func<Task> step, Func<bool> done)
    {
        await step();
        return done();
    }
}
