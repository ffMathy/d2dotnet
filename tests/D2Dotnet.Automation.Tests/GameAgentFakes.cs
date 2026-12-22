using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Goals;
using D2Dotnet.Automation.Tests.Quests;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests;

/// <summary>A <see cref="GameAgent"/> over the act quests' fake, with the town's roles and the preparation written down.</summary>
internal static class GameAgentFakes
{
    // (Stage 69, step 20: was the ILegacyAgent seam's fake; the visit, the healer, the portal home and the way there.)
    internal sealed class FakeTown(FakeQuestBot bot) : ITownPortalTrips, ITraveler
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
            Task.FromResult(Back(destination));

        private bool Back(AreaId destination)
        {
            Calls.Add($"portal back: {destination}");
            bot.MoveTo(destination);
            return true;
        }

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

        public Task CompletedAsync(IActivity activity, CancellationToken cancellationToken = default)
        {
            Log.Add($"done {activity.Title}");
            return Task.CompletedTask;
        }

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
            Services = GoalFakes.Services(Bot);
            Catalog = new QuestCatalog([Den, Cube, Staff], Services);
            var reporter = new ActivityReporter();
            Context = new ActivityContext(reporter);
            Runner = new GoalRunner(new PriorityActivitySelector(), GoalRunner.DefaultHandlers(Preparation, Preparation),
                new UnexpectedErrorHandler(Preparation), Preparation, reporter, Preparation);
            Agent = new GameAgent(Services, Catalog, Runner, Context);
        }

        /// <summary>The agent with the town's roles, all <paramref name="town"/>'s, and the real retreat over them.</summary>
        public GameAgent AgentWith(FakeTown town, PortalTracker? portal = null) => new(Services, Catalog, Runner, Context, RecordingBus.Over(town),
            new Retreat(new RetreatOptions(), Bot.Clock, Services.Player, RecordingBus.Over(town), new Lazy<ITraveler>(town)), portal: portal);

        public FakeQuestBot Bot { get; }

        public FakePreparation Preparation { get; } = new();

        public GoalFakes.StepActivity Den { get; } = new("Den", QuestId.Act1DenOfEvil);

        public GoalFakes.StepActivity Cube { get; } = new("Cube", QuestId.Act2TheHoradricStaff);

        public GoalFakes.StepActivity Staff { get; } = new("Staff", QuestId.Act2TheHoradricStaff);

        public QuestServices Services { get; }

        public QuestCatalog Catalog { get; }

        public ActivityContext Context { get; }

        public GoalRunner Runner { get; }

        public GameAgent Agent { get; }
    }
}
