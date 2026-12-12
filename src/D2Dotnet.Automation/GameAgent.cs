using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation;

// Stage 59 of docs/architecture.md, section 4.2: the facade a bot writer types "agent." into, grouped by noun. Each method
// is a thin call into what the goal runner uses (the quests' steps, the catalogue's activities, the goals, the runeword
// crafter), so a script does what the bot does. Departures from section 4.2, and why: (stage 64) each method awaits the
// step under it, the token looked at first and handed down (the synchronous steps' Step wrappers of stage 59 went); the facade is made round the SampleBot's seams (ILegacyQuestSteps,
// ILegacyActQuests, ILegacyAgent) and its GoalRunner, not resolved from a game scope, until the host of stage 65 builds it;
// a runeword is asked for by its name in runes.txt ("Insight"), the facts library having no runeword enum; the nouns with
// nothing under them yet are left out (Npcs.ChooseAsync and Town.PortalBackAsync wait for the dialog's and the portal's
// services).

/// <summary>
/// The easy methods, grouped by noun: <see cref="Travel"/>, <see cref="Npcs"/>, <see cref="Combat"/>, <see cref="Items"/>,
/// <see cref="Town"/>, <see cref="Runewords"/>, <see cref="Quests"/>, <see cref="Acts"/>, <see cref="Session"/> and the pure
/// reads of <see cref="State"/>. Every method may throw an <see cref="World.AutomationInterruptedException"/>; run it through
/// <see cref="RunAsync(IActivity, CancellationToken)"/> to have the goal runner's interrupt handlers.
/// </summary>
public sealed class GameAgent
{
    private readonly GoalRunner _runner;
    private readonly ActivityContext _context;

    /// <summary>An agent whose steps are <paramref name="services"/>' and <paramref name="acts"/>', whose activities are <paramref name="catalog"/>'s, run by <paramref name="runner"/>.</summary>
    /// <param name="services">The quests' steps (travel, walk, fight, talk...).</param>
    /// <param name="acts">What the act quests borrow besides (the difficulty, a new game...).</param>
    /// <param name="catalog">Every quest and errand, in order.</param>
    /// <param name="runner">The goal runner, with its interrupt handlers.</param>
    /// <param name="context">The activities' context (the reporter).</param>
    /// <param name="legacy">The town visit and the town portal home; null leaves <see cref="Town"/> without them.</param>
    /// <param name="runewords">The runeword planner; null leaves <see cref="Runewords"/> without plans.</param>
    /// <param name="crafter">The runeword crafter; null leaves <see cref="Runewords"/> unable to make one.</param>
    public GameAgent(QuestServices services, ILegacyActQuests acts, QuestCatalog catalog, GoalRunner runner, ActivityContext context,
        ILegacyAgent? legacy = null, RunewordPlanner? runewords = null, RunewordCrafter? crafter = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(acts);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(context);
        (_runner, _context, Catalog) = (runner, context, catalog);
        var bot = services.Bot;
        State = new AgentState(bot, acts);
        Travel = new AgentTravel(bot);
        Npcs = new AgentNpcs(bot);
        Combat = new AgentCombat(bot);
        Items = new AgentItems(bot);
        Town = new AgentTown(legacy);
        Runewords = new AgentRunewords(this, bot, acts, runewords, crafter);
        Quests = new AgentQuests(this, catalog);
        Acts = new AgentActs(this, catalog);
        Session = new AgentSession(acts);
    }

    /// <summary>Every quest and errand the agent knows, in order.</summary>
    public QuestCatalog Catalog { get; }

    /// <summary>Pure reads: no side effects.</summary>
    public AgentState State { get; }

    /// <summary>Getting about: by waypoint, portal, warps or walking.</summary>
    public AgentTravel Travel { get; }

    /// <summary>The town's people.</summary>
    public AgentNpcs Npcs { get; }

    /// <summary>Fights.</summary>
    public AgentCombat Combat { get; }

    /// <summary>What lies on the ground.</summary>
    public AgentItems Items { get; }

    /// <summary>The town visit and the way home.</summary>
    public AgentTown Town { get; }

    /// <summary>Runewords: the best one, one by name.</summary>
    public AgentRunewords Runewords { get; }

    /// <summary>A quest of the catalogue.</summary>
    public AgentQuests Quests { get; }

    /// <summary>An act of the catalogue.</summary>
    public AgentActs Acts { get; }

    /// <summary>The game: a new one.</summary>
    public AgentSession Session { get; }

    /// <summary>
    /// <paramref name="activity"/> run by the goal runner until it is done or no longer ready, its interrupts handled by the
    /// runner's handlers (a retreat, a death, a trip to town...); true when it is done.
    /// </summary>
    public Task<bool> RunAsync(IActivity activity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(activity);
        return RunCoreAsync(activity, cancellationToken);
    }

    private async Task<bool> RunCoreAsync(IActivity activity, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _runner.RunAsync(Goals.Goals.Only(activity), _context, cancellationToken).ConfigureAwait(false);
        return activity.IsDone(_context);
    }

    /// <summary><paramref name="goal"/> run by the goal runner until none of its activities is left; true when it is achieved.</summary>
    public Task<bool> RunGoalAsync(IGoal goal, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(goal);
        return RunGoalCoreAsync(goal, cancellationToken);
    }

    private async Task<bool> RunGoalCoreAsync(IGoal goal, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _runner.RunAsync(goal, _context, cancellationToken).ConfigureAwait(false);
        return goal.IsAchieved(_context);
    }

    /// <summary>True when <paramref name="activity"/> is done.</summary>
    internal bool IsDone(IActivity activity) => activity.IsDone(_context);
}

/// <summary>Pure reads of the game: no side effects.</summary>
public sealed class AgentState
{
    private readonly ILegacyQuestSteps _bot;
    private readonly ILegacyActQuests _acts;

    internal AgentState(ILegacyQuestSteps bot, ILegacyActQuests acts) => (_bot, _acts) = (bot, acts);

    /// <summary>Her, read now.</summary>
    public MainPlayer Player => _bot.Player();

    /// <summary>The town of the act she is in.</summary>
    public AreaId Town => _bot.Town;

    /// <summary>The act she is in.</summary>
    public ActId Act => _acts.CurrentAct;

    /// <summary>The difficulty she plays.</summary>
    public Difficulty Difficulty => _acts.Difficulty;

    /// <summary>Everything she owns: carried, worn, stashed, in the cube, and what the mercenary wears.</summary>
    public IReadOnlyList<Item> Items => _bot.ReadItems();

    /// <summary>What the quest log says of <paramref name="quest"/>.</summary>
    public QuestStatus Quest(QuestId quest) => _bot.QuestState(quest);
}

/// <summary>Getting about.</summary>
public sealed class AgentTravel
{
    private readonly ILegacyQuestSteps _bot;

    internal AgentTravel(ILegacyQuestSteps bot) => _bot = bot;

    /// <summary>To <paramref name="area"/>: by waypoint, portal, warps or walking, fighting what is in the way.</summary>
    public async Task ToAsync(AreaId area, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _bot.TravelToAsync(area, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Up to <paramref name="who"/> (an NPC or a monster), where it is seen, else where the level places it. Throws an
    /// <see cref="InvalidOperationException"/> when it is neither seen nor placed here.
    /// </summary>
    public async Task WalkToAsync(MonsterId who, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var at = _bot.ReadMonsters().FirstOrDefault(m => m.Class == who)?.Position ?? _bot.PresetMonster(who)
            ?? throw new InvalidOperationException($"{who} is neither in sight nor placed in {_bot.Player().Area}.");
        await _bot.WalkToAsync(at, arriveWithin: 5, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Up to <paramref name="target"/> in the level she is in, within <paramref name="arriveWithin"/>, fighting what is in
    /// the way.
    /// </summary>
    // (Stage 67: `d2dotnet run goto`'s walk, the bot's walk with the fight on the way, as D2_GOTO's.)
    public async Task WalkUpToAsync(Point target, int arriveWithin = 3, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _bot.WalkToAsync(target, arriveWithin, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>The town's people.</summary>
public sealed class AgentNpcs
{
    // The quest speech let run, as the bot's TalkTo has it by default.
    private const int Speech = 2;

    private readonly ILegacyQuestSteps _bot;

    internal AgentNpcs(ILegacyQuestSteps bot) => _bot = bot;

    /// <summary>
    /// A talk with <paramref name="npc"/>: to their town first when she is elsewhere, then up to them, their dialog opened
    /// and closed. True when the dialog opened.
    /// </summary>
    public async Task<bool> TalkToAsync(MonsterId npc, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (TownNpcs.NpcTown(npc) is { } town && _bot.Player().Area != town)
            await _bot.TravelToAsync(town, cancellationToken).ConfigureAwait(false);
        return await _bot.TalkToAsync(npc, Speech, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Fights.</summary>
public sealed class AgentCombat
{
    private readonly ILegacyQuestSteps _bot;

    internal AgentCombat(ILegacyQuestSteps bot) => _bot = bot;

    /// <summary>The monsters within <paramref name="radius"/> fought until none is left.</summary>
    public async Task ClearAreaAsync(int radius, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _bot.FightNearbyAsync(radius, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <paramref name="monster"/> (in sight) fought until dead, by the boss tactic for it and her build; true when it is
    /// dead, false when it is still alive or never seen.
    /// </summary>
    public async Task<bool> KillAsync(MonsterId monster, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await _bot.FightBossAsync(m => m.Class == monster, monster.ToString(), cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>What lies on the ground.</summary>
public sealed class AgentItems
{
    private readonly ILegacyQuestSteps _bot;

    internal AgentItems(ILegacyQuestSteps bot) => _bot = bot;

    /// <summary>What is worth taking within <paramref name="range"/> picked up.</summary>
    public async Task PickUpNearbyAsync(int range = 15, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _bot.PickUpNearbyAsync(range, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>The town visit and the way home.</summary>
public sealed class AgentTown
{
    private readonly ILegacyAgent? _legacy;

    internal AgentTown(ILegacyAgent? legacy) => _legacy = legacy;

    /// <summary>To town when she is out, healed, then the visit of <paramref name="profile"/> (identify, sell, stash, restock...).</summary>
    public Task VisitAsync(TownVisitProfile profile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return VisitCoreAsync(profile, cancellationToken);
    }

    private async Task VisitCoreAsync(TownVisitProfile profile, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await Legacy.VisitTownAsync(profile, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>To town by town portal (cast, or one standing); true once in town.</summary>
    // (Stage 63: the town portal awaited, no longer a synchronous step.)
    public Task<bool> PortalHomeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Legacy.TownPortalHomeAsync("asked by a script", cancellationToken);
    }

    /// <summary>To town by her retreat (a town portal, or the way back) and healed there, for <paramref name="reason"/>.</summary>
    // (Stage 67: `d2dotnet run home` and the way back from `run visit`, the bot's own retreat, as D2_HOME's.)
    public Task RetreatAsync(string reason, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        cancellationToken.ThrowIfCancellationRequested();
        return Legacy.RetreatAsync(reason, cancellationToken);
    }

    private ILegacyAgent Legacy => _legacy ?? throw new InvalidOperationException("This agent was made without the town visit.");
}

/// <summary>Runewords: the best one her runes make, one by name.</summary>
public sealed class AgentRunewords
{
    private readonly GameAgent _agent;
    private readonly ILegacyQuestSteps _bot;
    private readonly ILegacyActQuests _acts;
    private readonly RunewordPlanner? _planner;
    private readonly RunewordCrafter? _crafter;

    internal AgentRunewords(GameAgent agent, ILegacyQuestSteps bot, ILegacyActQuests acts, RunewordPlanner? planner, RunewordCrafter? crafter) =>
        (_agent, _bot, _acts, _planner, _crafter) = (agent, bot, acts, planner, crafter);

    /// <summary>
    /// The runeword worth most that her runes make, in the best base kind she can use (for her or the mercenary), or null
    /// when none is worth making.
    /// </summary>
    public RunewordPlan? Best() => Planner.Wanted().FirstOrDefault();

    /// <summary>
    /// The runeword called <paramref name="name"/> (as runes.txt has it: "Insight") made in town in a base she carries,
    /// for her or, with <paramref name="forMercenary"/>, the mercenary; true when it is made. False while a rune or a base
    /// is missing (the <see cref="Goals.Goals.ObtainRuneword"/> goal puts what finds them behind it).
    /// </summary>
    public Task<bool> ObtainAsync(string name, bool forMercenary = false, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return _agent.RunAsync(Activity(name, forMercenary), cancellationToken);
    }

    /// <summary>The best runeword her runes and carried bases make, made in town; true when one is made.</summary>
    public Task<bool> ObtainBestAsync(CancellationToken cancellationToken = default) =>
        _agent.RunAsync(Activity(null, forMercenary: false), cancellationToken);

    /// <summary>The activity that makes the runeword called <paramref name="name"/> (null: the best), for a goal of one's own.</summary>
    public ObtainRunewordActivity Activity(string? name, bool forMercenary) =>
        new(name, forMercenary, Planner, _crafter ?? throw new InvalidOperationException("This agent was made without the runeword crafter."),
            _bot, _acts.Data);

    private RunewordPlanner Planner => _planner ?? throw new InvalidOperationException("This agent was made without the runeword planner.");
}

/// <summary>A quest of the catalogue.</summary>
public sealed class AgentQuests
{
    private readonly GameAgent _agent;
    private readonly QuestCatalog _catalog;

    internal AgentQuests(GameAgent agent, QuestCatalog catalog) => (_agent, _catalog) = (agent, catalog);

    /// <summary>
    /// Every part of <paramref name="quest"/> the catalogue has (the Horadric Staff: the cube, the staff, the transmute),
    /// in order, through the goal runner; true when each is done. Throws an <see cref="ArgumentException"/> for a quest the
    /// catalogue has no part of.
    /// </summary>
    public Task<bool> CompleteAsync(QuestId quest, CancellationToken cancellationToken = default)
    {
        var parts = _catalog.Find(quest);
        if (parts.Count == 0)
            throw new ArgumentException($"The catalogue has no part of {quest}.", nameof(quest));
        return _agent.RunGoalAsync(new ActivitiesGoal(QuestTitles.Of(quest), parts), cancellationToken);
    }
}

/// <summary>An act of the catalogue.</summary>
public sealed class AgentActs
{
    private readonly GameAgent _agent;
    private readonly QuestCatalog _catalog;

    internal AgentActs(GameAgent agent, QuestCatalog catalog) => (_agent, _catalog) = (agent, catalog);

    /// <summary>
    /// Every quest of <paramref name="act"/> in <paramref name="scope"/>, in order (its rewards, its waypoints and the way on
    /// to the next act among them), through the goal runner; true when each is done.
    /// </summary>
    public Task<bool> CompleteAsync(ActId act, QuestScope scope = QuestScope.AllQuests, CancellationToken cancellationToken = default) =>
        _agent.RunGoalAsync(Goals.Goals.CompleteAct(act, scope, _catalog), cancellationToken);
}

/// <summary>The game.</summary>
public sealed class AgentSession
{
    private readonly ILegacyActQuests _acts;

    internal AgentSession(ILegacyActQuests acts) => _acts = acts;

    /// <summary>Out of this game and into a new one on <paramref name="difficulty"/>; true once it has begun.</summary>
    public async Task<bool> NewGameAsync(Difficulty difficulty, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await _acts.NewGameOnAsync(difficulty, cancellationToken).ConfigureAwait(false);
    }
}
