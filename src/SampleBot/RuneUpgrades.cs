using D2Dotnet;
using D2Dotnet.Game;

/// <summary>
/// With the stash full, runes and gems combined in the Horadric Cube into fewer, higher ones (cubemain.txt): 3 of a rune
/// into the next one (El to Ort with no gem; Thul to Lem with a gem as well, a chipped one up to Hel, then flawed), and
/// 3 of a gem into the next grade (chipped to perfect). <see cref="Reserve"/> of each kept as it is for runewords and
/// the cube's rejuvenations. The stash had filled up with runes (19 Nef, 17 Eth, 14 Tal, 11 Ith, 11 Tir, 10 El among
/// 85 items): nothing more could be stashed, the inventory filled with what was carried on, and nothing was picked up
/// any more.
/// </summary>
internal static class RuneUpgrades
{
    /// <summary>Of each rune and gem, kept as it is (runewords take one or two of a kind).</summary>
    public const int Reserve = 2;

    /// <summary>The stash counts as full with fewer free cells than this (of its 100).</summary>
    public const int FullBelow = 12;

    // The most transmutes in a town visit (each about 8 s; the first visit has the most to do).
    private const int MaxTransmutes = 60;

    /// <summary>A recipe: three of <see cref="Main"/> (and the gem, if any) into <see cref="Output"/>.</summary>
    public sealed record Recipe(ItemId Main, ItemId? Gem, ItemId Output)
    {
        public IReadOnlyList<ItemId> Inputs => Gem is { } gem ? [Main, Main, Main, gem] : [Main, Main, Main];
    }

    // Gem colours by their chipped grade (chipped, flawed, standard, flawless, perfect follow it).
    private static readonly ItemId[] Colours =
        [ItemId.ChippedAmethyst, ItemId.ChippedTopaz, ItemId.ChippedSapphire, ItemId.ChippedEmerald, ItemId.ChippedRuby, ItemId.ChippedDiamond, ItemId.ChippedSkull];

    // The gem each rune from Thul to Lem wants with it (cubemain.txt).
    private static readonly (ItemId Rune, ItemId Gem)[] RuneGems =
    [
        (ItemId.ThulRune, ItemId.ChippedTopaz), (ItemId.AmnRune, ItemId.ChippedAmethyst), (ItemId.SolRune, ItemId.ChippedSapphire),
        (ItemId.ShaelRune, ItemId.ChippedRuby), (ItemId.DolRune, ItemId.ChippedEmerald), (ItemId.HelRune, ItemId.ChippedDiamond),
        (ItemId.IoRune, ItemId.FlawedTopaz), (ItemId.LumRune, ItemId.FlawedAmethyst), (ItemId.KoRune, ItemId.FlawedSapphire),
        (ItemId.FalRune, ItemId.FlawedRuby), (ItemId.LemRune, ItemId.FlawedEmerald),
    ];

    /// <summary>The recipes, runes (the lowest first: what each makes may round out the next) before gems.</summary>
    public static readonly IReadOnlyList<Recipe> Recipes =
    [
        .. Enumerable.Range(0, ItemId.OrtRune - ItemId.ElRune + 1).Select(n => new Recipe(ItemId.ElRune + n, null, ItemId.ElRune + n + 1)),
        .. RuneGems.Select(r => new Recipe(r.Rune, r.Gem, r.Rune + 1)),
        .. Colours.SelectMany(c => Enumerable.Range(0, 4).Select(g => new Recipe(c + g, null, c + g + 1))),
    ];

    /// <summary>A gem of any grade, skulls included.</summary>
    public static bool IsGem(ItemId item) => Colours.Any(c => item >= c && item <= c + 4);

    /// <summary>The free cells of the stash's personal tab (of 100).</summary>
    public static int StashFreeCells(IEnumerable<Item> items) =>
        100 - items.Where(i => i.Location == ItemLocation.Stash).Sum(i => (i.Info?.InventoryWidth ?? 1) * (i.Info?.InventoryHeight ?? 1));

    /// <summary>
    /// The next recipe the runes and gems owned (by kind, carried and stashed) make, with <see cref="Reserve"/> of the
    /// main input left over; the gem a rune wants may be the last of its kind.
    /// </summary>
    public static Recipe? Next(IReadOnlyDictionary<ItemId, int> owned, IReadOnlySet<Recipe>? skipped = null) =>
        Recipes.FirstOrDefault(r => skipped?.Contains(r) != true
            && owned.GetValueOrDefault(r.Main) >= Reserve + 3 && (r.Gem is not { } gem || owned.GetValueOrDefault(gem) >= 1));

    /// <summary>
    /// With the stash full, combines the surplus runes and gems, carried and stashed. The cube must be carried; the
    /// inputs go in a recipe at a time, taken from the stash when not carried.
    /// </summary>
    public static void Run(Bot bot)
    {
        if (!bot.HasItem(ItemId.HoradricCube))
            return;
        var free = StashFreeCells(bot.Reader.ReadInventory().Items);
        if (free >= FullBelow)
            return;
        Bot.Log($"The stash is full ({free} cells free): runes and gems combined in the cube.");
        var made = 0;
        // Recipes whose inputs could not be had (no room in the inventory to take them from the stash): left out, and
        // tried again once another has freed cells.
        var skipped = new HashSet<Recipe>();
        while (made < MaxTransmutes)
        {
            var items = bot.Reader.ReadInventory().Items;
            var owned = items.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Stash or ItemLocation.StackedStash)
                .GroupBy(i => i.Class).ToDictionary(g => g.Key, g => g.Count());
            var recipe = Next(owned, skipped);
            if (recipe is null)
                break;

            // What is missing from the inventory, from the stash.
            var missing = new List<Item>();
            foreach (var kind in recipe.Inputs.GroupBy(i => i))
            {
                var carried = items.Count(i => i.Location == ItemLocation.Inventory && i.Class == kind.Key);
                missing.AddRange(items.Where(i => i.Location is ItemLocation.Stash or ItemLocation.StackedStash && i.Class == kind.Key).Take(Math.Max(0, kind.Count() - carried)));
            }

            if (missing.Count > 0)
            {
                StashPanel.Take(bot, missing, "for the cube");
                bot.ClosePanels();
                var now = bot.Reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
                if (recipe.Inputs.GroupBy(i => i).Any(k => now.Count(i => i.Class == k.Key) < k.Count()))
                {
                    skipped.Add(recipe);
                    continue;
                }
            }

            Bot.Log($"The Horadric Cube: {string.Join(", ", recipe.Inputs)} into a {recipe.Output} ({owned.GetValueOrDefault(recipe.Main)} {recipe.Main} owned, {Reserve} kept).");
            try
            {
                HoradricCube.Transmute(bot, recipe.Inputs, recipe.Output, makeRoom: false);
            }
            catch (Stuck stuck)
            {
                bot.Failure($"Combining {recipe.Main}s in the cube failed: {stuck.Message}");
                return;
            }

            made++;
            skipped.Clear();
        }

        if (made > 0)
        {
            bot.Proof("runes and gems combined");
            Bot.Log($"Combined runes and gems in the cube {made} times: the stash now has {StashFreeCells(bot.Reader.ReadInventory().Items)} cells free.");
        }
    }
}
