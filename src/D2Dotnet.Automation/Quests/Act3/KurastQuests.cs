using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act3;

// Stage 56 of docs/architecture.md: the SampleBot's LamEsensTomeQuest, GidbinnQuest and GoldenBirdQuest (QuestsAct3.cs) moved
// verbatim onto QuestActivity: the bot's calls are the seams' (InventoryPanel.Open and the right click on the potion
// OpenInventory and RightClickInInventory), Bot.Log the quest's logger, Stuck a NavigationStuckException, BotStopped an
// AutomationStoppedException, Clock.Sleep the services' clock with the same name. Act3.FetchFrom is QuestSteps.FetchFrom
// (stage 53 merged it with KhalimPartQuest), with its reach (within 6) and its fight round what the container calls: its
// lines are FetchFrom's ("<quest>: the <item> from the <container> in <area>." on arrival, "At the <shown> (the map places
// a <placed>)." only when the two differ, "<quest>: got the <item>." for "Got <item>.", and an "at the <container>"
// screenshot besides "got the <item>").

/// <summary>
/// Lam Esen's Tome: the book on its altar in one of the six Kurast temples (the one whose level places it), picked up
/// and given to Alkor: five stat points.
/// </summary>
public sealed class LamEsensTome : QuestActivity
{
    private static readonly AreaId[] Temples =
    [
        AreaId.RuinedTemple, AreaId.DisusedFane, AreaId.ForgottenReliquary, AreaId.ForgottenTemple, AreaId.RuinedFane, AreaId.DisusedReliquary,
    ];

    private readonly ILegacyActQuests _acts;

    /// <summary>The quest through <paramref name="services"/> and <paramref name="acts"/>.</summary>
    public LamEsensTome(QuestServices services, ILegacyActQuests acts)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(acts);
        _acts = acts;
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act3LamEsensTome;

    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.Alkor];

    /// <summary>How Act 3's fetches reach their container: within 6, what it calls fought round it (Act3.FetchFrom).</summary>
    internal static FetchOptions Fetch(params ObjectId[] alsoPlacedAs) =>
        new() { AlsoPlacedAs = alsoPlacedAs, ArriveWithin = 6, FightWhatItCalls = true };

    /// <inheritdoc/>
    protected override void RunQuest(QuestContext q)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services.Bot;
        if (!bot.HasItem(ItemId.LamEsensTome))
        {
            bot.KeepQuestItem(ItemId.LamEsensTome);
            var temple = Temples.Where(t => bot.PresetPosition(ObjectId.LamEsensTome, t) is not null).Select(t => (AreaId?)t).FirstOrDefault()
                ?? throw new AutomationStoppedException("No Kurast temple places Lam Esen's Tome.");
            q.Log($"Lam Esen's Tome: in {temple}.");
            q.Steps.Travel(temple).FetchFrom(ObjectId.LamEsensTome, ItemId.LamEsensTome, Fetch()).Run();
        }

        bot.TravelTo(bot.Town);
        bot.TalkTo(MonsterId.Alkor, speech: 6);
        _acts.ProofQuestLog($"{Quest} ({bot.QuestState(Quest)})");
    }
}

/// <summary>
/// The Blade of the Old Religion: the Gidbinn from its altar in the Flayer Jungle (fought for: the altar calls
/// Flayers), given to Ormus; the reward is a ring from him (and a free mercenary from Asheara).
/// </summary>
public sealed class BladeOfTheOldReligion : QuestActivity
{
    private readonly ILegacyActQuests _acts;

    /// <summary>The quest through <paramref name="services"/> and <paramref name="acts"/>.</summary>
    public BladeOfTheOldReligion(QuestServices services, ILegacyActQuests acts)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(acts);
        _acts = acts;
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act3BladeOfTheOldReligion;

    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.Ormus];

    /// <inheritdoc/>
    protected override void RunQuest(QuestContext q)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services.Bot;
        // Once Ormus has the Gidbinn the quest log says "Talk to Asheara": the quest ends with her (a free mercenary).
        // Tried first when the Gidbinn is not carried (it may be given already); cheap, she is in town.
        if (!bot.HasItem(ItemId.TheGidbinn) && bot.Player().Area == bot.Town)
        {
            bot.TalkTo(MonsterId.Asheara, speech: 4);
            if (IsDone(q.Context))
            {
                _acts.ProofQuestLog($"{Quest} ({bot.QuestState(Quest)})");
                return;
            }
        }

        if (!bot.HasItem(ItemId.TheGidbinn))
        {
            // Ormus starts the quest: until then the altar burns and calls Flayers, but gives no Gidbinn (Nightmare: three
            // tries at the altar, the quest's status None; Normal: the first try failed alike, Ormus talked to, the next
            // gave it and the status became QuestInitiated).
            if (bot.QuestState(Quest) == QuestStatus.None)
            {
                q.Log("The Blade of the Old Religion is not started: Ormus first.");
                bot.TravelTo(bot.Town);
                bot.TalkTo(MonsterId.Ormus, speech: 6);
                q.Log($"The Blade of the Old Religion after Ormus: {bot.QuestState(Quest)}.");
            }

            bot.KeepQuestItem(ItemId.TheGidbinn);
            q.Log("The Blade of the Old Religion: the Gidbinn in the Flayer Jungle.");
            // (The level may place another class of it: the Flayer Jungle's map has the Gidbinn's altar as its "decoy", 252.)
            q.Steps.Travel(AreaId.FlayerJungle)
                .FetchFrom(ObjectId.GidbinnAltar, ItemId.TheGidbinn, LamEsensTome.Fetch(ObjectId.GidbinnAltarDecoy))
                .Run();
        }

        bot.TravelTo(bot.Town);
        bot.TalkTo(MonsterId.Ormus, speech: 6);
        bot.TalkTo(MonsterId.Asheara, speech: 4);
        _acts.ProofQuestLog($"{Quest} ({bot.QuestState(Quest)})");
    }
}

/// <summary>
/// The Golden Bird: a Jade Figurine (dropped by an Act 3 unique monster) to Meshif, who gives the Golden Bird; the bird
/// to Alkor, who makes a Potion of Life (+20 life for good) when talked to again; the potion drunk.
/// </summary>
public sealed class GoldenBird : QuestActivity
{
    private static readonly AreaId[] Hunting = [AreaId.SpiderForest, AreaId.GreatMarsh, AreaId.FlayerJungle, AreaId.LowerKurast];

    private readonly ILegacyActQuests _acts;

    /// <summary>The quest through <paramref name="services"/> and <paramref name="acts"/>.</summary>
    public GoldenBird(QuestServices services, ILegacyActQuests acts)
        : base(services)
    {
        ArgumentNullException.ThrowIfNull(acts);
        _acts = acts;
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act3TheGoldenBird;

    /// <inheritdoc/>
    protected override IReadOnlyList<ItemId> QuestItems => [ItemId.AJadeFigurine, ItemId.TheGoldenBird, ItemId.PotionOfLife];

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) => base.IsDone(context) && !Services.Bot.HasItem(ItemId.PotionOfLife);

    /// <inheritdoc/>
    protected override void RunQuest(QuestContext q)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services.Bot;
        if (!bot.HasItem(ItemId.AJadeFigurine) && !bot.HasItem(ItemId.TheGoldenBird) && !bot.HasItem(ItemId.PotionOfLife))
        {
            // The figurine drops from a unique monster: the wilderness explored until one is picked up.
            foreach (var area in Hunting)
            {
                q.Log($"The Golden Bird: hunting unique monsters for the Jade Figurine in {area}.");
                bot.TravelTo(area);
                bot.ExploreLevel(until: () => bot.HasItem(ItemId.AJadeFigurine));
                bot.PickUpNearby(30);
                if (bot.HasItem(ItemId.AJadeFigurine))
                    break;
            }

            if (!bot.HasItem(ItemId.AJadeFigurine))
                throw new NavigationStuckException("No Jade Figurine yet.");
        }

        bot.TravelTo(bot.Town);
        if (bot.HasItem(ItemId.AJadeFigurine))
            bot.TalkTo(MonsterId.Meshif2, speech: 6);
        for (var talk = 0; talk < 3 && bot.HasItem(ItemId.TheGoldenBird); talk++)
            bot.TalkTo(MonsterId.Alkor, speech: 6);
        if (!bot.HasItem(ItemId.PotionOfLife))
            bot.TalkTo(MonsterId.Alkor, speech: 6);
        if (bot.ReadItems().FirstOrDefault(i => i.Class == ItemId.PotionOfLife && i.Location == ItemLocation.Inventory) is { } potion)
        {
            _acts.OpenInventory();
            _acts.RightClickInInventory(potion);
            Services.Clock.Sleep(TimeSpan.FromMilliseconds(600), "GoldenBirdQuest.Run");
            _acts.ClosePanels();
            q.Log("Drank the Potion of Life.");
        }

        _acts.ProofQuestLog($"{Quest} ({bot.QuestState(Quest)})");
    }
}
