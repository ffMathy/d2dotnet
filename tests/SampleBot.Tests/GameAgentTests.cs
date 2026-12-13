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

namespace D2Dotnet.Automation.Tests;

/// <summary>
/// Stage 59 of docs/architecture.md, section 4.2: the GameAgent's easy methods over the act quests' fake: each a thin call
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
    public async Task Town_RetreatAsync_is_her_retreat_with_its_reason()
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

        // To town when she is out, healed, then the visit; in town already, no travel.
        await agent.Town.VisitAsync(TownVisitProfile.Full);
        await agent.Town.VisitAsync(TownVisitProfile.Quick);
        Assert.True(await agent.Town.PortalHomeAsync());

        Assert.Equal(["TravelTo RogueEncampment"], rig.Bot.Calls);
        Assert.Equal(["heal below 90", "visit Full", "heal below 90", "visit Quick", "portal home: asked by a script"], town.Calls);
        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Agent.Town.VisitAsync(TownVisitProfile.Full));
        Assert.Throws<InvalidOperationException>(() => rig.Agent.Runewords.Best());
        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Agent.Runewords.ObtainBestAsync());
    }

    // (Stage 69, step 20: was the ILegacyAgent seam's fake; the visit, the healer, the portal home and the way there.)
    internal sealed class FakeTown(FakeQuestBot bot) : ITownVisits, ITownHealer, ITownPortalTrips, ITraveler
    {
        public List<string> Calls { get; } = [];

        public AreaId Town => AreaId.RogueEncampment;

        public Task VisitAsync(TownVisitProfile profile, CancellationToken cancellationToken = default)
        {
            Calls.Add($"visit {(profile == TownVisitProfile.Full ? "Full" : profile == TownVisitProfile.Quick ? "Quick" : "?")}");
            return Task.CompletedTask;
        }

        public Task HealInTownAsync(int below = 90, CancellationToken cancellationToken = default)
        {
            Calls.Add($"heal below {below}");
            return Task.CompletedTask;
        }

        public Task<bool> TownPortalHomeAsync(string why, CancellationToken cancellationToken = default)
        {
            Calls.Add($"portal home: {why}");
            bot.MoveTo(Town);
            return Task.FromResult(true);
        }

        public int ScrollsCarried() => throw new NotSupportedException("No scrolls are counted here.");

        public Task<bool> TakePortalBackAsync(AreaId destination, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("No portal back is taken here.");

        public void ForgetPortal() => throw new NotSupportedException("No portal is forgotten here.");

        public bool HasRouteToTown(AreaId from) => throw new NotSupportedException("The portal works here.");

        public Task TravelToAsync(AreaId area, bool fight = true, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("The portal works here.");

        public Task GoToAsync(Point target, int arriveWithin, Func<bool>? until = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("No walk as a traveller is asked here.");
    }

    // What the runner does round each try, logged.
    internal sealed class FakePreparation : IActivityPreparation, IRequiredLevelPolicy
    {
        public List<string> Log { get; } = [];

        public void BeginRun() => Log.Add("begin run");

        public Task CollectRewardsAsync(CancellationToken cancellationToken = default)
        {
            Log.Add("collect rewards");
            return Task.CompletedTask;
        }

        public int? ReadLevel() => 30;

        public int Level() => 30;

        public void Trying(IActivity activity)
        {
        }

        public Task PrepareAsync(IActivity activity, bool choresDone, CancellationToken cancellationToken = default)
        {
            Prepare(activity, choresDone);
            return Task.CompletedTask;
        }

        public void Prepare(IActivity activity, bool choresDone) => Log.Add($"prepare {activity.Title}");

        public Task LevelUpAsync(int level, CancellationToken cancellationToken = default)
        {
            LevelUp(level);
            return Task.CompletedTask;
        }

        public void LevelUp(int level) => Log.Add($"level up to {level}");

        public void Starting(IActivity activity) => Log.Add($"start {activity.Title}");

        public void Completed(IActivity activity) => Log.Add($"done {activity.Title}");

        public Task ExitAndRetryAsync(string reason, CancellationToken cancellationToken = default)
        {
            ExitAndRetry(reason);
            return Task.CompletedTask;
        }

        public void ExitAndRetry(string reason) => Log.Add($"exit: {reason}");

        public Task RetreatAsync(string reason, CancellationToken cancellationToken = default)
        {
            Retreat(reason);
            return Task.CompletedTask;
        }

        public void Retreat(string reason) => Log.Add($"retreat: {reason}");

        public Task RespawnAsync(CharacterDiedException death, CancellationToken cancellationToken = default)
        {
            Respawn(death);
            return Task.CompletedTask;
        }

        public void Respawn(CharacterDiedException death) => Log.Add($"respawn: {death.Message}");

        public void ClearWalkBlocks() => Log.Add("clear blocks");

        public void Screenshot(string reason) => Log.Add($"screenshot {reason}");

        public int RequiredLevel(IActivity activity, ActivityContext context) => 1;

        public void Record(IActivity activity, TryOutcome outcome)
        {
        }
    }

    internal sealed class Rig
    {
        public Rig(AreaId area)
        {
            Bot = new FakeQuestBot(area);
            Services = GoalsTests.Services(Bot);
            Catalog = new QuestCatalog([Den, Cube, Staff], Services);
            var reporter = new ActivityReporter();
            Context = new ActivityContext(reporter);
            Runner = new GoalRunner(new PriorityActivitySelector(), GoalRunner.DefaultHandlers(Preparation, Preparation),
                new UnexpectedErrorHandler(Preparation), Preparation, reporter, Preparation);
            Agent = new GameAgent(Services, Catalog, Runner, Context);
        }

        /// <summary>The agent with the town's roles, all <paramref name="town"/>'s, and the real retreat over them.</summary>
        public GameAgent AgentWith(FakeTown town) => new(Services, Catalog, Runner, Context, town, town, town,
            new Retreat(new RetreatOptions(), Bot.Clock, Services.Player, new Lazy<ITownPortalTrips>(town), new Lazy<ITraveler>(town), new Lazy<ITownHealer>(town)));

        public FakeQuestBot Bot { get; }

        public FakePreparation Preparation { get; } = new();

        public GoalsTests.StepActivity Den { get; } = new("Den", QuestId.Act1DenOfEvil);

        public GoalsTests.StepActivity Cube { get; } = new("Cube", QuestId.Act2TheHoradricStaff);

        public GoalsTests.StepActivity Staff { get; } = new("Staff", QuestId.Act2TheHoradricStaff);

        public QuestServices Services { get; }

        public QuestCatalog Catalog { get; }

        public ActivityContext Context { get; }

        public GoalRunner Runner { get; }

        public GameAgent Agent { get; }
    }
}
