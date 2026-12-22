using System.Collections.Concurrent;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Overlay.Contributors;

/// <summary>
/// The wish card: the automation's wish list (<see cref="IWishList"/>), which tells item by item what is wanted and for
/// what, put together by what it is for: a row to a goal, with what the character has for it and what is missing. And on their items'
/// cards, why each is kept. Read every two seconds; nothing without a wish list.
/// </summary>
public sealed class Wishes : IOverlayContributor, IItemNotes
{
    private const string Mercenarys = "the mercenary's ", Crafting = "crafting ";

    private readonly IWishList? _wishes;
    private readonly GameDatabase _data;
    private readonly ItemArt? _art;
    private readonly ItemNames _names;
    private readonly Throttled<IReadOnlyList<WishGoal>> _goals = new(TimeSpan.FromSeconds(2), []);
    private readonly ConcurrentDictionary<string, ItemPicture?> _pictures = new(StringComparer.Ordinal);

    /// <summary>What <paramref name="wishes"/> (null: none) tells, with the names of <paramref name="data"/> and the pictures of <paramref name="art"/>.</summary>
    public Wishes(IWishList? wishes, GameDatabase data, ItemArt? art = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        (_wishes, _data, _art, _names) = (wishes, data, art, new ItemNames(data));
    }

    /// <inheritdoc/>
    public void Contribute(OverlayContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Scene.Wishes = _goals.Get(context.Now, last =>
        {
            try
            {
                return _wishes is null ? [] : Of(_wishes.Open, _wishes.Reasons, context.State.Inventory.Items);
            }
            catch (Exception error) when (error is not AutomationInterruptedException)
            {
                // (A read while the game loads; the last goals stay.)
                return last;
            }
        });
    }

    /// <inheritdoc/>
    public string? NoteOf(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        // (What is worn, drunk or always carried needs no word.)
        return item.Location is ItemLocation.Equipped or ItemLocation.Mercenary || _wishes?.Reasons.GetValueOrDefault(item.Id) is not { } wish || wish.Kind is WishKind.Tool or WishKind.Supply or WishKind.Key
            ? null
            : $"Kept: {wish.Reason}";
    }

    /// <summary>
    /// The goals: of what is still looked for (<paramref name="open"/>, the one worth most first), then of the bases the character
    /// keeps for a runeword (<paramref name="reasons"/>), each with what the character has for it among <paramref name="items"/>.
    /// </summary>
    public IReadOnlyList<WishGoal> Of(IReadOnlyList<OpenWish> open, IReadOnlyDictionary<UnitId, Wish> reasons, IReadOnlyList<Item> items)
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(reasons);
        ArgumentNullException.ThrowIfNull(items);
        var character = items.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Stash or ItemLocation.SharedStash or ItemLocation.StackedStash or ItemLocation.Cube && i.SocketedIn is null).ToList();
        var wanted = open.ToLookup(o => GoalOf(o.Reason));
        var kept = character.Where(i => reasons.ContainsKey(i.Id)).ToLookup(i => GoalOf(reasons[i.Id].Reason));
        var goals = open.Select(o => GoalOf(o.Reason)).Concat(kept.Where(k => k.Any(i => reasons[i.Id].Kind == WishKind.Base || GoalOf(reasons[i.Id].Reason).What.StartsWith(Crafting, StringComparison.Ordinal))).Select(k => k.Key)).Distinct();
        // (Points have no picture: they are said.)
        string PointsFor((string What, bool ForMercenary) goal) => string.Concat(wanted[goal].Where(o => o.Kind == WishKind.LaterGear).Select(o => $"{o.What} "));
        return [.. goals.OrderBy(g => g.ForMercenary).Select(goal => _data.Runewords.FirstOrDefault(r => r.Name == goal.What) is { } runeword
            ? Runeword(goal.ForMercenary, runeword, kept[goal].Where(i => !runeword.Runes.Contains(i.Class)), wanted[goal].Where(o => o.Kind != WishKind.Rune), character)
            : new WishGoal(Capital(goal.What.StartsWith(Crafting, StringComparison.Ordinal) ? goal.What : $"{PointsFor(goal)}for {goal.What}"), goal.ForMercenary, goal.What.StartsWith(Crafting, StringComparison.Ordinal) ? ItemTone.Crafted : ItemTone.Plain)
            {
                Has = [.. Parts(kept[goal])], Missing = [.. wanted[goal].Where(o => o.Kind != WishKind.LaterGear).Select(Part)],
            })];
    }

    // A runeword: its base, then its runes in their order, each had or missing.
    private WishGoal Runeword(bool forMercenary, RunewordInfo runeword, IEnumerable<Item> bases, IEnumerable<OpenWish> open, List<Item> character)
    {
        var runes = runeword.Runes.GroupBy(r => r).Select(r => (Rune: r.Key, Wanted: r.Count(), Had: Math.Min(r.Count(), character.Where(i => i.Class == r.Key).Sum(Count)))).ToList();
        return new WishGoal(_names.RunewordName(runeword), forMercenary, ItemTone.Unique)
        {
            Has = [.. Parts(bases), .. runes.Where(r => r.Had > 0).Select(r => new WishPart(_names.Of(r.Rune), r.Had, _art?.Of(r.Rune)))],
            Missing = [.. open.Select(Part), .. runes.Where(r => r.Had < r.Wanted).Select(r => new WishPart(_names.Of(r.Rune), r.Wanted - r.Had, _art?.Of(r.Rune)))],
        };
    }

    // By kind, one picture with their number: a magic or rare item's name is its own ("Ruby Jewel of Fervor"), and grouped by it the
    // three jewels kept for crafts stood as three pictures of a white jewel beside the Safety Weapon, read as "a gazillion perfect
    // diamonds" (the user, 19 December 2026). A unique or set item keeps its own name and picture.
    private IEnumerable<WishPart> Parts(IEnumerable<Item> items) =>
        items.GroupBy(i => i.Quality is ItemQuality.Unique or ItemQuality.Set ? _names.Name(i) : _names.Of(i.Class))
            .Select(same => new WishPart(same.Key, same.Sum(Count), _art?.Of(same.First())));

    private WishPart Part(OpenWish wish) => new(wish.What, wish.Count, PictureOf(wish.What));

    // (A stacking tab's runes and gems, and keys, are one item with their number.)
    private static int Count(Item item) => Math.Max(1, item.GetStat(StatId.Quantity) ?? 1);

    private static string Capital(string words) => char.ToUpperInvariant(words[0]) + words[1..];

    // What a reason is for, and whose that is: "a base for the mercenary's Insight", "for crafting a Caster Amulet for them".
    private static (string What, bool ForMercenary) GoalOf(string reason)
    {
        var at = reason.StartsWith("for ", StringComparison.Ordinal) ? 4 : reason.IndexOf(" for ", StringComparison.Ordinal) is >= 0 and var found ? found + 5 : 0;
        var what = reason[at..];
        if (what.StartsWith(Crafting, StringComparison.Ordinal))
        {
            var them = what.EndsWith(" for the mercenary", StringComparison.Ordinal);
            return (them ? what[..^" for the mercenary".Length] : what.EndsWith(" for them", StringComparison.Ordinal) ? what[..^" for them".Length] : what, them);
        }

        return what.StartsWith(Mercenarys, StringComparison.Ordinal) ? (what[Mercenarys.Length..], true)
            : (what.StartsWith("their ", StringComparison.Ordinal) ? what["their ".Length..] : what, false);
    }

    // The picture of the item a wish names ("a Crystal Sword with 4 sockets"): the one with the longest name in it.
    private ItemPicture? PictureOf(string what) => _art is null ? null : _pictures.GetOrAdd(what, text =>
        _data.Items.Select(i => (i.Id, Name: _names.Of(i.Id))).Where(i => i.Name.Length > 2 && text.Contains(i.Name, StringComparison.OrdinalIgnoreCase)).OrderByDescending(i => i.Name.Length)
            .Select(i => _art.Of(i.Id)).FirstOrDefault());
}
