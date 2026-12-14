using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Overlay.Contributors;

/// <summary>
/// The items card: what she carries, has in her belt and wears, each with what it gives in the game's own words
/// (<see cref="ItemDescriber"/>), read every two seconds. An item is described once and again only when it changed.
/// </summary>
public sealed class Possessions : IOverlayContributor
{
    private readonly ItemDescriber _describer;
    private readonly Throttled<ItemsPanelModel?> _items = new(TimeSpan.FromSeconds(2), null);
    private Dictionary<UnitId, (Item Item, ItemLine Line)> _described = [];

    /// <summary>The items described from <paramref name="data"/>'s tables and strings.</summary>
    public Possessions(GameDatabase data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _describer = new ItemDescriber(data);
    }

    /// <inheritdoc/>
    public void Contribute(OverlayContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Scene.Items = _items.Get(context.Now, last =>
        {
            try
            {
                return context.Player is null ? null : Of(context.State.Inventory);
            }
            catch (Exception error) when (error is not AutomationInterruptedException)
            {
                // (A read while the game loads; the last card stays.)
                return last;
            }
        });
    }

    /// <summary>The card of <paramref name="inventory"/>.</summary>
    public ItemsPanelModel Of(Inventory inventory)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        var kept = new Dictionary<UnitId, (Item, ItemLine)>();
        ItemLine Line(Item item)
        {
            var line = _described.TryGetValue(item.Id, out var known) && Same(known.Item, item) ? known.Line : Describe(item);
            kept[item.Id] = (item, line);
            return line;
        }

        var carried = inventory.Items.Where(i => i.Location == ItemLocation.Inventory).OrderBy(i => i.Position.Y).ThenBy(i => i.Position.X)
            .Select(i => (Item: i, Line: Line(i))).ToList();
        var model = new ItemsPanelModel
        {
            Carried = carried.Where(c => c.Line.Specs.Length > 0).Select(c => c.Line).ToList(),
            Plain = Counted(carried.Where(c => c.Line.Specs.Length == 0).Select(c => (c.Line.Name, Math.Max(1, c.Item.GetStat(StatId.Quantity) ?? 1)))),
            Belt = Counted(inventory.Belt.Items.Select(i => (Line(i).Name, 1))),
            Worn = inventory.Items.Where(i => i.Location == ItemLocation.Equipped).OrderBy(i => i.Position.X).Select(Line).ToList(),
            Stashed = inventory.Items.Count(i => i.Location is ItemLocation.Stash or ItemLocation.SharedStash or ItemLocation.StackedStash),
        };
        _described = kept;
        return model;
    }

    private static List<string> Counted(IEnumerable<(string Name, int Number)> things) =>
        things.GroupBy(t => t.Name).Select(g => (g.Key, Number: g.Sum(t => t.Number))).Select(g => g.Number > 1 ? $"{g.Number} {g.Key}" : g.Key).ToList();

    // (Not the whole record: the mouse over it changes nothing on the card.)
    private static bool Same(Item a, Item b) =>
        a.Class == b.Class && a.Quality == b.Quality && a.IsIdentified == b.IsIdentified && a.IsRuneword == b.IsRuneword && a.Stats.Equals(b.Stats) && a.BaseStats.Equals(b.BaseStats);

    private ItemLine Describe(Item item)
    {
        var (name, @base) = (_describer.Name(item), _describer.Base(item));
        return new ItemLine(name, @base == name ? "" : @base, item.Quality, item.IsRuneword, string.Join(" · ", _describer.Lines(item)));
    }
}
