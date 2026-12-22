using System.Globalization;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Overlay.Contributors;

/// <summary>
/// Their items as the game's inventory lays them out: what the character wears, their mercenary wears and the character carries, each with all it has
/// in the game's own words (<see cref="ItemDescriber"/>) for when the pointer is on it, read every two seconds. An item is
/// described once and again only when it changed, or the character did (their level, strength or dexterity: what it asks for and gives
/// is told for them).
/// </summary>
public sealed class Possessions : IOverlayContributor
{
    // What an item is told for and as: the same again gives the same picture.
    private sealed record Told(Item Item, IReadOnlyList<Item> Socketed, ItemReader Reader, string Worn, ItemDescription About, ItemPicture? Picture, IReadOnlyList<ItemPicture?> Pictures);

    // One who wears items: what they are told for, and the pieces of sets worn.
    private sealed record Wearer(ItemReader Reader, IReadOnlyList<SetItemInfo> Pieces)
    {
        public string Key { get; } = string.Join(',', Pieces.Select(p => p.Index.ToString(CultureInfo.InvariantCulture)));

        public ItemReader Told => Reader with { WornOfSet = set => Pieces.Count(p => p.Set == set), WearsPiece = piece => Pieces.Any(p => p.Index == piece.Index) };
    }

    private readonly ItemDescriber _describer;
    private readonly ItemArt? _art;
    private readonly IReadOnlyList<IItemNotes> _notes;
    private readonly GameDatabase _data;
    private readonly Throttled<ItemsPanelModel?> _items = new(TimeSpan.FromSeconds(2), null);
    private Dictionary<UnitId, Told> _told = [];
    private Dictionary<UnitId, (Item Item, string Name)> _stored = [];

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
        context.Scene.Items = _items.Get(context.Now, last =>
        {
            try
            {
                return context.Player is { } me ? Of(context.State.Inventory, me, context.State.Monsters.FirstOrDefault(m => m.IsMercenary)) : null;
            }
            catch (Exception error) when (error is not AutomationInterruptedException)
            {
                // (A read while the game loads; the last items stay.)
                return last;
            }
        });
    }

    /// <summary>The items of <paramref name="inventory"/>, told to <paramref name="me"/> and <paramref name="mercenary"/>.</summary>
    public ItemsPanelModel Of(Inventory inventory, MainPlayer? me = null, Monster? mercenary = null)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        var kept = new Dictionary<UnitId, Told>();
        var sockets = inventory.Items.Where(i => i.SocketedIn is not null).ToLookup(i => i.SocketedIn!.Value);
        Wearer Who(ItemLocation on, ItemReader reader) => new(reader, [.. inventory.Items.Where(i => i.Location == on && i is { Quality: ItemQuality.Set, IsIdentified: true })
            .Select(i => _data.SetItems.Find(i.FileIndex)).OfType<SetItemInfo>().DistinctBy(p => p.Index).OrderBy(p => p.Index)]);
        var character = Who(ItemLocation.Equipped, new ItemReader(me?.Level, me?.GetStat(StatId.Strength), me?.GetStat(StatId.Dexterity), me?.Class));
        var them = Who(ItemLocation.Mercenary, new ItemReader(mercenary?.GetStat(StatId.Level), mercenary?.GetStat(StatId.Strength), mercenary?.GetStat(StatId.Dexterity)));

        ItemIcon Icon(Item item)
        {
            var told = Tell(item, item.Location == ItemLocation.Mercenary ? them : character, [.. sockets[item.Id].OrderBy(i => i.Position.X)]);
            kept[item.Id] = told;
            var note = _notes.Select(n => n.NoteOf(item)).FirstOrDefault(n => n is { Length: > 0 }) ?? "";
            return new ItemIcon(told.About, told.Picture, item.Position.X, item.Position.Y, item.Info?.InventoryWidth ?? 1, item.Info?.InventoryHeight ?? 1, Count(item), note)
            {
                Where = WhereIs(item, told.About.IsIdentified), Socketed = told.Pictures, Holds = item.Class == ItemId.HoradricCube ? Kinds(In(ItemLocation.Cube)) : [],
            };
        }

        IEnumerable<Item> In(ItemLocation location) => inventory.Items.Where(i => i.Location == location && i.SocketedIn is null);
        IReadOnlyList<ItemIcon> Icons(IEnumerable<Item> items) => [.. items.OrderBy(i => i.Position.Y).ThenBy(i => i.Position.X).Select(Icon)];
        // (Nobody can wear what is not identified: one read as worn all the same is a misread, and not shown as worn.)
        IReadOnlyList<ItemIcon> Dressed(ItemLocation on) => [.. Icons(In(on)).Where(i => i.About.IsIdentified)];
        var carriesCube = In(ItemLocation.Inventory).Any(i => i.Class == ItemId.HoradricCube);
        var model = new ItemsPanelModel
        {
            Worn = Dressed(ItemLocation.Equipped),
            Carried = Icons(In(ItemLocation.Inventory)),
            Belt = Icons(inventory.Belt.Items),
            BeltRows = inventory.Belt.Rows,
            Mercenary = Dressed(ItemLocation.Mercenary),
            HasMercenary = mercenary is not null || In(ItemLocation.Mercenary).Any(),
            InHand = In(ItemLocation.Cursor).Select(Icon).FirstOrDefault(),
            // (With the cube in the stash, what is in the cube is there too.)
            Stash = Kinds(inventory.Items.Where(i => i.SocketedIn is null && (i.Location is ItemLocation.Stash or ItemLocation.SharedStash or ItemLocation.StackedStash || i.Location == ItemLocation.Cube && !carriesCube))),
        };
        _told = kept;
        var there = inventory.Items.Select(i => i.Id).ToHashSet();
        _stored = _stored.Where(s => there.Contains(s.Key)).ToDictionary();
        return model;
    }

    private static string WhereIs(Item item, bool isIdentified)
    {
        var place = item.Location switch
        {
            ItemLocation.Equipped => item.Position.X is 11 or 12 ? "their second weapons, not in use now" : "worn by them",
            ItemLocation.Mercenary => "worn by the mercenary",
            ItemLocation.Inventory => "in their bag",
            ItemLocation.Belt => "in their belt",
            ItemLocation.Cursor => "in their hand, being moved",
            _ => "",
        };
        return isIdentified ? place : $"{place}, to be identified in town";
    }

    private Told Tell(Item item, Wearer wearer, IReadOnlyList<Item> socketed)
    {
        // (Only a set's piece changes with what else is worn.)
        var worn = item.Quality == ItemQuality.Set ? wearer.Key : "";
        if (_told.TryGetValue(item.Id, out var told) && Same(told.Item, item) && told.Reader == wearer.Reader && told.Worn == worn && told.Socketed.Select(s => s.Id).SequenceEqual(socketed.Select(s => s.Id)))
            return told;
        var about = _describer.Describe(item, wearer.Told, socketed);
        return new Told(item, socketed, wearer.Reader, worn, about, _art?.Of(item), [.. about.Socketed.Select(s => _art?.Of(s.Item))]);
    }

    // Each kind once with how many there are, the dearest colours first, then by name.
    private IReadOnlyList<Supply> Kinds(IEnumerable<Item> items) =>
        [.. items.GroupBy(i => (Name: NameOf(i), Tone: ItemNames.ToneOf(i))).Select(g => new Supply(g.Key.Name, g.Sum(Count), g.Key.Tone))
            .OrderByDescending(s => s.Tone).ThenBy(s => s.Name, StringComparer.Ordinal)];

    private string NameOf(Item item)
    {
        if (!_stored.TryGetValue(item.Id, out var known) || !Same(known.Item, item))
            _stored[item.Id] = known = (item, _describer.Names.Name(item));
        return known.Name;
    }

    // (A stacking tab's runes and gems, scrolls in a tome and keys are one item with their number.)
    private static int Count(Item item) => Math.Max(1, item.GetStat(StatId.Quantity) ?? 1);

    // (Not the whole record: the mouse over it changes nothing of what is told.)
    private static bool Same(Item a, Item b) =>
        a.Class == b.Class && a.Quality == b.Quality && a.FileIndex == b.FileIndex && a.IsIdentified == b.IsIdentified && a.IsRuneword == b.IsRuneword && a.IsEthereal == b.IsEthereal
        && a.IsBroken == b.IsBroken && a.Stats.Equals(b.Stats) && a.BaseStats.Equals(b.BaseStats);
}
