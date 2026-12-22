using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Overlay;
using D2Dotnet.Overlay.Contributors;

namespace D2Dotnet.Automation.Tests.Overlays;

/// <summary>The wish card's goals, put together from the wish list's single wishes.</summary>
public sealed class WishesTests
{
    private static GameDatabase Data => GoldenGame.Install!.Data;

    private static Item Of(uint id, ItemId item, ItemLocation location = ItemLocation.Stash, int quantity = 0) => new()
    {
        Id = new UnitId(id), Class = item, Info = Data.Items.Find(item), Quality = ItemQuality.Normal, IsIdentified = true, Location = location,
        Stats = new StatList(quantity > 0 ? [new Stat(StatId.Quantity, quantity)] : []),
    };

    [GoldenFact]
    public void Wishes_for_the_same_thing_are_one_goal_with_what_is_had_and_what_is_missing_theirs_first()
    {
        Item[] items = [Of(1, ItemId.TalRune), Of(2, ItemId.ThulRune, ItemLocation.StackedStash, 3), Of(3, ItemId.Bardiche), Of(4, ItemId.OrtRune, ItemLocation.Vendor), Of(5, ItemId.RalRune)];
        var reasons = new Dictionary<UnitId, Wish>
        {
            [items[0].Id] = new(WishKind.Rune, "for their Spirit"), [items[1].Id] = new(WishKind.Rune, "for their Spirit"), [items[2].Id] = new(WishKind.Base, "a base for the mercenary's Insight"),
            [items[4].Id] = new(WishKind.Rune, "for crafting a Caster Amulet for them"),
        };
        OpenWish[] open =
        [
            new(WishKind.Base, "a Crystal Sword with 4 sockets, or the like", "for their Spirit"), new(WishKind.Rune, "Amn rune", "for their Spirit"),
            new(WishKind.Gem, "a Perfect Amethyst", "for crafting a Caster Amulet for them"), new(WishKind.Key, "keys", "for the locked chests", 8),
        ];
        var goals = new Wishes(null, Data).Of(open, reasons, items);
        Assert.Equal(["Spirit", "Crafting a Caster Amulet", "For the locked chests", "Insight"], goals.Select(g => g.What));
        Assert.Equal([false, false, false, true], goals.Select(g => g.ForMercenary));
        Assert.Equal((ItemTone.Unique, ItemTone.Crafted), (goals[0].Tone, goals[1].Tone));
        // (Three Thul runes, one wanted; the Ort rune in a shop is not theirs.)
        Assert.Equal(["1 Tal Rune", "1 Thul Rune"], goals[0].Has.Select(p => $"{p.Count} {p.Name}"));
        Assert.Equal(["a Crystal Sword with 4 sockets, or the like", "Ort Rune", "Amn Rune"], goals[0].Missing.Select(p => p.Name));
        Assert.Equal("Ral Rune", Assert.Single(goals[1].Has).Name);
        Assert.Equal(new WishPart("keys", 8), Assert.Single(goals[2].Missing));
        // A base kept for a runeword is a goal as well, though nothing is told to be looked for.
        Assert.Equal(["Bardiche", "Ral Rune", "Tal Rune"], goals[3].Has.Select(p => p.Name));
        Assert.Equal(["Tir Rune", "Sol Rune"], goals[3].Missing.Select(p => p.Name));
        Assert.All(goals.SelectMany(g => g.Missing), p => Assert.Null(p.Picture));
        Assert.NotNull(new Wishes(null, Data, new ItemArt(Data, GoldenGame.Install!.Files)).Of(open, reasons, items)[0].Missing[0].Picture);
    }

    [GoldenFact]
    public void Points_an_outfit_lacks_are_said_in_words()
    {
        OpenWish[] open = [new(WishKind.LaterGear, "2 dexterity", "for a better outfit with the Battle Sword's Spirit")];
        var goal = Assert.Single(new Wishes(null, Data).Of(open, new Dictionary<UnitId, Wish>(), []));
        Assert.Equal("2 dexterity for a better outfit with the Battle Sword's Spirit", goal.What);
        Assert.Empty(goal.Missing);
        Assert.False(goal.ForMercenary);
    }

    [GoldenFact]
    public void An_item_kept_says_why_and_one_worn_or_always_carried_does_not()
    {
        Item[] items = [Of(1, ItemId.TalRune), Of(2, ItemId.Bardiche, ItemLocation.Mercenary), Of(3, ItemId.HoradricCube), Of(4, ItemId.ThulRune)];
        var list = new Told(new Dictionary<UnitId, Wish>
        {
            [items[0].Id] = new(WishKind.Rune, "for their Spirit"), [items[1].Id] = new(WishKind.MercenaryGear, "the mercenary wears it"), [items[2].Id] = new(WishKind.Tool, "always carried"),
        });
        var wishes = new Wishes(list, Data);
        Assert.Equal(["Kept: for their Spirit", null, null, null], items.Select(wishes.NoteOf));
        Assert.Null(new Wishes(null, Data).NoteOf(items[0]));
    }

    private sealed class Told(IReadOnlyDictionary<UnitId, Wish> reasons) : IWishList
    {
        public IReadOnlyDictionary<UnitId, Wish> Reasons => reasons;

        public IReadOnlyList<OpenWish> Open => [];

        public Wish? For(Item item) => reasons.GetValueOrDefault(item.Id);

        public int Needed(ItemId rune) => 0;

        public void Refresh()
        {
        }
    }
}
