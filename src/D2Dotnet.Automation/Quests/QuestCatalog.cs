using System.Collections.Frozen;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Quests.Act1;
using D2Dotnet.Automation.Quests.Act2;
using D2Dotnet.Automation.Quests.Act3;
using D2Dotnet.Automation.Quests.Act4;
using D2Dotnet.Automation.Quests.Act5;

namespace D2Dotnet.Automation.Quests;

// Stage 59 of the architecture's migration (.claude/rules/projects-and-layers.md): the SampleBot's QuestRunner.Quests (Quests.cs) as the library's
// catalogue: the acts' lists (Act1Quests.All to Act5Quests.All, stages 54 to 58) one after another, in the bot's order. What
// the bot's list puts among them that is no act's (the gold farming first, the Countess runs after Akara's respec) is not
// the catalogue's: the goals place those (Goals.PlacedActivity). The goals of stage 59 (CompleteGame, CompleteAct) and the
// GameAgent read it. Departures from section 9's sketch, and why: one list for every difficulty (the bot does every quest
// on each, so ForDifficulty gives the same list whatever the difficulty); the respec, the rewards and the waypoints keep
// their places in the acts' lists (after the Den of Evil, at each act's end) instead of coming first, since the selector
// takes the first that is due and moving them would change what the character does next.

/// <summary>Which quests a goal asks for.</summary>
public enum QuestScope
{
    /// <summary>Every quest, side quests included.</summary>
    AllQuests,

    /// <summary>Only the quests that open the way on (the act bosses and what leads to them), with the errands of each act.</summary>
    RequiredQuests,
}

/// <summary>
/// Every quest and errand the bot knows, in the order the character does them: the acts one after another (the Den of Evil ... the
/// Eve of Destruction), and the way on to the next difficulty.
/// </summary>
public sealed class QuestCatalog
{
    // The quests that open the way on: each act's boss and what leads to it (the Horadric Staff and its pieces, the
    // Summoner and their sanctuary, Khalim's Will, the council that guards the orb). The rest are side quests.
    private static readonly FrozenSet<QuestId> Required =
    new HashSet<QuestId>([
        QuestId.Act1SistersToTheSlaughter,
        QuestId.Act2TheHoradricStaff, QuestId.Act2TaintedSun, QuestId.Act2ArcaneSanctuary, QuestId.Act2TheSummoner, QuestId.Act2TheSevenTombs,
        QuestId.Act3KhalimsWill, QuestId.Act3TheBlackenedTemple, QuestId.Act3TheGuardian,
        QuestId.Act4TerrorsEnd,
        QuestId.Act5RiteOfPassage, QuestId.Act5EveOfDestruction,
    ]).ToFrozenSet();

    private readonly QuestServices _services;
    private readonly Dictionary<QuestScope, NextDifficulty> _next = [];

    /// <summary>
    /// A catalogue of <paramref name="activities"/>, in the order the character does them; the next difficulty through
    /// <paramref name="services"/>.
    /// </summary>
    public QuestCatalog(IReadOnlyList<IActivity> activities, QuestServices services)
    {
        ArgumentNullException.ThrowIfNull(activities);
        ArgumentNullException.ThrowIfNull(services);
        (All, _services) = (activities, services);
    }

    /// <summary>
    /// The library's catalogue: the five acts' lists (<see cref="Act1Quests.All"/> to <see cref="Act5Quests.All"/>) one after
    /// another, each quest made once (what one keeps between its tries, the Baal waves begun, stays with it).
    /// </summary>
    public static QuestCatalog Build(QuestServices services, IQuestProgressStore progress, IItemEvaluator items,
        IMovement movement, IReadOnlyList<IMobility> mobilities) =>
        new([
            .. Act1Quests.All(services, progress, items),
            .. Act2Quests.All(services, items),
            .. Act3Quests.All(services, items, movement, mobilities),
            .. Act4Quests.All(services, items, movement),
            .. Act5Quests.All(services, items),
        ], services);

    /// <summary>Every quest and errand, in the order the character does them.</summary>
    public IReadOnlyList<IActivity> All { get; }

    /// <summary>The errands that take the quests' rewards, an act each, in order.</summary>
    public IReadOnlyList<IActivity> Rewards => All.OfType<RewardsActivity>().ToList();

    /// <summary>The difficulty the character plays now.</summary>
    public Difficulty Difficulty => _services.Difficulty;

    /// <summary>True for a quest that opens the way on (an act boss, or what leads to one).</summary>
    public static bool IsRequired(QuestId quest) => Required.Contains(quest);

    /// <summary>
    /// True when <paramref name="activity"/> belongs to <paramref name="scope"/>: every one for every quest; for the required
    /// quests, those of a required quest and the errands every act ends with (its rewards, its waypoints, the way east).
    /// </summary>
    public static bool InScope(IActivity activity, QuestScope scope)
    {
        ArgumentNullException.ThrowIfNull(activity);
        return scope == QuestScope.AllQuests
               || IsErrand(activity)
               || activity is not IQuestActivity quest
               || IsRequired(quest.Quest);
    }

    /// <summary>The quests and errands of <paramref name="scope"/> on <paramref name="difficulty"/>, in order: the same on each.</summary>
    public IReadOnlyList<IActivity> ForDifficulty(Difficulty difficulty, QuestScope scope) =>
        All.Where(a => InScope(a, scope)).ToList();

    /// <summary>The quests and errands of <paramref name="act"/> in <paramref name="scope"/>, in order (the way on to the next act last).</summary>
    public IReadOnlyList<IActivity> ForAct(ActId act, QuestScope scope) =>
        All.Where(a => a is IQuestActivity quest && quest.Quest.Act() == act && InScope(a, scope)).ToList();

    /// <summary>
    /// The parts of <paramref name="quest"/>, in order (the Horadric Staff: the cube, the staff and the transmute), without
    /// the errands that share its id (the rewards, the waypoints, the way east, Akara's respec).
    /// </summary>
    public IReadOnlyList<IActivity> Find(QuestId quest) =>
        All.Where(a => a is IQuestActivity q && q.Quest == quest && !IsErrand(a) && a is not RespecActivity).ToList();

    // The errands every act ends with, under the id of the act's last quest: its rewards, its waypoints, the way east
    // (Warriv, Meshif, Tyrael, the Hell Gate).
    // (Akara's respec goes with the Den of Evil: in the scope only when that quest is.)
    private static bool IsErrand(IActivity activity) => activity is IQuestActivity { IsErrand: true } and not RespecActivity;

    /// <summary>On to the next difficulty once every quest of <paramref name="scope"/> is done: one for each scope, kept.</summary>
    public NextDifficulty NextDifficulty(QuestScope scope)
    {
        if (!_next.TryGetValue(scope, out var next))
            _next[scope] = next = new NextDifficulty(_services, ForDifficulty(Difficulty, scope));
        return next;
    }
}
