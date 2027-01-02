using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Learned;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests;

/// <summary>
/// The quests' rewards: the talk one is given in, with the room made for it first and what came checked after, and which
/// still wait, as a player says it, in this difficulty and in the others.
/// </summary>
/// <param name="services">What the quests' steps are taken with.</param>
/// <param name="elsewhere">The rewards waiting in the other difficulties; null: they are not told.</param>
public sealed class QuestRewards(QuestServices services, WaitingRewards? elsewhere = null)
{
    private readonly StepScope _steps = new();

    private static readonly TimeSpan Comes = TimeSpan.FromSeconds(2);

    // What the givers hand over in one talk that needs room (QUESTS_CreateItem lays what does not fit at their feet).
    private static (int Width, int Height, int Count, Func<Item, bool> Is)? Handed(MonsterId giver) => giver switch
    {
        MonsterId.QualKehk => (3, 1, 3, i => i.Class is ItemId.TalRune or ItemId.RalRune or ItemId.OrtRune),
        MonsterId.Malah => (2, 2, 1, i => i.Class == ItemId.ScrollOfResistance),
        // (A rare item of the character's class, up to a two-handed weapon's size.)
        MonsterId.Drehya => (2, 4, 1, i => i.Quality is ItemQuality.Rare or ItemQuality.Magic),
        _ => null,
    };

    /// <summary>
    /// True for a reward given on an anvil, for an item handed over (Charsi's imbue, Larzuk's sockets, Anya's name): a talk
    /// leaves it waiting, and the <see cref="Activities.RewardsActivity"/> takes it.
    /// </summary>
    public static bool IsGivenOnAnAnvil(QuestId quest) =>
        quest is QuestId.Act1ToolsOfTheTrade or QuestId.Act5SiegeOnHarrogath or QuestId.Act5BetrayalOfHarrogath;

    /// <summary>
    /// True for a quest that closes with the journey to the next act, not with a talk: Sisters to the Slaughter waits on
    /// Warriv until they take them east (the TravelEast quest does it). A talk with them left it waiting 30 s for every
    /// character that killed Andariel (Brakka, Sereth: "The Act1SistersToTheSlaughter reward could not be collected",
    /// run3735 21:57:35, 20 December 2026), and the journey closed it.
    /// </summary>
    public static bool IsGivenByTheJourney(QuestId quest) => quest is QuestId.Act1SistersToTheSlaughter;

    /// <summary>
    /// Talks to <paramref name="giver"/> for a reward: room for it first (Qual-Kehk's three runes, Malah's scroll), and after
    /// it what was handed over looked for, picked up when it lies at their feet, and told.
    /// </summary>
    // (The talk nested, the walk to the giver under it.)
    public async Task TalkAsync(MonsterId giver, int speech = 5, CancellationToken cancellationToken = default)
    {
        if (Handed(giver) is not { } handed)
        {
            await services.TalkToAsync(giver, speech, cancellationToken: cancellationToken).ConfigureAwait(false);
            return;
        }

        await TakeAsync(giver, handed, speech, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Talks to <paramref name="giver"/> for an item of a quest, one cell big (Malah's potion for Anya): room for it first, and picked up
    /// when it lies at their feet all the same.
    /// </summary>
    /// <param name="giver">Who hands it over.</param>
    /// <param name="item">What is handed over.</param>
    /// <param name="speech">The seconds of speech sat through.</param>
    /// <param name="cancellationToken">Stops it.</param>
    // (With no cell free Malah's potion fell to the ground: "Malah gave no thawing potion", and the quest was begun again, run3883 23:55:25.)
    public Task TakeFromAsync(MonsterId giver, ItemId item, int speech = 5, CancellationToken cancellationToken = default) =>
        TakeAsync(giver, (1, 1, 1, i => i.Class == item), speech, cancellationToken);

    // What the bag has to have room for, by its size alone.
    private static Item Gift(int width, int height) =>
        new() { Info = new ItemInfo(default, ItemKind.Misc, "reward", "", "", "", "", "", "", width, height, 0, 0) };

    private async Task TakeAsync(MonsterId giver, (int Width, int Height, int Count, Func<Item, bool> Is) handed, int speech, CancellationToken cancellationToken)
    {
        await _steps.MarkAsync($"room for {NameOf(giver)}'s reward", cancellationToken).ConfigureAwait(false);

        if (services.Acts.Bus is { } bus)
        {
            Task MakeRoomAsync() => bus.InvokeAsync(new Items.MakeRoom(handed.Width, handed.Height), cancellationToken);
            await MakeRoomAsync().ConfigureAwait(false);
            // (No room by moving things together: what the bag holds is sold and stashed first, as the givers are in town. Anya's rare gift fell to the
            // ground beside a bag full of finds and was left there, for Thornwyn, Kessra and Osmund; run4116 21:56:54, 25 December 2026.)
            bool Lacking() => services.Player().Area.IsTown() && !Items.InventoryRoom.Fits(services.ReadItems(), handed.Width, handed.Height);
            // (Parking leaves cells free all over the bag: what stays is moved together after it. Two Grand Charms parked, and still no block for Anya's
            // shield; run4666 10:57:30, 2 January 2027.)
            async Task ParkAsync()
            {
                QuestSteps.Log(services.Logger, $"No room for {NameOf(giver)}'s reward: what may go out of the bag is parked in the stash.");
                if (await bus.InvokeAsync<bool>(new Town.ParkInStash([Gift(handed.Width, handed.Height)], new HashSet<UnitId>()), cancellationToken).ConfigureAwait(false) && Lacking())
                    await MakeRoomAsync().ConfigureAwait(false);
            }

            // (Charms in all but two cells, nothing to sell: parked for the while. Malah lays no scroll on the ground as Anya does their gift: with no room
            // four talks brought nothing, run4525 16:56:35-16:57:30, 30 December 2026; with some made between two talks it came in the second, run4255
            // 13:21:10-13:21:14.)
            if (Lacking())
                await ParkAsync().ConfigureAwait(false);

            if (Lacking())
            {
                QuestSteps.Log(services.Logger, $"No room for {NameOf(giver)}'s reward: the bag is emptied first.");
                await bus.InvokeAsync(new Town.VisitTown(Town.TownVisitProfile.Selling), cancellationToken).ConfigureAwait(false);
                await MakeRoomAsync().ConfigureAwait(false);
                // (The visit carries again what was parked: its charms took the room back just before the talk, and the gift was left lying, for
                // Kessra's three runes too; run4516 14:30:02-14:30:19, 30 December 2026.)
                if (Lacking())
                    await ParkAsync().ConfigureAwait(false);
            }
        }

        var had = services.ReadItems().Where(handed.Is).Select(i => i.Id).ToHashSet();
        List<Item> Came() => services.ReadItems().Where(i => handed.Is(i) && !had.Contains(i.Id)).ToList();
        await services.TalkToAsync(giver, speech, cancellationToken: cancellationToken).ConfigureAwait(false);
        await services.Clock.UntilAsync(() => Came().Count >= handed.Count, Comes, "QuestRewards.Comes", cancellationToken).ConfigureAwait(false);
        if (Came().Any(i => i.Location == ItemLocation.Ground))
        {
            await services.PickUpAsync(10, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        var came = Came();
        var left = came.Count(i => i.Location == ItemLocation.Ground);
        QuestSteps.Log(services.Logger, came.Count == 0 ? $"{NameOf(giver)} gave nothing."
            : $"{NameOf(giver)} gave {string.Join(", ", came.Select(i => i.Class))}{(left > 0 ? $"; {left} still on the ground" : "")}.");
    }

    /// <summary>The rewards waiting in this difficulty, in quest order.</summary>
    public IReadOnlyList<QuestId> Waiting() =>
        TownNpcs.RewardGivers.Keys.Where(q => (services.QuestState(q) & QuestStatus.RewardPending) != 0).ToList();

    /// <summary>The reward of <paramref name="quest"/> as a player says it: "Charsi's imbue", "Qual-Kehk's runes".</summary>
    public static string NameOf(QuestId quest) => quest switch
    {
        QuestId.Act1ToolsOfTheTrade => "Charsi's imbue",
        QuestId.Act4HellForge => "the Hellforge's rune",
        QuestId.Act4TheFallenAngel => "Tyrael's skill points",
        QuestId.Act5SiegeOnHarrogath => "Larzuk's sockets",
        QuestId.Act5RescueOnMountArreat => "Qual-Kehk's runes",
        QuestId.Act5PrisonOfIce => "Malah's scroll of resistance or Anya's gift",
        QuestId.Act5BetrayalOfHarrogath => "Anya's name on an item",
        _ => TownNpcs.RewardGivers.TryGetValue(quest, out var giver) ? $"{NameOf(giver)}'s reward for {QuestTitles.Of(quest)}" : QuestTitles.Of(quest),
    };

    // What a reward still needs of them, when it waits for more than a talk.
    // (It said that the imbue needed a plain item with the boots for it in their bag.)
    private string Needs(QuestId quest) => quest switch
    {
        QuestId.Act1ToolsOfTheTrade => services.Acts.ImbueBases?.ForCharsi() is { } item
            ? $" (with the {NameWords.Of(item.Class.ToString())})" : " (needs a plain item without sockets)",
        QuestId.Act5SiegeOnHarrogath => services.Acts.SocketBases?.ForLarzuk() is { } made
            ? $" (with the {NameWords.Of(made.Class.ToString())})" : " (kept for a runeword's base)",
        QuestId.Act5BetrayalOfHarrogath => " (needs a rare, set or unique item without a name on it)",
        _ => "",
    };

    /// <summary>
    /// One line of what is still owed: "Rewards waiting: Charsi's imbue (needs a plain item without sockets)" or "Rewards
    /// waiting: none", with what waits in the other difficulties.
    /// </summary>
    public string Line()
    {
        var here = Waiting();
        var line = "Rewards waiting: " + (here.Count == 0 ? "none" : string.Join(", ", here.Select(q => NameOf(q) + Needs(q))));
        if (elsewhere is null)
            return line + ".";
        var on = services.Acts.Act.Act.Difficulty;
        foreach (var other in Enum.GetValues<Difficulty>().Where(d => d != on))
        {
            var there = elsewhere.In(other);
            if (there.Count > 0)
                line += $"; in {other}: {string.Join(", ", there.Select(NameOf))}";
        }

        return line + ".";
    }


    // (The game's ids name Anya by their old name, and Cain and Tyrael by the act.)
    private static string NameOf(MonsterId giver) => giver switch
    {
        MonsterId.Drehya => "Anya",
        MonsterId.QualKehk => "Qual-Kehk",
        _ => giver.ToString().TrimEnd('1', '2', '3', '4', '5', '6').Replace("Deckard", "", StringComparison.Ordinal),
    };
}
