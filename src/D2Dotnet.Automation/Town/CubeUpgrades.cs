using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Town;

// Stage 38 of the architecture's migration: the SampleBot's RuneUpgrades (Run, Next, StashFreeCells, Reserve, FullBelow and the
// most transmutes a visit), moved verbatim with its comments. The recipes are D2Dotnet.Data.CubeRecipes (stage 11); the
// inputs come out of the stash through the StashService and go through the HoradricCube.

/// <summary>
/// With the stash full, runes and gems combined in the Horadric Cube into fewer, higher ones (cubemain.txt): 3 of a rune
/// into the next one (El to Ort with no gem; Thul to Lem with a gem as well, a chipped one up to Hel, then flawed), and
/// 3 of a gem into the next grade (chipped to perfect). <see cref="Reserve"/> of each kept as it is for runewords and
/// the cube's rejuvenations. The stash had filled up with runes (19 Nef, 17 Eth, 14 Tal, 11 Ith, 11 Tir, 10 El among
/// 85 items): nothing more could be stashed, the inventory filled with what was carried on, and nothing was picked up
/// any more. Whether or not it is full, the runes a runeword worth making lacks are made of the others (<see cref="Runewords"/>).
/// </summary>
public sealed partial class CubeUpgrades
{
    /// <summary>Of each rune and gem, kept as it is (runewords take one or two of a kind).</summary>
    public const int Reserve = 2;

    /// <summary>The stash counts as full with fewer free cells than this (of its 100).</summary>
    public const int FullBelow = 12;

    // The most transmutes in a town visit (each about 8 s; the first visit has the most to do).
    private const int MaxTransmutes = 60;

    /// <summary>The gems kept for the cube's socket recipes; null: none is.</summary>
    public Items.ISocketBases? SocketBases { get; init; }

    /// <summary>The crafts worth making, whose perfect gem is made up to; null: none is.</summary>
    public Items.CraftPlanner? Crafts { get; init; }

    /// <summary>What the character wants now: the runes of a runeword aimed at are left. Null: <see cref="Reserve"/> of each alone.</summary>
    public Items.IWishList? Wishes { get; init; }

    /// <summary>The runewords whose lacking runes are made of the others owned; null: none is.</summary>
    public Items.RunewordPlanner? Runewords { get; init; }

    /// <summary>What a runeword must add for its lacking runes to be made: as much as for a run to the Countess for them.</summary>
    public const double WorthCubing = 30;

    private readonly GameReader _reader;
    private readonly ITransmuter _cube;
    private readonly Wolverine.IMessageBus _bus;
    private readonly TownServiceRoles _roles;
    private readonly ILogger _logger;

    /// <summary>The upgrades made in <paramref name="cube"/>, their inputs taken from the stash through <paramref name="bus"/>.</summary>
    /// <param name="reader">The runes and gems carried and stashed.</param>
    /// <param name="cube">The Horadric Cube.</param>
    /// <param name="bus">The commands' bus, to take the inputs out of the stash.</param>
    /// <param name="roles">The roles that were the SampleBot's (them, the town, what the character carries, the cursor, the panels, the clicks, the pictures).</param>
    /// <param name="logger">The log lines.</param>
    public CubeUpgrades(GameReader reader, ITransmuter cube, Wolverine.IMessageBus bus, TownServiceRoles roles, ILogger<CubeUpgrades>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(cube);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(roles);
        (_reader, _cube, _bus, _roles) = (reader, cube, bus, roles);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The recipes, runes (the lowest first: what each makes may round out the next) before gems.</summary>
    public static IReadOnlyList<CubeUpgrade> Recipes => CubeRecipes.Upgrades;

    /// <summary>The free cells of the stash's personal tab (of 100).</summary>
    public static int StashFreeCells(IEnumerable<Item> items) =>
        100 - items.Where(i => i.Location == ItemLocation.Stash).Sum(i => (i.Info?.InventoryWidth ?? 1) * (i.Info?.InventoryHeight ?? 1));

    /// <summary>The free cells of all the stash's pages, their own and the shared ones.</summary>
    /// <param name="inventory">All the character has.</param>
    public static int FreeCells(Inventory inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        return StashFreeCells(inventory.Items) + Enumerable.Range(1, inventory.SharedStashPages)
            .Sum(page => ItemGrid.Stash([.. inventory.Items.Where(i => i.Location == ItemLocation.SharedStash && i.Page == page)]).FreeCells);
    }

    /// <summary>
    /// Whether combining runes and gems makes room the character lacks: fewer than <see cref="FullBelow"/> cells free on all the pages
    /// together, and a rune or a gem on one of them. (Those on the stash's own tabs for them take no cell: 17 seconds at the
    /// cube with 272 cells free on the shared pages and no rune on any page; run 2712, 20:49:49 on 14 December 2026.)
    /// </summary>
    /// <param name="inventory">All the character has.</param>
    public static bool IsCrowded(Inventory inventory) => FreeCells(inventory) < FullBelow
        && inventory.Items.Any(i => i.Location is ItemLocation.Stash or ItemLocation.SharedStash && Recipes.Any(r => r.Main == i.Class));

    /// <summary>
    /// The next recipe the runes and gems owned (by kind, carried and stashed) make, with <see cref="Reserve"/> of the
    /// main input left over; the gem a rune wants may be the last of its kind.
    /// </summary>
    public static CubeUpgrade? Next(IReadOnlyDictionary<ItemId, int> owned, IReadOnlySet<CubeUpgrade>? skipped = null) => NextKeeping(owned, _ => 0, skipped);

    /// <summary>As <see cref="Next(IReadOnlyDictionary{ItemId, int}, IReadOnlySet{CubeUpgrade}?)"/>, with no fewer left than <paramref name="needed"/> says are wanted.</summary>
    public static CubeUpgrade? NextKeeping(IReadOnlyDictionary<ItemId, int> owned, Func<ItemId, int> needed, IReadOnlySet<CubeUpgrade>? skipped)
    {
        ArgumentNullException.ThrowIfNull(owned);
        ArgumentNullException.ThrowIfNull(needed);
        return Recipes.FirstOrDefault(r => skipped?.Contains(r) != true
            && owned.GetValueOrDefault(r.Main) >= Math.Max(Reserve, needed(r.Main)) + 3 && (r.Gem is not { } gem || owned.GetValueOrDefault(gem) >= 1));
    }

    /// <summary>
    /// The next recipe that makes room the character lacks: one of whose main input some lies on the stash's own page, and only while the stash is crowded (<see cref="IsCrowded"/>).
    /// </summary>
    /// <param name="inventory">All the character has.</param>
    /// <param name="needed">As many of a kind as are wanted.</param>
    /// <param name="skipped">The recipes left out.</param>
    // (One gem on a page and seven cells free: 39 perfect gems made of 117 from the stash's stacks, which take no cell, in two and a half minutes at the stash, and not one cell freed;
    // run4443 16:49:17-16:50:04 and run4444 to 16:52, 29 December 2026.)
    internal static CubeUpgrade? NextForRoom(Inventory inventory, Func<ItemId, int> needed, IReadOnlySet<CubeUpgrade> skipped)
    {
        if (!IsCrowded(inventory))
            return null;
        var onThePage = inventory.Items.Where(i => i.Location == ItemLocation.Stash).Select(i => i.Class).ToHashSet();
        return NextKeeping(inventory.Items.Where(i => i.IsOwned).GroupBy(i => i.Class).ToDictionary(g => g.Key, g => g.Count()), needed,
            Recipes.Where(r => !onThePage.Contains(r.Main)).Concat(skipped).ToHashSet());
    }

    /// <summary>
    /// The next step to the perfect gem a base's sockets want: three of a grade of a colour kept for it, while there is no
    /// perfect one of the colour yet (the highest grade first; none is held back).
    /// </summary>
    public static CubeUpgrade? NextForSockets(IReadOnlyDictionary<ItemId, int> owned, Func<ItemId, bool> keeps, IReadOnlySet<CubeUpgrade>? skipped = null)
    {
        ArgumentNullException.ThrowIfNull(owned);
        ArgumentNullException.ThrowIfNull(keeps);
        return Recipes.Reverse().FirstOrDefault(r => skipped?.Contains(r) != true && CubeRecipes.IsGem(r.Main) && owned.GetValueOrDefault(r.Main) >= 3 && keeps(r.Main)
            && owned.GetValueOrDefault(PerfectOf(r.Main)) == 0);
    }

    // The standard gems kept for full rejuvenation potions, one each: two visits' worth.
    private const int GemsForRejuvenations = 8;

    /// <summary>
    /// With fewer than eight standard gems left for the cube's full rejuvenation potions: three flawed ones into the next, of the colour the most are owned of; none of a colour
    /// kept for a base's sockets or a craft.
    /// </summary>
    // (16 standard gems and 200 flawed ones in the stash at the Ancients of Hell, 27 December 2026: 65 full rejuvenations more, for all the characters.)
    internal static CubeUpgrade? NextForRejuvenations(IReadOnlyDictionary<ItemId, int> owned, Func<ItemId, bool> keeps, IReadOnlySet<CubeUpgrade>? skipped = null)
    {
        ArgumentNullException.ThrowIfNull(owned);
        ArgumentNullException.ThrowIfNull(keeps);
        var toStandard = Recipes.Where(r => new Item { Class = r.Output }.IsStandardGem && !keeps(r.Main) && !keeps(r.Output)).ToList();
        return toStandard.Sum(r => owned.GetValueOrDefault(r.Output)) >= GemsForRejuvenations ? null
            : toStandard.Where(r => skipped?.Contains(r) != true && owned.GetValueOrDefault(r.Main) >= Reserve + 3).OrderByDescending(r => owned[r.Main]).FirstOrDefault();
    }

    // The perfect gem of a gem's colour: the recipes followed up to the grade none is made of.
    private static ItemId PerfectOf(ItemId gem) => Recipes.FirstOrDefault(r => r.Main == gem && CubeRecipes.IsGem(r.Output)) is { } next ? PerfectOf(next.Output) : gem;

    /// <summary>
    /// The gems on the way to the perfect one a base's sockets want combined; with the stash full, also combines the surplus runes and gems, carried and stashed. The cube must be carried; the
    /// inputs go in a recipe at a time, taken from the stash when not carried.
    /// </summary>
    internal async Task RunAsync(CancellationToken cancellationToken = default)
    {
        if (!_roles.Carried.HasItem(ItemId.HoradricCube))
            return;
        _parked = false;
        await CombineAllAsync(cancellationToken).ConfigureAwait(false);
        if (_parked)
            await _bus.InvokeAsync(new ReturnParked(), cancellationToken).ConfigureAwait(false);
    }

    // Whether what the bag carries was parked in the stash for a recipe's inputs.
    private bool _parked;

    private async Task CombineAllAsync(CancellationToken cancellationToken)
    {
        await MakeLackingRunesAsync(cancellationToken).ConfigureAwait(false);
        var inventory = _reader.ReadInventory();
        var free = FreeCells(inventory);
        var full = IsCrowded(inventory);
        if (full)
            Log(_logger, $"The stash is full ({free} cells free): runes and gems combined in the cube.");
        else if (SocketBases is null)
            return;
        var made = 0;
        // Recipes whose inputs could not be had (no room in the inventory to take them from the stash): left out, and
        // tried again once another has freed cells.
        var skipped = new HashSet<CubeUpgrade>();
        while (made < MaxTransmutes)
        {
            var had = _reader.ReadInventory();
            var items = had.Items;
            var owned = items.Where(i => i.IsOwned)
                .GroupBy(i => i.Class).ToDictionary(g => g.Key, g => g.Count());
            bool Keeps(ItemId gem) => SocketBases?.KeepsGem(gem) == true || Crafts?.KeepsGem(gem) == true;
            var recipe = (SocketBases is null ? null : NextForSockets(owned, Keeps, skipped) ?? NextForRejuvenations(owned, Keeps, skipped)) ?? NextForRoom(had, rune => Wishes?.Needed(rune) ?? 0, skipped);
            if (recipe is null)
                break;

            switch (await CombineAsync(recipe, items, cancellationToken).ConfigureAwait(false))
            {
                case Combined.NotHad:
                    skipped.Add(recipe);
                    continue;
                case Combined.Failed:
                    return;
            }

            made++;
            skipped.Clear();
        }

        if (made > 0)
        {
            _roles.Proof.Proof("runes and gems combined");
            Log(_logger, $"Combined runes and gems in the cube {made} times: the stash now has {FreeCells(_reader.ReadInventory())} cells free.");
        }
    }

    // The runes a runeword worth making lacks, made of the others.
    private async Task MakeLackingRunesAsync(CancellationToken cancellationToken)
    {
        if (Runewords?.CubeTarget(WorthCubing) is not { } target || target.Steps.Count > MaxTransmutes)
            return;
        Log(_logger, $"The cube makes the runes they lack for {target.Plan}: {string.Join(", then ", target.Steps.Select(s => $"3 {s.Main} into a {s.Output}"))}.");
        if (await StepsAsync(target.Steps, cancellationToken).ConfigureAwait(false))
            _roles.Proof.Proof($"runes made for {target.Plan.Runeword.Name}");
    }

    /// <summary>The upgrades one after another, what they were parked for given back after. True when all were made.</summary>
    internal async Task<bool> MakeAsync(IReadOnlyList<CubeUpgrade> steps, CancellationToken cancellationToken = default)
    {
        _parked = false;
        var made = await StepsAsync(steps, cancellationToken).ConfigureAwait(false);
        if (_parked)
            await _bus.InvokeAsync(new ReturnParked(), cancellationToken).ConfigureAwait(false);
        return made;
    }

    private async Task<bool> StepsAsync(IReadOnlyList<CubeUpgrade> steps, CancellationToken cancellationToken)
    {
        foreach (var step in steps)
            if (await CombineAsync(step, _reader.ReadInventory().Items, cancellationToken).ConfigureAwait(false) != Combined.Made)
                return false;
        return true;
    }

    private enum Combined
    {
        Made,
        NotHad,
        Failed,
    }

    // One upgrade: what is missing from the inventory taken from the stash, and all of it combined.
    private async Task<Combined> CombineAsync(CubeUpgrade recipe, IReadOnlyList<Item> items, CancellationToken cancellationToken)
    {
        var missing = new List<Item>();
        foreach (var kind in recipe.Inputs.GroupBy(i => i))
        {
            var carried = items.Count(i => i.Location == ItemLocation.Inventory && i.Class == kind.Key);
            // (Those on the stash's page before those on its stacks: only they free a cell.)
            missing.AddRange(items.Where(i => i.Location is ItemLocation.Stash or ItemLocation.StackedStash && i.Class == kind.Key).OrderBy(i => i.Location == ItemLocation.StackedStash).Take(Math.Max(0, kind.Count() - carried)));
        }

        if (missing.Count > 0)
        {
            // (Room for all of them first: with two cells free two of the three Fal Runes for Delirium's Lem were taken out and put back at every town stop;
            // run4233 08:05:15 and 08:06:54, 27 December 2026.)
            var bag = items.Where(i => i.Location == ItemLocation.Inventory).ToList();
            if (!Items.InventoryRoom.FitsLaidOut(bag, missing))
            {
                _parked = true;
                if (!await _bus.InvokeAsync<bool>(new ParkInStash(missing, bag.Where(i => recipe.Inputs.Contains(i.Class)).Select(i => i.Id).ToHashSet()), cancellationToken).ConfigureAwait(false))
                    return Combined.NotHad;
            }

            await _bus.InvokeAsync<bool>(new TakeFromStash(missing, "for the cube"), cancellationToken).ConfigureAwait(false);
            _roles.Panels.ClosePanels();
            var now = _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
            if (recipe.Inputs.GroupBy(i => i).Any(k => now.Count(i => i.Class == k.Key) < k.Count()))
                return Combined.NotHad;
        }

        Log(_logger, $"The Horadric Cube: {string.Join(", ", recipe.Inputs)} into a {recipe.Output} ({items.Count(i => i.IsOwned && i.Class == recipe.Main)} {recipe.Main} owned).");
        try
        {
            await _cube.TransmuteAsync(recipe.Inputs, recipe.Output, makeRoom: false, cancellationToken: cancellationToken).ConfigureAwait(false);
            return Combined.Made;
        }
        catch (NavigationStuckException stuck)
        {
            _roles.Proof.Failure($"Combining {recipe.Main}s in the cube failed: {stuck.Message}");
            return Combined.Failed;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
