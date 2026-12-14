using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>The Horadric Cube's recipe that puts sockets in a plain base (cubemain.txt, output <c>useitem</c> with the <c>sock</c> mod, 1 to 6).</summary>
/// <param name="Type">The item type it takes (itemtypes.txt: <c>weap</c>, <c>tors</c>, <c>helm</c>, <c>shld</c>), normal and without sockets.</param>
/// <param name="First">The first rune.</param>
/// <param name="Second">The second rune.</param>
/// <param name="Gem">The perfect gem.</param>
public sealed record SocketRecipe(string Type, ItemId First, ItemId Second, ItemId Gem)
{
    /// <summary>What goes in beside the base.</summary>
    public IReadOnlyList<ItemId> Inputs => [First, Second, Gem];
}

/// <summary>
/// How many sockets a base can have and the two ways a plain one gets them: Larzuk's reward (the most its item level
/// allows, for a normal or superior one) and the Horadric Cube (a roll of one to six, what is above the most counting as the
/// most). Maxroll's sockets page has the same: https://maxroll.gg/d2/items/sockets.
/// </summary>
public sealed class SocketRules(GameDatabase data)
{
    /// <summary>The cube's socket recipes (a low quality or a superior item is not taken: the input is <c>nor</c>).</summary>
    public static IReadOnlyList<SocketRecipe> Recipes { get; } =
    [
        new("weap", ItemId.RalRune, ItemId.AmnRune, ItemId.PerfectAmethyst),
        new("tors", ItemId.TalRune, ItemId.ThulRune, ItemId.PerfectTopaz),
        new("helm", ItemId.RalRune, ItemId.ThulRune, ItemId.PerfectSapphire),
        new("shld", ItemId.TalRune, ItemId.AmnRune, ItemId.PerfectRuby),
    ];

    /// <summary>The most sockets <paramref name="item"/> can have at <paramref name="itemLevel"/>: the least of the base's and its type's.</summary>
    public int Cap(ItemInfo item, int itemLevel)
    {
        ArgumentNullException.ThrowIfNull(item);
        return data.ItemTypes.Find(item.Type) is { } type ? Math.Min(item.MaxSockets, type.MaxSockets.At(itemLevel)) : 0;
    }

    /// <summary>The caps <paramref name="item"/> can have with its item level not known: each one between <paramref name="least"/> and <paramref name="most"/>.</summary>
    public IReadOnlyList<int> Caps(ItemInfo item, int least, int most = 99)
    {
        ArgumentNullException.ThrowIfNull(item);
        return data.ItemTypes.Find(item.Type) is not { } type
            ? []
            : new[] { least, type.MaxSockets.LowUpTo + 1, type.MaxSockets.MiddleUpTo + 1 }.Where(l => l >= least && l <= most).Select(l => Cap(item, l)).Distinct().ToList();
    }

    /// <summary>
    /// The least item level of what drops or is sold in the difficulty: its easiest area's monsters (a normal item has its
    /// monster's level: 36 in Nightmare, 67 in Hell; the shops' goods are the character's level and more).
    /// </summary>
    public int LeastItemLevel(Difficulty difficulty) =>
        difficulty == Difficulty.Normal ? 1 : data.Levels.Select(l => l.MonsterLevelIn(difficulty)).Where(l => l > 0).DefaultIfEmpty(1).Min();

    /// <summary>The chance that the cube gives exactly <paramref name="sockets"/> to a base that can have <paramref name="cap"/>.</summary>
    public static double CubeChance(int cap, int sockets) =>
        sockets < 1 || sockets > cap ? 0 : sockets < cap ? 1 / 6.0 : Math.Max(0, 7 - cap) / 6.0;

    /// <summary>The cube's recipe for <paramref name="item"/>, or null when there is none for its type.</summary>
    public SocketRecipe? RecipeFor(ItemInfo item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.MaxSockets > 0 ? Recipes.FirstOrDefault(r => data.IsItemType(item.Type, r.Type)) : null;
    }
}
