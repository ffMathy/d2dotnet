using D2Dotnet;
using D2Dotnet.Automation;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Quests;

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
    public static int Run(GameAgent agent, string spec)
    {
        var words = spec.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var (command, rest) = (words.ElementAtOrDefault(0)?.ToLowerInvariant(), words.Skip(1).ToArray());
        // (The steps under the agent are synchronous until stages 60 to 64: each task is complete when it returns.)
        bool? done = command switch
        {
            "act" when rest.Length == 1 && int.TryParse(rest[0], out var act) && act is >= 1 and <= 5 =>
                agent.Acts.CompleteAsync((ActId)(act - 1)).GetAwaiter().GetResult(),
            "quest" when rest.Length == 1 && Enum.TryParse<QuestId>(rest[0], ignoreCase: true, out var quest) =>
                agent.Quests.CompleteAsync(quest).GetAwaiter().GetResult(),
            "travel" when rest.Length == 1 && Enum.TryParse<AreaId>(rest[0], ignoreCase: true, out var area) =>
                Do(() => agent.Travel.ToAsync(area).GetAwaiter().GetResult(), () => agent.State.Player.Area == area),
            "talk" when rest.Length == 1 && Enum.TryParse<MonsterId>(rest[0], ignoreCase: true, out var npc) =>
                agent.Npcs.TalkToAsync(npc).GetAwaiter().GetResult(),
            "kill" when rest.Length == 1 && Enum.TryParse<MonsterId>(rest[0], ignoreCase: true, out var monster) =>
                agent.Combat.KillAsync(monster).GetAwaiter().GetResult(),
            "town" when rest.Length == 0 => Do(() => agent.Town.VisitAsync(TownVisitProfile.Full).GetAwaiter().GetResult(), () => true),
            "runeword" when rest is ["best"] => agent.Runewords.ObtainBestAsync().GetAwaiter().GetResult(),
            "runeword" when rest.Length is 1 or 2 && (rest.Length == 1 || rest[1] == "mercenary") =>
                agent.Runewords.ObtainAsync(rest[0], forMercenary: rest.Length == 2).GetAwaiter().GetResult(),
            "game" when rest.Length == 0 =>
                agent.RunGoalAsync(Goals.CompleteGame(Difficulty.Hell, QuestScope.AllQuests, agent.Catalog)).GetAwaiter().GetResult(),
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

    private static bool Do(Action step, Func<bool> done)
    {
        step();
        return done();
    }
}
