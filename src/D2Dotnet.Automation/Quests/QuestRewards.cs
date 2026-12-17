using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Quests;

/// <summary>
/// The quests' rewards: the talk one is given in, with the room made for it first and what came checked after, and which
/// still wait, as a player says it, in this difficulty and (as last seen, kept on disk) in the others.
/// </summary>
/// <param name="services">What the quests' steps are taken with.</param>
/// <param name="folder">Where the rewards waiting in each difficulty are kept; null: they are not.</param>
public sealed class QuestRewards(QuestServices services, DataFolder? folder = null)
{
    private static readonly TimeSpan Comes = TimeSpan.FromSeconds(2);

    // What the givers hand over in one talk that needs room (QUESTS_CreateItem lays what does not fit at her feet).
    private static (int Width, int Height, int Count, Func<Item, bool> Is)? Handed(MonsterId giver) => giver switch
    {
        MonsterId.QualKehk => (3, 1, 3, i => i.Class is ItemId.TalRune or ItemId.RalRune or ItemId.OrtRune),
        MonsterId.Malah => (2, 2, 1, i => i.Class == ItemId.ScrollOfResistance),
        _ => null,
    };

    /// <summary>
    /// True for a reward given on an anvil, for an item handed over (Charsi's imbue, Larzuk's sockets, Anya's name): a talk
    /// leaves it waiting, and the <see cref="Activities.RewardsActivity"/> takes it.
    /// </summary>
    public static bool IsGivenOnAnAnvil(QuestId quest) =>
        quest is QuestId.Act1ToolsOfTheTrade or QuestId.Act5SiegeOnHarrogath or QuestId.Act5BetrayalOfHarrogath;

    /// <summary>
    /// Talks to <paramref name="giver"/> for a reward: room for it first (Qual-Kehk's three runes, Malah's scroll), and after
    /// it what was handed over looked for, picked up when it lies at her feet, and told.
    /// </summary>
    public Task TalkAsync(MonsterId giver, int speech = 5, CancellationToken cancellationToken = default) =>
        services.Runner.RunAsync(Talk(giver, speech), cancellationToken: cancellationToken);

    /// <summary><see cref="TalkAsync"/> as a routine: the talk nested (the walk to the giver under it).</summary>
    /// <param name="giver">Who gives the reward.</param>
    /// <param name="speech">The speech line to wait for.</param>
    public Routine Talk(MonsterId giver, int speech = 5) => ct => TalkCore(giver, speech, ct);

    private async IAsyncEnumerable<RoutineMark> TalkCore(MonsterId giver, int speech, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (Handed(giver) is not { } handed)
        {
            await foreach (var mark in services.TalkTo(giver, new StrongBox<bool>(), speech)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            yield break;
        }

        yield return new RoutineMark($"room for {NameOf(giver)}'s reward");

        if (services.Acts.Room is { } room)
            await room.MakeRoomForAsync(handed.Width, handed.Height, cancellationToken: cancellationToken).ConfigureAwait(false);
        var had = services.ReadItems().Where(handed.Is).Select(i => i.Id).ToHashSet();
        List<Item> Came() => services.ReadItems().Where(i => handed.Is(i) && !had.Contains(i.Id)).ToList();
        await foreach (var mark in services.TalkTo(giver, new StrongBox<bool>(), speech)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        await services.Clock.UntilAsync(() => Came().Count >= handed.Count, Comes, "QuestRewards.Comes", cancellationToken).ConfigureAwait(false);
        if (Came().Any(i => i.Location == ItemLocation.Ground))
        {
            await foreach (var mark in services.PickUp(10)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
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
        QuestId.Act5PrisonOfIce => "Malah's scroll of resistance",
        QuestId.Act5BetrayalOfHarrogath => "Anya's name on an item",
        _ => TownNpcs.RewardGivers.TryGetValue(quest, out var giver) ? $"{NameOf(giver)}'s reward for {QuestTitles.Of(quest)}" : QuestTitles.Of(quest),
    };

    // What a reward still needs of her, when it waits for more than a talk.
    // (It said that the imbue needed a plain item with the boots for it in her bag.)
    private string Needs(QuestId quest) => quest switch
    {
        QuestId.Act1ToolsOfTheTrade => services.Acts.ImbueBases?.ForCharsi() is { } item
            ? $" (with the {NameWords.Of(item.Class.ToString())})" : " (needs a plain item without sockets)",
        QuestId.Act5SiegeOnHarrogath => services.Acts.SocketBases?.ForLarzuk() is { } made
            ? $" (with the {NameWords.Of(made.Class.ToString())})" : " (kept for a runeword's base)",
        QuestId.Act5BetrayalOfHarrogath => " (needs a rare, set or unique item)",
        _ => "",
    };

    /// <summary>
    /// One line of what is still owed: "Rewards waiting: Charsi's imbue (needs a plain item without sockets)" or "Rewards
    /// waiting: none", with what waited when she was last in another difficulty; this difficulty's kept for then.
    /// </summary>
    public string Line()
    {
        var here = Waiting();
        var line = "Rewards waiting: " + (here.Count == 0 ? "none" : string.Join(", ", here.Select(q => NameOf(q) + Needs(q))));
        if (folder is null || services.ReadPlayer()?.Name is not { Length: > 0 } her)
            return line + ".";
        var on = services.Acts.Act.Act.Difficulty;
        string PathOf(Difficulty difficulty) => folder.PathOf(StoreKey.ForCharacterDifficulty("rewards-waiting", her, difficulty), ".txt");
        try
        {
            DataFolder.WriteAllLines(PathOf(on), here.Select(q => q.ToString()));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // (Only a memory of the other difficulties.)
        }

        foreach (var other in Enum.GetValues<Difficulty>().Where(d => d != on))
        {
            var there = Kept(PathOf(other));
            if (there.Count > 0)
                line += $"; in {other}: {string.Join(", ", there.Select(NameOf))}";
        }

        return line + ".";
    }

    private static List<QuestId> Kept(string path)
    {
        try
        {
            return File.Exists(path) ? DataFolder.ReadAllLines(path).Where(l => Enum.TryParse<QuestId>(l, out _)).Select(Enum.Parse<QuestId>).ToList() : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    // (The game's ids name Anya by her old name, and Cain and Tyrael by the act.)
    private static string NameOf(MonsterId giver) => giver switch
    {
        MonsterId.Drehya => "Anya",
        MonsterId.QualKehk => "Qual-Kehk",
        _ => giver.ToString().TrimEnd('1', '2', '3', '4', '5', '6').Replace("Deckard", "", StringComparison.Ordinal),
    };
}
