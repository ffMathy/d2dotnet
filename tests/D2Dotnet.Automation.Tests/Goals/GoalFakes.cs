using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Farming;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Tests.Quests;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Goals;

/// <summary>The goals' fakes: the quests' services and catalogue over a <see cref="FakeQuestBot"/>, and quest steps that do nothing.</summary>
internal static class GoalFakes
{
    internal static QuestServices Services(FakeQuestBot bot) => bot.Services(new ListLogger());

    internal static (FakeQuestBot Bot, QuestCatalog Catalog) Catalog()
    {
        var bot = new FakeQuestBot(AreaId.RogueEncampment);
        return (bot, QuestCatalog.Build(Services(bot), new NoProgress(), new Wearable(), new StillMovement(), []));
    }

    /// <summary>A quest step that does nothing; done when told.</summary>
    internal class StepActivity(string title, QuestId quest) : IQuestActivity
    {
        public string Title => title;

        public string LogName => title.Replace(" ", "", StringComparison.Ordinal);

        public QuestId Quest => quest;

        public bool WaitsForGuideLevel => false;

        public bool Done { get; set; }

        public D2Dotnet.Automation.Activities.Readiness Ready { get; set; } = D2Dotnet.Automation.Activities.Readiness.Ready;

        public int Runs { get; private set; }

        public Action? OnRun { get; set; }

        public bool IsDone(ActivityContext context) => Done;

        public D2Dotnet.Automation.Activities.Readiness Readiness(ActivityContext context) => Ready;

        public int MinimumLevel(ActivityContext context) => 1;

        public IReadOnlyList<MonsterId> RewardGivers => [];

        public Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default)
        {
            Run(context);
            return Task.CompletedTask;
        }

        public void Run(ActivityContext context)
        {
            Runs++;
            if (OnRun is { } run)
                run();
            else
                Done = true;
        }
    }

    /// <summary>A quest step that answers requests for gold (the gold farming).</summary>
    internal sealed class FundsStepActivity(string title, QuestId quest) : StepActivity(title, quest), IFundsActivity;

    internal sealed class NoProgress : IQuestProgressStore
    {
        public bool CairnStonesOpened(string character, Difficulty difficulty) => false;

        public void MarkCairnStonesOpened(string character, Difficulty difficulty, string questState)
        {
        }

        public bool RespecUsed(Difficulty difficulty) => false;

        public void MarkRespecUsed(Difficulty difficulty, string note)
        {
        }
    }

    internal sealed class StillMovement : IMovement
    {
        public bool Can(MobilityKind kind) => false;

        public bool Can(MobilityKind kind, MoveContext context) => false;

        public bool Has(MobilityKind kind) => false;

        public IReadOnlyList<SkillId> RequiredSkills => [];

        public Task<bool> MoveToAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(MoveTo(to));
        public Task<bool> EscapeAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(Escape(to));
        public Task<MobilityKind?> MoveAsync(MoveRequest request, CancellationToken cancellationToken = default) => Task.FromResult(Move(request));

        public bool MoveTo(Point to) => false;

        public bool Escape(Point to) => false;

        public MobilityKind? Move(MoveRequest request) => null;
    }
}
