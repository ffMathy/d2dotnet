using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Items;

/// <summary>In town: the crafts worth making whose ingredients the character has, made in the Horadric Cube; worn, kept or sold by the usual rules.</summary>
public sealed partial class ItemCrafter
{
    // The most crafts in a town visit (each about 8 s).
    private const int MaxCrafts = 4;

    private readonly CraftPlanner _planner;
    private readonly IWishList _wishes;
    private readonly IItemTransmuter _cube;
    private readonly Wolverine.IMessageBus _bus;
    private readonly GameReader _reader;
    private readonly TownServiceRoles _roles;
    private readonly ILogger _logger;

    // The bases of crafts that failed: not tried again.
    private readonly HashSet<UnitId> _refused = [];

    /// <summary>The crafter over the planner's plans.</summary>
    /// <param name="planner">The crafts worth making.</param>
    /// <param name="wishes">What an ingredient is wanted for beside a craft.</param>
    /// <param name="cube">The Horadric Cube.</param>
    /// <param name="bus">The commands' bus: the ingredients taken from the stash.</param>
    /// <param name="reader">The inventory.</param>
    /// <param name="roles">What the character carries, the pictures.</param>
    /// <param name="logger">The log lines.</param>
    public ItemCrafter(CraftPlanner planner, IWishList wishes, IItemTransmuter cube, Wolverine.IMessageBus bus, GameReader reader, TownServiceRoles roles,
        ILogger<ItemCrafter>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(planner);
        ArgumentNullException.ThrowIfNull(wishes);
        ArgumentNullException.ThrowIfNull(cube);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(roles);
        (_planner, _wishes, _cube, _bus, _reader, _roles) = (planner, wishes, cube, bus, reader, roles);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The bases of failed crafts forgotten (a new game: its unit ids are other items).</summary>
    public void ForgetGame() => _refused.Clear();

    /// <summary>
    /// The best craft whose ingredients the character has, made; then, unless it is something to put on first, the next. True when one
    /// was made (the visit then wears what is better and sells the rest).
    /// </summary>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal async Task<bool> CraftAsync(CancellationToken cancellationToken = default)
    {
        if (!_roles.Carried.HasItem(ItemId.HoradricCube))
            return false;
        var made = false;
        for (var n = 0; n < MaxCrafts; n++)
        {
            // (Nothing made by what was worn before: with the crafts still weighed beside their play, the next visit makes them.)
            if (!_planner.Refresh())
                return made;
            if (_planner.Ready(i => !_refused.Contains(i.Id) && _wishes.For(i)?.Kind == WishKind.Craft) is not { } set)
                return made;
            if (await MakeAsync(set, cancellationToken).ConfigureAwait(false) is not { } item)
                return made;
            made = true;
            // (Better than what is worn: what comes next is weighed against it, once it is on.)
            if (_wishes.For(item)?.Kind is WishKind.Gear or WishKind.MercenaryGear)
                return true;
        }

        return made;
    }

    private async Task<Item?> MakeAsync(CraftSet set, CancellationToken cancellationToken)
    {
        Log(_logger, $"Crafting {set.Plan}: {string.Join(", ", set.Inputs.Select(i => i.Info?.Name ?? i.Class.ToString()))}.");
        if (await CarriedAsync(set, cancellationToken).ConfigureAwait(false) is not { } inputs)
        {
            _roles.Proof.Failure($"Craft: not everything for {set.Plan.Words} came out of the stash.");
            await _bus.InvokeAsync(new ReturnParked(), cancellationToken).ConfigureAwait(false);
            return null;
        }

        try
        {
            var item = await _cube.TransmuteItemsAsync(inputs, set.Plan.Words, i => i.Quality == ItemQuality.Crafted && i.Class == set.Base.Class, cancellationToken).ConfigureAwait(false);
            Log(_logger, $"Crafted: {CraftPlan.One(set.Plan.Recipe.Name)} ({item.Info?.Name ?? item.Class.ToString()}): {StatWords.Of(item.Stats)}"
                         + $"{(_wishes.For(item) is { } wish ? $"; {wish.Reason}" : "; no better than what is worn, to be sold")}.");
            _roles.Proof.Proof($"crafted: {set.Plan.Recipe.Name}");
            return item;
        }
        catch (NavigationStuckException stuck)
        {
            _refused.Add(set.Base.Id);
            _roles.Proof.Failure($"Crafting {set.Plan.Words} failed: {stuck.Message}");
            return null;
        }
        finally
        {
            // What was parked for the parts carried again, as far as the bag has room.
            await _bus.InvokeAsync(new ReturnParked(), cancellationToken).ConfigureAwait(false);
        }
    }

    // The four items in their inventory; null when one could not be taken from the stash. (One of a stack comes out as an item of
    // its own: what is carried of its kind then.)
    private async Task<IReadOnlyList<Item>?> CarriedAsync(CraftSet set, CancellationToken cancellationToken)
    {
        var stashed = set.Inputs.Where(i => i.Location != ItemLocation.Inventory).ToList();
        // Room for them first: what the bag carries parked in the stash for the while, as for gear to put on (a Double Axe had
        // no room, and the Blood Weapon was not made, run3687 01:06:17). The craft's own parts carried stay.
        // (With no room for them all none is taken out, to be put back again.)
        if (stashed.Count > 0 && !await _bus.InvokeAsync<bool>(new ParkInStash(stashed, set.Inputs.Select(i => i.Id).ToHashSet()), cancellationToken).ConfigureAwait(false))
            return null;
        if (stashed.Count > 0 && !await _bus.InvokeAsync<bool>(new TakeFromStash(stashed, $"for {set.Plan.Words}"), cancellationToken).ConfigureAwait(false))
            return null;
        var carried = _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
        var inputs = set.Inputs.Select(i => carried.Find(c => i.Location == ItemLocation.StackedStash ? c.Class == i.Class : c.Id == i.Id)).OfType<Item>().ToList();
        return inputs.Count == set.Inputs.Count ? inputs : null;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
