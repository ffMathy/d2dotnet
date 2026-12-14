using System.Collections.Frozen;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Overlay.Contributors;

/// <summary>
/// The item cards: what she wears, her mercenary wears and she carries, each with all it has in the game's own words
/// (<see cref="ItemDescriber"/>), read every two seconds. An item is described once and again only when it changed, or she
/// did (her level, strength or dexterity: what it asks for and gives is told for her).
/// </summary>
public sealed class Possessions : IOverlayContributor
{
    // The places of the body (the game's numbers for them) in the order they are told, with their names.
    private static readonly FrozenDictionary<int, (int Order, string Name)> Body = new Dictionary<int, (int, string)>
    {
        [4] = (0, "right hand"), [5] = (1, "left hand"), [1] = (2, "head"), [3] = (3, "body"), [10] = (4, "hands"), [8] = (5, "waist"), [9] = (6, "feet"),
        [2] = (7, "neck"), [6] = (8, "right ring finger"), [7] = (9, "left ring finger"), [11] = (10, "second set, right hand"), [12] = (11, "second set, left hand"),
    }.ToFrozenDictionary();

    // What an item is told for and as: the same again gives the same card.
    private sealed record Told(Item Item, IReadOnlyList<Item> Socketed, ItemReader Reader, string Worn, ItemDescription About, ItemPicture? Picture, IReadOnlyList<ItemPicture?> Pictures);

    private readonly ItemDescriber _describer;
    private readonly ItemArt? _art;
    private readonly IReadOnlyList<IItemNotes> _notes;
    private readonly GameDatabase _data;
    private readonly Throttled<ItemsPanelModel?> _items = new(TimeSpan.FromSeconds(2), null);
    private Dictionary<UnitId, Told> _told = [];

    /// <summary>The items described from <paramref name="data"/>'s tables and strings, with the pictures of <paramref name="art"/> and the words of <paramref name="notes"/>.</summary>
    public Possessions(GameDatabase data, ItemArt? art = null, IEnumerable<IItemNotes>? notes = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        (_data, _describer, _art, _notes) = (data, new ItemDescriber(data), art, [.. notes ?? []]);
    }

    /// <inheritdoc/>
    public void Contribute(OverlayContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Scene.InTown = context.Player?.Area.IsTown() ?? false;
        context.Scene.Items = _items.Get(context.Now, last =>
        {
            try
            {
                return context.Player is { } me ? Of(context.State.Inventory, me, context.State.Monsters.FirstOrDefault(m => m.IsMercenary)) : null;
            }
            catch (Exception error) when (error is not AutomationInterruptedException)
            {
                // (A read while the game loads; the last cards stay.)
                return last;
            }
        });
    }

    /// <summary>The cards of <paramref name="inventory"/>, told to <paramref name="me"/> and <paramref name="mercenary"/>.</summary>
    public ItemsPanelModel Of(Inventory inventory, MainPlayer? me = null, Monster? mercenary = null)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        var kept = new Dictionary<UnitId, Told>();
        var sockets = inventory.Items.Where(i => i.SocketedIn is not null).ToLookup(i => i.SocketedIn!.Value);
        var hers = new ItemReader(me?.Level, me?.GetStat(StatId.Strength), me?.GetStat(StatId.Dexterity), me?.Class);
        var his = new ItemReader(mercenary?.GetStat(StatId.Level), mercenary?.GetStat(StatId.Strength), mercenary?.GetStat(StatId.Dexterity));
        Dictionary<string, int> WornOf(ItemLocation on) => inventory.Items.Where(i => i.Location == on && i is { Quality: ItemQuality.Set, IsIdentified: true })
            .Select(i => _data.SetItems.Find(i.FileIndex)).OfType<SetItemInfo>().DistinctBy(p => p.Index).GroupBy(p => p.Set).ToDictionary(g => g.Key, g => g.Count());
        var (herSets, hisSets) = (WornOf(ItemLocation.Equipped), WornOf(ItemLocation.Mercenary));

        Told Tell(Item item)
        {
            var (reader, sets) = item.Location == ItemLocation.Mercenary ? (his, hisSets) : (hers, herSets);
            // (Only a set's piece changes with what else is worn.)
            var worn = item.Quality == ItemQuality.Set ? string.Join(',', sets.OrderBy(s => s.Key, StringComparer.Ordinal)) : "";
            IReadOnlyList<Item> socketed = [.. sockets[item.Id].OrderBy(i => i.Position.X)];
            if (!_told.TryGetValue(item.Id, out var told) || !Same(told.Item, item) || told.Reader != reader || told.Worn != worn
                || !told.Socketed.Select(s => s.Id).SequenceEqual(socketed.Select(s => s.Id)))
            {
                var about = _describer.Describe(item, reader with { WornOfSet = set => sets.GetValueOrDefault(set) }, socketed);
                // (Another just like it: the same description, so they can share a card.)
                var like = socketed.Count > 0 ? null : kept.Values.FirstOrDefault(t => t.Socketed.Count == 0 && Same(t.Item, item) && t.Reader == reader && t.Worn == worn);
                told = new Told(item, socketed, reader, worn, like?.About ?? about, _art?.Of(item), [.. about.Socketed.Select(s => _art?.Of(s.Item))]);
            }

            kept[item.Id] = told;
            return told;
        }

        var shown = inventory.Items.Where(i => i.SocketedIn is null).Select(i => (Item: i, At: PlaceOf(i))).Where(i => i.At is not null)
            .OrderBy(i => i.At!.Value.Order).ThenBy(i => i.Item.Position.Y).ThenBy(i => i.Item.Position.X)
            .Select(i => (i.Item, i.At!.Value.Name, Told: Tell(i.Item), Note: _notes.Select(n => n.NoteOf(i.Item)).FirstOrDefault(n => n is { Length: > 0 }) ?? "")).ToList();
        var belt = inventory.Belt.Items.Select(i => (Item: i, Told: Tell(i))).ToList();
        var model = new ItemsPanelModel
        {
            Cards = [.. shown.Where(s => !s.Told.About.IsPlain).GroupBy(s => (s.Told.About, s.Name, s.Note), s => s.Told)
                .Select(g => new ItemCard(g.Key.About, g.Key.Name, g.First().Picture, g.Count(), g.Key.Note) { Socketed = g.First().Pictures })],
            Supplies = [.. belt.Concat(shown.Where(s => s.Told.About.IsPlain).Select(s => (s.Item, s.Told))).GroupBy(s => s.Told.About.Name)
                .Select(g => new Supply(g.Key, g.Sum(s => Math.Max(1, s.Item.GetStat(StatId.Quantity) ?? 1)), g.First().Told.About.Tone, g.First().Told.Picture))],
            Stashed = inventory.Items.Count(i => i.Location is ItemLocation.Stash or ItemLocation.SharedStash or ItemLocation.StackedStash),
        };
        _told = kept;
        return model;
    }

    // Where an item she has on her is and when it is told; null for one elsewhere (the stash, a shop, the ground).
    private static (int Order, string Name)? PlaceOf(Item item) => item.Location switch
    {
        ItemLocation.Equipped => Body.TryGetValue(item.Position.X, out var at) ? (at.Order, $"worn, {at.Name}") : (50, "worn"),
        ItemLocation.Mercenary => Body.TryGetValue(item.Position.X, out var at) ? (100 + at.Order, $"the mercenary's, {at.Name}") : (150, "the mercenary's"),
        ItemLocation.Cursor => (200, "in hand"),
        ItemLocation.Inventory => (201, "carried"),
        ItemLocation.Cube => (202, "in the Horadric Cube"),
        _ => null,
    };

    // (Not the whole record: the mouse over it changes nothing on the card.)
    private static bool Same(Item a, Item b) =>
        a.Class == b.Class && a.Quality == b.Quality && a.FileIndex == b.FileIndex && a.IsIdentified == b.IsIdentified && a.IsRuneword == b.IsRuneword && a.IsEthereal == b.IsEthereal
        && a.IsBroken == b.IsBroken && a.ItemLevel == b.ItemLevel && a.Stats.Equals(b.Stats) && a.BaseStats.Equals(b.BaseStats);
}
