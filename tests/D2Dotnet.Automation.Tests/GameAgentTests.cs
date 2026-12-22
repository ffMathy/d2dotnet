using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Goals;
using D2Dotnet.Automation.Tests.Quests;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using static D2Dotnet.Automation.Tests.GameAgentFakes;

namespace D2Dotnet.Automation.Tests;

/// <summary>
/// Stage 59 of the architecture's migration (.claude/rules/roles-and-registration.md): the GameAgent's easy methods over the act quests' fake: each a thin call
/// into the quests' steps (the travel, the talk with the NPC's town first, the fights, the walk up to someone, the new
/// game), its task complete when it returns, a throw the task's, a cancelled token no step; the catalogue's quests and acts
/// and any activity run through the goal runner, an interrupt handled by its handlers; the nouns made without their
/// services say so.
/// </summary>
public sealed class GameAgentTests
{
    [Fact]
    public async Task Travel_ToAsync_travels_and_is_done_when_it_returns()
    {
        var rig = new Rig(AreaId.RogueEncampment);

        var task = rig.Agent.Travel.ToAsync(AreaId.BloodMoor);

        Assert.True(task.IsCompletedSuccessfully);
        await task;
        Assert.Equal(["TravelTo BloodMoor"], rig.Bot.Calls);
        Assert.Equal(AreaId.BloodMoor, rig.Agent.State.Player.Area);
    }

    [Fact]
    public async Task A_cancelled_token_takes_no_step()
    {
        var rig = new Rig(AreaId.RogueEncampment);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var task = rig.Agent.Travel.ToAsync(AreaId.BloodMoor, cancelled.Token);

        Assert.True(task.IsCanceled);
        Assert.Empty(rig.Bot.Calls);
    }

    [Fact]
    public async Task An_interrupt_in_a_step_is_the_task_s()
    {
        var rig = new Rig(AreaId.BloodMoor);
        rig.Bot.OnFight = _ => throw new LowLifeException("Life is at 20%.");

        var task = rig.Agent.Combat.ClearAreaAsync(20);

        Assert.True(task.IsFaulted);
        var low = await Assert.ThrowsAsync<LowLifeException>(() => task);
        Assert.Equal("Life is at 20%.", low.Message);
    }

    [Fact]
    public async Task Npcs_TalkToAsync_goes_to_the_NPC_s_town_first()
    {
        var rig = new Rig(AreaId.LutGholein);

        Assert.True(await rig.Agent.Npcs.TalkToAsync(MonsterId.Akara));
        Assert.True(await rig.Agent.Npcs.TalkToAsync(MonsterId.Kashya));

        Assert.Equal(["TravelTo RogueEncampment", "TalkTo Akara 2", "TalkTo Kashya 2"], rig.Bot.Calls);
    }

    [Fact]
    public async Task Combat_KillAsync_fights_the_monster_by_its_id()
    {
        var rig = new Rig(AreaId.BurialGrounds);
        rig.Bot.Put("Monsters", new List<Monster> { new() { Id = new UnitId(7), Class = MonsterId.BloodRaven, Position = new Point(1010, 1000) } });

        Assert.True(await rig.Agent.Combat.KillAsync(MonsterId.BloodRaven));
        Assert.False(await rig.Agent.Combat.KillAsync(MonsterId.BloodRaven));

        Assert.Equal(["FightBoss BloodRaven", "FightBoss BloodRaven"], rig.Bot.Calls);
    }

    [Fact]
    public async Task Travel_WalkToAsync_goes_up_to_someone_seen_or_placed()
    {
        var rig = new Rig(AreaId.RogueEncampment);
        rig.Bot.MonsterPresets[MonsterId.Akara] = new Point(1100, 1050);

        await rig.Agent.Travel.WalkToAsync(MonsterId.Akara);
        rig.Bot.Put("Monsters", new List<Monster> { new() { Id = new UnitId(8), Class = MonsterId.Kashya, Position = new Point(990, 980) } });
        await rig.Agent.Travel.WalkToAsync(MonsterId.Kashya);

        Assert.Equal(["WalkTo (1100, 1050) within 5", "WalkTo (990, 980) within 5"], rig.Bot.Calls);
        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Agent.Travel.WalkToAsync(MonsterId.Charsi));
    }

    [Fact]
    public async Task Travel_WalkUpToAsync_a_point_walks_up_to_it_within_the_distance_asked()
    {
        // (Stage 67: `d2dotnet run goto`'s walk, within 3 unless told.)
        var rig = new Rig(AreaId.ColdPlains);

        await rig.Agent.Travel.WalkUpToAsync(new Point(5000, 6000));
        await rig.Agent.Travel.WalkUpToAsync(new Point(5010, 6010), arriveWithin: 5);

        Assert.Equal(["WalkTo (5000, 6000) within 3", "WalkTo (5010, 6010) within 5"], rig.Bot.Calls);
    }

    [Fact]
    public async Task Town_RetreatAsync_is_their_retreat_with_its_reason()
    {
        // (Stage 67: `d2dotnet run home`, the bot's own retreat.)
        var rig = new Rig(AreaId.BloodMoor);
        var town = new FakeTown(rig.Bot);
        var agent = rig.AgentWith(town);

        await agent.Town.RetreatAsync("A probe.");

        // (Stage 69, step 20: the real Retreat, home by portal and healed there.)
        Assert.Equal(["portal home: A probe", "heal below 90"], town.Calls);
        await Assert.ThrowsAsync<ArgumentException>(() => agent.Town.RetreatAsync(" "));
        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Agent.Town.RetreatAsync("A probe."));
    }

    [Fact]
    public async Task Town_PortalBackAsync_goes_back_to_where_the_character_cast_their_portal()
    {
        var rig = new Rig(AreaId.RogueEncampment);
        var town = new FakeTown(rig.Bot);
        var portal = new PortalTracker();
        var agent = rig.AgentWith(town, portal);

        // No portal of theirs: nothing to go back through, and nothing clicked.
        Assert.False(await agent.Town.PortalBackAsync());
        Assert.Empty(town.Calls);

        portal.Remember(AreaId.BlackMarsh);
        Assert.True(await agent.Town.PortalBackAsync());
        Assert.Equal(["portal back: BlackMarsh"], town.Calls);
        Assert.Equal(AreaId.BlackMarsh, agent.State.Player.Area);
        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Agent.Town.PortalBackAsync());
    }

    [Fact]
    public async Task Session_NewGameAsync_starts_a_game_on_the_difficulty()
    {
        var rig = new Rig(AreaId.RogueEncampment);

        Assert.True(await rig.Agent.Session.NewGameAsync(Difficulty.Nightmare));

        Assert.Equal(["NewGameOn Nightmare"], rig.Bot.Calls);
        Assert.Equal(Difficulty.Nightmare, rig.Agent.State.Difficulty);
    }

    [Fact]
    public async Task Quests_CompleteAsync_runs_the_quest_s_parts_in_order_through_the_runner()
    {
        var rig = new Rig(AreaId.LutGholein);

        Assert.True(await rig.Agent.Quests.CompleteAsync(QuestId.Act2TheHoradricStaff));

        Assert.Equal(0, rig.Den.Runs);
        Assert.Equal((1, 1), (rig.Cube.Runs, rig.Staff.Runs));
        Assert.Equal(["prepare Cube", "start Cube", "done Cube", "prepare Staff", "start Staff", "done Staff"], rig.Preparation.Log);
        await Assert.ThrowsAsync<ArgumentException>(() => rig.Agent.Quests.CompleteAsync(QuestId.Act5EveOfDestruction));
    }

    [Fact]
    public async Task Acts_CompleteAsync_runs_the_act_s_part_of_the_catalogue()
    {
        var rig = new Rig(AreaId.RogueEncampment);

        Assert.True(await rig.Agent.Acts.CompleteAsync(ActId.Act1));

        Assert.Equal((1, 0, 0), (rig.Den.Runs, rig.Cube.Runs, rig.Staff.Runs));
    }

    [Fact]
    public async Task RunAsync_hands_an_interrupt_to_the_runner_s_handlers()
    {
        var rig = new Rig(AreaId.BloodMoor);
        var deaths = 0;
        rig.Den.OnRun = () =>
        {
            if (deaths++ == 0)
                throw new CharacterDiedException(AreaId.BloodMoor, new Point(10, 20));
            rig.Den.Done = true;
        };

        Assert.True(await rig.Agent.RunAsync(rig.Den));

        Assert.Equal(2, rig.Den.Runs);
        Assert.Contains(rig.Preparation.Log, l => l.StartsWith("respawn", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_ends_when_the_activity_is_not_ready()
    {
        var rig = new Rig(AreaId.RogueEncampment);
        rig.Den.Ready = D2Dotnet.Automation.Activities.Readiness.NotYet("the runes are missing");

        Assert.False(await rig.Agent.RunAsync(rig.Den));

        Assert.Equal(0, rig.Den.Runs);
    }

    [Fact]
    public async Task Town_visits_after_the_healer_and_the_nouns_made_without_their_services_say_so()
    {
        var rig = new Rig(AreaId.BloodMoor);
        var town = new FakeTown(rig.Bot);
        var agent = rig.AgentWith(town);

        // To town when the character is out, healed, then the visit; in town already, no travel.
        await agent.Town.VisitAsync(TownVisitProfile.Full);
        await agent.Town.VisitAsync(TownVisitProfile.Quick);
        Assert.True(await agent.Town.PortalHomeAsync());

        Assert.Equal(["TravelTo RogueEncampment"], rig.Bot.Calls);
        Assert.Equal(["heal below 90", "visit Full", "heal below 90", "visit Quick", "portal home: asked by a script"], town.Calls);
        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Agent.Town.VisitAsync(TownVisitProfile.Full));
        Assert.Throws<InvalidOperationException>(() => rig.Agent.Runewords.Best());
        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Agent.Runewords.ObtainBestAsync());
    }
}
