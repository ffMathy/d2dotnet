using D2Dotnet.Automation;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Data;
using D2Dotnet.Docs.Samples.HowTo;
using D2Dotnet.Extensions.DependencyInjection;
using D2Dotnet.Game;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Docs.Samples;

/// <summary>The code of the architecture's migration, .claude/rules/roles-and-registration.md, compiled (its bot is GettingStarted's, its quests are Quests.cs's).</summary>
internal static class ArchitectureTour
{
    public static async Task AgentAsync(ServiceProvider bot, CancellationToken ct)
    {
        GameAgent agent = bot.GetRequiredService<GameAgent>();             // (the provider of section 4.1)

        await agent.Travel.ToAsync(AreaId.BlackMarsh, ct);                 // waypoint, portal, warps or walking
        await agent.Travel.WalkToAsync(MonsterId.Akara, ct);               // an NPC, by who it is
        await agent.Npcs.TalkToAsync(MonsterId.Akara, ct);                 // travels to their town if needed
        await agent.Combat.ClearAreaAsync(radius: 20, ct);
        await agent.Combat.KillAsync(MonsterId.BloodRaven, ct);            // the IBossTactic for this boss and build
        await agent.Items.PickUpNearbyAsync(range: 15, ct);
        await agent.Town.PortalHomeAsync(ct);
        await agent.Town.VisitAsync(TownVisitProfile.Full, ct);            // heal, identify, sell, stash, restock...
        await agent.Town.PortalBackAsync(ct);                              // through the portal the character came home by
        RunewordPlan? plan = agent.Runewords.Best();                       // best makeable for what the character owns
        await agent.Runewords.ObtainAsync("Insight", forMercenary: true, ct);
        await agent.Runewords.ObtainBestAsync(ct);
        await agent.Quests.CompleteAsync(QuestId.Act1SistersBurialGrounds, ct);
        await agent.Acts.CompleteAsync(ActId.Act2, cancellationToken: ct); // every quest of the act, in order
        await agent.Session.NewGameAsync(Difficulty.Nightmare, ct);
        MainPlayer me = agent.State.Player;                                // pure read, no side effects

        Console.WriteLine($"{me.Name}: {plan}");
    }

    public static IServiceCollection AddMyChoices(this IServiceCollection services) => services
        .AddSingleton(new SurvivalOptions { HardestBlow = new(Normal: 15, Nightmare: 30, Hell: 40) })   // a policy's numbers
        .AddSingleton<ISurvivalPolicy, CarefulSurvival>()      // a role, by its interface
        .AddMyBossTactics()                                    // a list one class holds: the BossFighter, with yours in it
        .AddMyTownVisits()                                     // the town visits with a task of one's own
        .AddMyQuest()                                          // a PlacedActivity: a quest of one's own in the goal
        .AddD2Automation()                                     // the library's, for what is not registered yet
        .AddCharacterProfiles()
        .AddCharacterProfile(ClassProfiles.BlizzardSorceress); // a build: the last one of a class is the one played
}

/// <summary>The library's survival, and out of a game at half their life whatever it says.</summary>
public sealed class CarefulSurvival(SurvivalOptions options, GameDatabase data) : ISurvivalPolicy
{
    private readonly DefaultSurvivalPolicy _rules = new(options, data);

    public SurvivalDecision Evaluate(SurvivalContext context) => context.Life < 50 && context.Difficulty == Difficulty.Hell
        ? new SurvivalDecision(SurvivalAction.LeaveGame, "half their life gone in Hell")
        : _rules.Evaluate(context);
}
