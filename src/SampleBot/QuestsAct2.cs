using D2Dotnet;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Screen;

/// <summary>
/// A quest item from a container at the end of a level: see the library's <see cref="D2Dotnet.Automation.Quests.FetchQuest"/>
/// and its Act 2 classes.
/// </summary>
// Stage 55 of docs/architecture.md: moved to the library's Quests.FetchQuest, on QuestSteps' Travel and FetchFrom; the
// list's three are Quests.Act2.FetchHoradricCube, FetchStaffOfKings and TaintedSun, each done as the list's lambda said.
// A forwarder until stage 69 (its place, its id and its title are the list's).
internal sealed class FetchQuestItem(QuestId id, ItemId item) : IQuest
{
    public QuestId Id => id;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => RunOf(bot).IsDone(MovedQuests.Context);

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => RunOf(bot).RunAsync(MovedQuests.Context, cancellationToken);

    // The fetch made anew round the bot asking (it keeps nothing of its own), by the item it fetches.
    private D2Dotnet.Automation.Quests.FetchQuest RunOf(Bot bot) => item switch
    {
        ItemId.HoradricCube => new D2Dotnet.Automation.Quests.Act2.FetchHoradricCube(bot.QuestServices),
        ItemId.StaffOfKings => new D2Dotnet.Automation.Quests.Act2.FetchStaffOfKings(bot.QuestServices),
        ItemId.AmuletOfTheViper => new D2Dotnet.Automation.Quests.Act2.TaintedSun(bot.QuestServices),
        _ => throw new ArgumentOutOfRangeException(nameof(item), item, "No Act 2 fetch of this item."),
    };
}

/// <summary>The Horadric Staff: see the library's <see cref="D2Dotnet.Automation.Quests.Act2.HoradricStaff"/>.</summary>
// Stage 55 of docs/architecture.md: the hand-put cube clicks gave way to the library's QuestSteps.Transmute with
// CubeRecipes.HoradricStaff (the cube service of stage 38), in Quests.Act2.HoradricStaff. A forwarder until stage 69.
internal sealed class TransmuteStaffQuest : IQuest
{
    public QuestId Id => QuestId.Act2TheHoradricStaff;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => new D2Dotnet.Automation.Quests.Act2.HoradricStaff(bot.QuestServices).IsDone(MovedQuests.Context);

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => new D2Dotnet.Automation.Quests.Act2.HoradricStaff(bot.QuestServices).RunAsync(MovedQuests.Context, cancellationToken);
}

/// <summary>The Arcane Sanctuary and the Summoner: see the library's <see cref="D2Dotnet.Automation.Quests.Act2.TheSummoner"/>.</summary>
// Stage 55 of docs/architecture.md: moved verbatim to the library's Quests.Act2.TheSummoner (and Act2.ToCanyon to
// Quests.Act2.ArcaneSanctuary.ToCanyon). A forwarder until stage 69.
internal sealed class SummonerQuest : IQuest
{
    private static D2Dotnet.Automation.Quests.Act2.TheSummoner RunOf(Bot bot) => new(bot.QuestServices, bot);

    public QuestId Id => QuestId.Act2TheSummoner;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => RunOf(bot).IsDone(MovedQuests.Context);

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => RunOf(bot).RunAsync(MovedQuests.Context, cancellationToken);
}

/// <summary>The Seven Tombs: see the library's <see cref="D2Dotnet.Automation.Quests.Act2.SevenTombs"/>.</summary>
// Stage 55 of docs/architecture.md: moved verbatim to the library's Quests.Act2.SevenTombs (PlaceStaff and EnterLair with
// it). A forwarder until stage 69.
internal sealed class SevenTombsQuest : IQuest
{
    private static D2Dotnet.Automation.Quests.Act2.SevenTombs RunOf(Bot bot) => new(bot.QuestServices, bot);

    public QuestId Id => QuestId.Act2TheSevenTombs;

    public int MinimumLevel => 1;

    public bool IsDone(Bot bot) => RunOf(bot).IsDone(MovedQuests.Context);

    public Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => RunOf(bot).RunAsync(MovedQuests.Context, cancellationToken);
}

/// <summary>What the Act 2 quests share.</summary>
// Stage 55 of docs/architecture.md: moved verbatim to the library's Quests.Act2.StaffProgress and SevenTombs.TrueTomb;
// forwarders until stage 69 (Act2.ToCanyon moved to Quests.Act2.ArcaneSanctuary, its callers with it).
internal static class Act2
{
    public static bool HasStaff(Bot bot) => D2Dotnet.Automation.Quests.Act2.StaffProgress.HasStaff(bot);

    /// <summary>True once the staff is in the orifice (the Horadric Staff quest is done and the staff is gone).</summary>
    public static bool StaffPlaced(Bot bot) => D2Dotnet.Automation.Quests.Act2.StaffProgress.StaffPlaced(bot);

    /// <summary>The Horadric Staff made or used: its pieces are no longer wanted.</summary>
    public static bool StaffDone(Bot bot) => D2Dotnet.Automation.Quests.Act2.StaffProgress.StaffDone(bot);

    /// <summary>The tomb whose level places the Horadric Orifice.</summary>
    public static AreaId? TrueTomb(Bot bot) => D2Dotnet.Automation.Quests.Act2.SevenTombs.TrueTomb(bot);
}
