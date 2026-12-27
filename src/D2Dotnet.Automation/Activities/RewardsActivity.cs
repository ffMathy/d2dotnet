using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Activities;

// Stage 54 of the architecture's migration: the SampleBot's RewardsQuest (RewardsQuest.cs), moved verbatim onto QuestActivity
// (bot.Items is the IItemEvaluator given, the library's GearEvaluator since stage 39): which rewards wait, the town, the talk and which anvil each reward takes are here; the anvil's clicks (the inventory
// panel's, the worn item taken off, the panel's drop region and button) are the Items.IRewardAnvil's (the
// QuestWeapons; until stage 69, step 15, the SampleBot's behind the ILegacyActQuests seam's Anvil). The rewards that
// could not be collected in the run are the set given, else this activity's own (as the quest's field was).

/// <summary>
/// Every reward of the act collected before going on (the quest log says <see cref="QuestStatus.RewardPending"/>):
/// the giver talked to in the act's town (Kashya, Atma, ...), and Charsi's imbue (Tools of the Trade) given to a normal
/// item the character wears, which comes back rare. From a later act, the towns' waypoints lead back.
/// </summary>
public sealed class RewardsActivity : QuestActivity
{
    // Who gives each quest's reward (in quest order: the order the rewards are collected in).
    private static readonly IReadOnlyDictionary<QuestId, MonsterId> Givers = TownNpcs.RewardGivers;

    private readonly IItemEvaluator _items;
    private readonly ActId _act;

    // Rewards that could not be collected in this run: not tried again (the quest would never end).
    private readonly ISet<QuestId> _failed;
    private readonly HashSet<(QuestId, Difficulty)> _collected = [];

    /// <summary>
    /// The rewards of <paramref name="act"/>, the items for an anvil judged by <paramref name="items"/>; those that could
    /// not be collected kept in <paramref name="failed"/>.
    /// </summary>
    public RewardsActivity(QuestServices services, IItemEvaluator items, ActId act, ISet<QuestId>? failed = null)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(items);
        (_items, _act, _failed) = (items, act, failed ?? new HashSet<QuestId>());
    }

    /// <inheritdoc/>
    public override string Title => $"{Goals.Goals.ActName(_act)}: every reward";

    /// <inheritdoc/>
    public override QuestId Quest => Enum.GetValues<QuestId>().Last(q => q.Act() == _act);

    /// <inheritdoc/>
    public override string LogName => $"{_act}Rewards";

    /// <inheritdoc/>
    public override bool IsErrand => true;

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) => Pending().Count == 0;

    private List<QuestId> Pending()
    {
        var bot = Services;
        return Givers.Keys.Where(q => q.Act() == _act && !_failed.Contains(q) && !_collected.Contains((q, bot.Difficulty)) && !(q == QuestId.Act1ToolsOfTheTrade && NothingToImbue()) && !(q == QuestId.Act5BetrayalOfHarrogath && NothingToName()) && !QuestRewards.IsGivenByTheJourney(q)
                                      && (bot.QuestState(q) & QuestStatus.RewardPending) != 0
                                      // (Larzuk's sockets keep until the character has the base they are for: once given they are gone, and
                                      // any item without sockets was handed over, their worn helmet first.)
                                      && !(q == QuestId.Act5SiegeOnHarrogath && bot.Acts.SocketBases?.ForLarzuk() is null)).ToList();
    }

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        var pending = Pending();
        q.Log($"{_act}'s rewards waiting: {string.Join(", ", pending)}.");
        var town = Services.Data.Levels.Where(l => l.Act == _act).Select(l => l.Id).First(a => a is AreaId.RogueEncampment or AreaId.LutGholein
            or AreaId.KurastDocks or AreaId.PandemoniumFortress or AreaId.Harrogath);
        await bot.TravelAsync(town, cancellationToken).ConfigureAwait(false);
        foreach (var quest in pending)
        {
            var forCharsi = quest == QuestId.Act1ToolsOfTheTrade ? Services.Acts.ImbueBases?.ForCharsi()?.Id : null;
            // The rewards given on the anvil (an item handed over): Charsi's imbue, Larzuk's sockets, Anya's name on an
            // item; talking to Larzuk and Anya left them waiting.
            var collected = quest switch
            {
                // (Not a socketed one: the anvil refuses it. Their worn Hard Leather Armor was taken off, put on the anvil, and
                // came back as it was, the reward still waiting, at every restart.)
                QuestId.Act1ToolsOfTheTrade => await Services.AnvilAsync(quest, Givers[quest], "Charsi's imbue",
                    Services.Acts.ImbueBases is not null ? i => i.Id == forCharsi : Imbuable, cancellationToken: cancellationToken).ConfigureAwait(false),
                QuestId.Act5SiegeOnHarrogath => Services.Acts.SocketBases?.ForLarzuk() is { } forThem
                    && await CarriedAsync(forThem, cancellationToken).ConfigureAwait(false)
                    && await Services.AnvilAsync(quest, Givers[quest], "Larzuk's sockets", i => i.Id == forThem.Id, cancellationToken: cancellationToken).ConfigureAwait(false),
                QuestId.Act5BetrayalOfHarrogath => await Services.AnvilAsync(quest, Givers[quest], "Anya's personalizing",
                    // (Not jewelry: the character takes no ring or amulet, as the Lurker Lounge's players found of personalizing, "every piece
                    // of equipment ... except jewelry". A worn Rare Ring stayed on the cursor over their empty anvil, the reward still
                    // waiting, run3833 04:52:05-04:52:14, 22 December 2026, as in run3786 and run3791.)
                    Nameable,
                    cancellationToken: cancellationToken).ConfigureAwait(false),
                _ => await TalkAsync(quest, cancellationToken).ConfigureAwait(false),
            };
            if (!collected)
            {
                _failed.Add(quest);
                Services.Failure($"The {quest} reward could not be collected ({bot.QuestState(quest)}).");
                continue;
            }

            // (The quest log may say it waits for some seconds more: not asked for again.)
            _collected.Add((quest, bot.Difficulty));
            q.Log($"The {quest} reward is collected.");
            await Services.ProofQuestLogAsync($"{quest} reward", cancellationToken).ConfigureAwait(false);
        }
    }

    // The base in the bag, out of the stash if it lies there, with what else is carried parked for its room.
    private async Task<bool> CarriedAsync(Item forThem, CancellationToken cancellationToken) =>
        forThem.Location is not (ItemLocation.Stash or ItemLocation.SharedStash)
        || await Services.Bus.InvokeAsync<bool>(new Town.ParkInStash([forThem], new HashSet<UnitId>()), cancellationToken).ConfigureAwait(false)
        && await Services.Bus.InvokeAsync<bool>(new Town.TakeFromStash([forThem], "for Larzuk's sockets"), cancellationToken).ConfigureAwait(false);

    /// <summary>A normal or superior item without sockets: one Charsi's imbue takes.</summary>
    public static bool Imbuable(Item i)
    {
        return ImbueBases.IsPlain(i);
    }

    // One Anya can put the character's name on: not jewelry, and not one that bears a name already, which the anvil refuses. (The Hand of Broc,
    // named in Normal on 23 December, stayed on the cursor over the empty anvil in Nightmare; run4116 22:21:40, run4117 22:33:32, 25 December 2026.)
    // (Worn, what the character means to keep, the belt aside, whose potions would fill the bag: a Unique Bardiche about to be sold was given Ysmira's one name of Hell;
    // run4270 18:35:00, 27 December 2026.)
    private bool Nameable(Item i) => i.Location == ItemLocation.Equipped && _items.SlotOf(i) != GearSlot.Belt &&
        i.Quality is ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique && !i.IsPersonalized && _items.SlotOf(i) is not (GearSlot.Ring or GearSlot.Neck);

    // Carried, or worn and taken off for it: never the belt, whose potions would fill the bag.
    private bool ToHand(Item i) => i.Location == ItemLocation.Inventory || i.Location == ItemLocation.Equipped && _items.SlotOf(i) != GearSlot.Belt;

    // Anya's naming with nothing to put a name on: it keeps until there is.
    private bool NothingToName()
    {
        var player = Services.Player();
        return !Services.ReadItems().Any(i => Nameable(i) && i.IsIdentified
                                                  && _items.SlotOf(i) != GearSlot.None && _items.CanWear(player, i) && !i.IsQuestItem);
    }

    // Charsi's imbue with no item for it (none carried or worn that the character can wear): not travelled to Act 1 for (two
    // minutes at every restart, the reward given up there each time).
    private bool NothingToImbue()
    {
        if (Services.Acts.ImbueBases is { } bases)
            return bases.ForCharsi() is null;
        var player = Services.Player();
        return !Services.ReadItems().Any(i => ToHand(i) && Imbuable(i)
                                                  && _items.SlotOf(i) != GearSlot.None && _items.CanWear(player, i) && !i.IsQuestItem);
    }

    private bool Waiting(QuestId quest) => (Services.QuestState(quest) & QuestStatus.RewardPending) != 0;

    private async Task<bool> TalkAsync(QuestId quest, CancellationToken cancellationToken)
    {
        var before = PointsToSpend();
        await Services.Rewards.TalkAsync(Givers[quest], cancellationToken: cancellationToken).ConfigureAwait(false);
        // (Radament's is their Book of Skill, had already; the log says that it waits for some while after the book is read, and Atma has nothing to
        // give: the character stood 30 s beside them, run4162 11:24:33, 26 December 2026.)
        if (quest == QuestId.Act2RadamentsLair && !Services.HasItem(ItemId.BookOfSkill))
            return true;
        // (Until the reward no longer waits. A talk that began the giver's speech gets the reward at its end, which the
        // memory does not show: Akara's for the Den of Evil gave the skill point some seconds after the 5 s the talk lets a
        // speech run, and a wait of a second more called it lost, run3654 19:16:02, 19 December 2026. 30 s caps the longest
        // speech; a reward given at once ends the wait at once.)
        // (The points are the reward, whatever the quest log says: the game showed a new skill point the moment Akara was clicked, the log had it waiting for
        // 30 s more, and it was called not collected; run4210 02:57:14-02:57:44, 27 December 2026.)
        bool Given() => !Waiting(quest) || PointsToSpend() > before;
        await Services.Clock.UntilAsync(Given, TimeSpan.FromSeconds(30), "RewardsQuest.Talk", cancellationToken).ConfigureAwait(false);
        return Given();
    }

    // Their skill and stat points not yet spent.
    private int PointsToSpend() => Services.ReadPlayer() is { } player ? (player.GetStat(StatId.SkillPoints) ?? 0) + (player.GetStat(StatId.StatPoints) ?? 0) : 0;
}
