using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using System.Collections.Immutable;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests.Act3;

// Stage 56 of the architecture's migration: the SampleBot's LamEsensTomeQuest, GidbinnQuest and GoldenBirdQuest (QuestsAct3.cs) moved
// verbatim onto QuestActivity: the bot's calls became the seams' (InventoryPanel.Open and the right click on the potion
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
    private static readonly ImmutableArray<AreaId> Temples =
    [
        AreaId.RuinedTemple, AreaId.DisusedFane, AreaId.ForgottenReliquary, AreaId.ForgottenTemple, AreaId.RuinedFane, AreaId.DisusedReliquary,
    ];

    /// <summary>The quest through <paramref name="services"/>.</summary>
    public LamEsensTome(QuestServices services)
        : base(services)
    {
    }

    /// <inheritdoc/>
    public override bool NeedsNoOther => true;

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act3LamEsensTome;

    /// <inheritdoc/>
    protected override int LogLineShown => 1;

    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.Alkor];

    /// <summary>How Act 3's fetches reach their container: within 6, what it calls fought round it (Act3.FetchFrom).</summary>
    internal static FetchOptions Fetch(params ObjectId[] alsoPlacedAs) =>
        new() { AlsoPlacedAs = alsoPlacedAs, ArriveWithin = 6, FightWhatItCalls = true };

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        if (!bot.HasItem(ItemId.LamEsensTome))
        {
            bot.KeepQuestItem(ItemId.LamEsensTome);
            var temple = Temples.Where(t => bot.PresetPosition(ObjectId.LamEsensTome, t) is not null).Select(t => (AreaId?)t).FirstOrDefault()
                ?? throw new AutomationStoppedException("No Kurast temple places Lam Esen's Tome.");
            q.Log($"Lam Esen's Tome: in {temple}.");
            // (Its room in the bag before the temple: half a second of moving things about among ten at its door; run4657 07:41:56, 2 January 2027.)
            await bot.RoomForAsync(ItemId.LamEsensTome, cancellationToken).ConfigureAwait(false);
            await q.Steps.Travel(temple).RunAsync(cancellationToken).ConfigureAwait(false);
            // (Battlemaid Sarina and the temple's packs stand between, and none of them has to die for it: run4656 07:25:43-07:32:42, 2 January 2027, see RunPast.Hop.)
            bool Given() => bot.ReadItems().Any(i => i.Class == ItemId.LamEsensTome);
            if (bot.PresetPosition(ObjectId.LamEsensTome) is not { } stand
                || !await bot.SnatchAsync(ObjectId.LamEsensTome, stand, "stand of Lam Esen's Tome", Given, ItemId.LamEsensTome, cancellationToken).ConfigureAwait(false)
                || !bot.HasItem(ItemId.LamEsensTome))
                await q.Steps.FetchFrom(ObjectId.LamEsensTome, ItemId.LamEsensTome, Fetch()).RunAsync(cancellationToken).ConfigureAwait(false);
        }

        await bot.TravelAsync(bot.Town, cancellationToken).ConfigureAwait(false);
        await bot.TalkToAsync(MonsterId.Alkor, 6, cancellationToken: cancellationToken).ConfigureAwait(false);
        await Services.ProofQuestLogAsync($"{Quest} ({bot.QuestState(Quest)})", cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// The Blade of the Old Religion: the Gidbinn from its altar in the Flayer Jungle (fought for: the altar calls
/// Flayers), given to Ormus; the reward is a ring from them (and a free mercenary from Asheara).
/// </summary>
public sealed class BladeOfTheOldReligion : QuestActivity
{
    /// <summary>The quest through <paramref name="services"/>.</summary>
    public BladeOfTheOldReligion(QuestServices services)
        : base(services)
    {
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act3BladeOfTheOldReligion;

    /// <inheritdoc/>
    protected override int LogLineShown => 1;

    /// <inheritdoc/>
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.Ormus];

    // The steps after the Gidbinn is in Ormus's hands.
    private const QuestStatus Given = QuestStatus.InProgress1 | QuestStatus.InProgress2 | QuestStatus.InProgress3 | QuestStatus.InProgress4;

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        // Once Ormus has the Gidbinn the quest log says "Talk to Asheara" (a free mercenary), then "Talk to Ormus": their ring ends it.
        // Tried first when the Gidbinn is not carried (it may be given already); cheap, the character is in town.
        // (Only Asheara was gone back to, and the quest ended by the luck of a potion bought at Ormus's: Osmund, needing none, was sent
        // for a second Gidbinn, three tries and out of the game; run3918 13:26:21-13:27:50, 23 December 2026.)
        async Task EndAsync()
        {
            await bot.TalkToAsync(MonsterId.Asheara, 4, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!IsDone(q.Context) && (bot.QuestState(Quest) & Given) != 0)
                await bot.TalkToAsync(MonsterId.Ormus, 6, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (!bot.HasItem(ItemId.TheGidbinn) && bot.Player().Area == bot.Town)
        {
            await EndAsync().ConfigureAwait(false);
            if (IsDone(q.Context))
            {
                await Services.ProofQuestLogAsync($"{Quest} ({bot.QuestState(Quest)})", cancellationToken).ConfigureAwait(false);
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
                await bot.TravelAsync(bot.Town, cancellationToken).ConfigureAwait(false);
                await bot.TalkToAsync(MonsterId.Ormus, 6, cancellationToken: cancellationToken).ConfigureAwait(false);
                q.Log($"The Blade of the Old Religion after Ormus: {bot.QuestState(Quest)}.");
            }

            bot.KeepQuestItem(ItemId.TheGidbinn);
            q.Log("The Blade of the Old Religion: the Gidbinn in the Flayer Jungle.");
            // (The level may place another class of it: the Flayer Jungle's map has the Gidbinn's altar as its "decoy", 252.)
            await q.Steps.Travel(AreaId.FlayerJungle).FetchFrom(ObjectId.GidbinnAltar, ItemId.TheGidbinn, LamEsensTome.Fetch(ObjectId.GidbinnAltarDecoy)).RunAsync(cancellationToken).ConfigureAwait(false);
        }

        await bot.TravelAsync(bot.Town, cancellationToken).ConfigureAwait(false);
        await bot.TalkToAsync(MonsterId.Ormus, 6, cancellationToken: cancellationToken).ConfigureAwait(false);
        await EndAsync().ConfigureAwait(false);
        await Services.ProofQuestLogAsync($"{Quest} ({bot.QuestState(Quest)})", cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// The Golden Bird: a Jade Figurine (dropped by an Act 3 unique monster) to Meshif, who gives the Golden Bird; the bird
/// to Alkor, who makes a Potion of Life (+20 life for good) when talked to again; the potion drunk.
/// </summary>
public sealed class GoldenBird : QuestActivity
{
    private static readonly ImmutableArray<AreaId> Hunting = [AreaId.SpiderForest, AreaId.GreatMarsh, AreaId.FlayerJungle, AreaId.LowerKurast];

    // Alkor was asked for the potion with nothing left to hand over, and had none: a figurine is looked for after all.
    private bool _askedForNothing;

    /// <summary>The quest through <paramref name="services"/>.</summary>
    public GoldenBird(QuestServices services)
        : base(services)
    {
    }

    /// <inheritdoc/>
    public override QuestId Quest => QuestId.Act3TheGoldenBird;

    /// <inheritdoc/>
    protected override int LogLineShown => 1;

    /// <inheritdoc/>
    // (Named, so that a potion still owed is fetched at the next visit to town, then drunk: with none named the quest counted as done
    // and Thornwyn went to the High Council without its 20 life, run3868 19:08, 22 December 2026.)
    public override IReadOnlyList<MonsterId> RewardGivers => [MonsterId.Alkor];

    /// <inheritdoc/>
    protected override IReadOnlyList<ItemId> QuestItems => [ItemId.AJadeFigurine, ItemId.TheGoldenBird, ItemId.PotionOfLife];

    /// <inheritdoc/>
    public override bool IsDone(ActivityContext context) => base.IsDone(context) && !Services.HasItem(ItemId.PotionOfLife);

    /// <inheritdoc/>
    // (Picked up at 06:14:25 and carried through five of the act's quests and some thirty stops in town, the potion's 20 life waiting: run4572-4577, 31 December 2026.)
    public override bool OnlyHandsOver => !_notTaken && Carried && Services.Player().Area == Services.Town;

    private bool Carried => Services.HasItem(ItemId.AJadeFigurine) || Services.HasItem(ItemId.TheGoldenBird) || Services.HasItem(ItemId.PotionOfLife);

    // Tried, and still in the bag: from then on in its turn.
    private bool _notTaken;

    /// <inheritdoc/>
    protected override Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken) => RunStepsAsync(q, cancellationToken);

    /// <inheritdoc/>
    protected override async Task Steps(QuestContext q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var bot = Services;
        // (A figurine picked up sets InProgress2: with none carried it is handed over, and Alkor owes the potion. Thornwyn, with no
        // errand between the bird given and the next choice, was sent to hunt for a second figurine, run3867 18:54:07, 22 December 2026.)
        var nothingCarried = !Carried;
        var handedOver = nothingCarried && !_askedForNothing && (bot.QuestState(Quest) & QuestStatus.InProgress2) != 0;
        if (nothingCarried && !handedOver)
        {
            // The figurine drops from a unique monster: the wilderness explored until one is picked up.
            foreach (var area in Hunting)
            {
                q.Log($"The Golden Bird: hunting unique monsters for the Jade Figurine in {area}.");
                await bot.TravelAsync(area, cancellationToken).ConfigureAwait(false);
                // (The uniques alone: the rest drop none, and are passed by.)
                var field = bot.Acts.Field;
                if (field is not null)
                    field.OnlyWorth = Engagement.IsPrize;
                try
                {
                    await bot.ExploreAsync(() => bot.HasItem(ItemId.AJadeFigurine), cancellationToken: cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    if (field is not null)
                        field.OnlyWorth = null;
                }

                await bot.PickUpAsync(30, cancellationToken: cancellationToken).ConfigureAwait(false);
                if (bot.HasItem(ItemId.AJadeFigurine))
                    break;
            }

            if (!bot.HasItem(ItemId.AJadeFigurine))
                throw new NavigationStuckException("No Jade Figurine yet.");
        }

        await bot.TravelAsync(bot.Town, cancellationToken).ConfigureAwait(false);
        if (bot.HasItem(ItemId.AJadeFigurine))
            await bot.TalkToAsync(MonsterId.Meshif2, 6, cancellationToken: cancellationToken).ConfigureAwait(false);
        // Alkor takes the bird in one talk and gives the potion in a later one, in the same visit (diablo.fandom.com's walkthrough: no
        // need to leave town; maxroll.gg: several talks may be needed). Each is waited for until the potion or the quest log shows it
        // (3 s cap a talk that changed nothing).
        // (Room for the potion first: with none free it falls to the ground, as Malah's did, run3883 23:55:25.)
        await bot.Bus.InvokeAsync(new Items.MakeRoom(1, 1), cancellationToken).ConfigureAwait(false);
        for (var talk = 0; talk < 4 && !bot.HasItem(ItemId.PotionOfLife); talk++)
        {
            // (The bird gone from their bag is what the first talk does: on to the next at once. Waited out for 3 s by each of four characters,
            // the potion in the talk after it every time; run4114 20:22:28, 25 December 2026.)
            var bird = bot.HasItem(ItemId.TheGoldenBird);
            await bot.TalkToAsync(MonsterId.Alkor, 6, cancellationToken: cancellationToken).ConfigureAwait(false);
            await Services.Clock.UntilAsync(() => bot.HasItem(ItemId.PotionOfLife) || bot.QuestState(Quest).IsGoalMet()
                    || bird && !bot.HasItem(ItemId.TheGoldenBird), TimeSpan.FromSeconds(3),
                "GoldenBird.Potion", cancellationToken).ConfigureAwait(false);
        }

        _askedForNothing = handedOver && !bot.HasItem(ItemId.PotionOfLife) && !IsDone(q.Context);
        if (bot.ReadItems().FirstOrDefault(i => i.Class == ItemId.PotionOfLife && i.Location == ItemLocation.Inventory) is { } potion)
        {
            await Services.OpenInventoryAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            Services.RightClickInInventory(potion);
            // (Until it is drunk, gone from their items; 600 ms, the fixed wait it was, caps a click the game did not take.)
            await Services.Clock.UntilAsync(() => bot.ReadItems().All(i => i.Id != potion.Id), TimeSpan.FromMilliseconds(600), "GoldenBirdQuest.Run",
                cancellationToken).ConfigureAwait(false);
            Services.ClosePanels();
            q.Log("Drank the Potion of Life.");
        }

        _notTaken = Carried;

        await Services.ProofQuestLogAsync($"{Quest} ({bot.QuestState(Quest)})", cancellationToken).ConfigureAwait(false);
    }
}
