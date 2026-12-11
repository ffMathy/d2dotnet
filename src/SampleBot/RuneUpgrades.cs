using D2Dotnet.Automation.World;
using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;

/// <summary>
/// With the stash full, runes and gems combined in the Horadric Cube into fewer, higher ones (cubemain.txt): 3 of a rune
/// into the next one (El to Ort with no gem; Thul to Lem with a gem as well, a chipped one up to Hel, then flawed), and
/// 3 of a gem into the next grade (chipped to perfect). <see cref="Reserve"/> of each kept as it is for runewords and
/// the cube's rejuvenations. The stash had filled up with runes (19 Nef, 17 Eth, 14 Tal, 11 Ith, 11 Tir, 10 El among
/// 85 items): nothing more could be stashed, the inventory filled with what was carried on, and nothing was picked up
/// any more.
/// </summary>
// Stage 38 of docs/architecture.md: the library's Town.CubeUpgrades (Bot.CubeUpgrades); the members below forward to it
// until stage 69.
internal static class RuneUpgrades
{
    /// <summary>Of each rune and gem, kept as it is (runewords take one or two of a kind).</summary>
    public const int Reserve = D2Dotnet.Automation.Town.CubeUpgrades.Reserve;

    /// <summary>The stash counts as full with fewer free cells than this (of its 100).</summary>
    public const int FullBelow = D2Dotnet.Automation.Town.CubeUpgrades.FullBelow;

    // The recipes moved to D2Dotnet.Data.CubeRecipes (stage 11): Recipes and IsGem forward to it.

    /// <summary>The recipes, runes (the lowest first: what each makes may round out the next) before gems.</summary>
    public static IReadOnlyList<CubeUpgrade> Recipes => CubeRecipes.Upgrades;

    /// <summary>A gem of any grade, skulls included.</summary>
    public static bool IsGem(ItemId item) => CubeRecipes.IsGem(item);

    /// <summary>The free cells of the stash's personal tab (of 100).</summary>
    public static int StashFreeCells(IEnumerable<Item> items) => D2Dotnet.Automation.Town.CubeUpgrades.StashFreeCells(items);

    /// <summary>
    /// The next recipe the runes and gems owned (by kind, carried and stashed) make, with <see cref="Reserve"/> of the
    /// main input left over; the gem a rune wants may be the last of its kind.
    /// </summary>
    public static CubeUpgrade? Next(IReadOnlyDictionary<ItemId, int> owned, IReadOnlySet<CubeUpgrade>? skipped = null) =>
        D2Dotnet.Automation.Town.CubeUpgrades.Next(owned, skipped);

    /// <summary>
    /// With the stash full, combines the surplus runes and gems, carried and stashed. The cube must be carried; the
    /// inputs go in a recipe at a time, taken from the stash when not carried.
    /// </summary>
    public static Task RunAsync(Bot bot, CancellationToken cancellationToken = default) => bot.CubeUpgrades.RunAsync(cancellationToken: cancellationToken);
}
