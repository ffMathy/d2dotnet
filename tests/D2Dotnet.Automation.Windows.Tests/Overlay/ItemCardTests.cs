using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Overlay;
using D2Dotnet.Overlay.Contributors;

namespace D2Dotnet.Automation.Tests.Overlays;

/// <summary>
/// The item cards: all of every item, broken into lines that fit, in columns clear of everything, in pages that turn. With
/// D2DOTNET_OVERLAY_PICTURES set to a folder, every page is saved there.
/// </summary>
public sealed class ItemCardTests
{
    private static readonly DateTime T0 = new(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc);

    // ---- What is on them ----

    [GoldenFact]
    public void Worn_gear_comes_first_then_the_mercenarys_then_what_she_carries_and_plain_things_are_counted()
    {
        var model = OverlayItems.Model;
        Assert.Equal(["Spirit", "Sigon's Guard", "Circlet", "Ancient Armor", "Magefist", "Sigon's Wrap", "Amulet", "Ring", "Strength",
            "Grand Charm", "Small Charm", "Jewel", "Crystal Sword", "Ring", "Amn Rune", "Perfect Topaz"], model.Cards.Select(c => c.About.Name));
        Assert.Equal("the mercenary's, right hand", model.Cards.Single(c => c.About.Name == "Strength").Place);
        Assert.Equal((2, 2), (model.Cards.Single(c => c.About.Name == "Small Charm").Count, model.Cards.Single(c => c.About.Name == "Perfect Topaz").Count));
        Assert.Equal(["5 Super Healing Potion", "3 Super Mana Potion", "14 Tome of Town Portal", "9 Tome of Identify", "7 Key", "1 Antidote Potion"], model.Supplies.Select(s => $"{s.Count} {s.Name}"));
        Assert.Equal(1, model.Stashed);
        Assert.All(model.Cards, c => Assert.NotNull(c.Picture));
        // (The note a service gives an item, and the set worn with two pieces: its bonus is on.)
        Assert.StartsWith("Kept for Spirit", model.Cards.Single(c => c.About.Name == "Crystal Sword").Note, StringComparison.Ordinal);
        Assert.True(model.Cards.Single(c => c.About.Name == "Sigon's Wrap").About.SetBonuses.All(b => b.Active || !b.Text.Contains("(2 Items)", StringComparison.Ordinal)));
    }

    [GoldenFact]
    public void What_she_asks_for_is_held_against_her_and_the_mercenarys_against_him()
    {
        var model = OverlayItems.Model;
        // (Ancient Armor wants a strength of 100, she has 90; the Bardiche 40, he has 102.)
        Assert.Contains(model.Cards.Single(c => c.About.Name == "Ancient Armor").About.Requirements, r => !r.Met);
        Assert.All(model.Cards.Single(c => c.About.Name == "Strength").About.Requirements, r => Assert.True(r.Met));
        using var renderer = new OverlayRenderer(OverlayLayoutTests.GameFont());
        var measures = CardMeasures.For(1);
        Color[] Inks(ItemCard card) => [.. ItemCards.Of(card, renderer.Measure(measures, 1), measures).Lines.SelectMany(l => l.Pieces).Where(p => p.Text.StartsWith("Required Str", StringComparison.Ordinal)).Select(p => p.Ink)];
        Assert.True(Assert.Single(Inks(model.Cards.Single(c => c.About.Name == "Ancient Armor"))) is { R: 255, G: < 110 });
        Assert.False(Assert.Single(Inks(model.Cards.Single(c => c.About.Name == "Strength"))) is { R: 255, G: < 110 });
    }

    [GoldenFact]
    public void The_same_items_give_the_same_cards_and_only_a_changed_one_a_new()
    {
        var possessions = new Possessions(GoldenGame.Install!.Data);
        var inventory = OverlayItems.Inventory;
        var first = possessions.Of(inventory, OverlayItems.Me, OverlayItems.Mercenary);
        Assert.Equal(first, possessions.Of(OverlayItems.Inventory, OverlayItems.Me, OverlayItems.Mercenary));
        var ring = inventory.Items.First(i => i.Class == ItemId.Ring);
        var changed = inventory with { Items = [.. inventory.Items.Select(i => i.Id == ring.Id ? i with { Stats = OverlayItems.Stats((StatId.MaxMana, 90, 0)) } : i)] };
        var second = possessions.Of(changed, OverlayItems.Me, OverlayItems.Mercenary);
        Assert.Equal(1, first.Cards.Zip(second.Cards).Count(c => !c.First.Equals(c.Second)));
    }

    [GoldenFact]
    public void The_cards_are_shown_in_a_town_and_where_she_fights_and_not_without_her()
    {
        foreach (var area in new[] { AreaId.KurastDocks, AreaId.ChaosSanctuary })
        {
            var state = new OverlayTests.OverlayFakeState { Snapshot = new GameSnapshot { Player = OverlayItems.Me with { Area = area }, Inventory = OverlayItems.Inventory } };
            var possessions = new Possessions(GoldenGame.Install!.Data);
            var scene = new OverlayScene { Now = T0 };
            possessions.Contribute(new OverlayContext(state, scene));
            Assert.Equal((16, area == AreaId.KurastDocks), (scene.Items!.Cards.Count, scene.InTown));
            state.Snapshot = new GameSnapshot();
            var gone = new OverlayScene { Now = T0.AddSeconds(3) };
            possessions.Contribute(new OverlayContext(state, gone));
            Assert.Null(gone.Items);
        }
    }

    // ---- How they are laid out ----

    [Theory]
    [MemberData(nameof(OverlayLayoutTests.Windows), MemberType = typeof(OverlayLayoutTests))]
    public void Every_card_is_whole_on_its_pages_clear_of_everything_with_its_text_inside(int width, int height, string open)
    {
        var (layout, pages, cards, measures, columns, measure) = LaidOut(width, height, open);
        if (columns.Count == 0)
        {
            Assert.Empty(pages);
            return;
        }

        // Every line of every card, in order, once (those that head a card going on apart).
        var told = pages.SelectMany(p => p).GroupBy(p => p.Card, ReferenceEqualityComparer.Instance).ToDictionary(g => (Card)g.Key!, g => g.SelectMany(p => p.IsFirst ? p.Lines : p.Lines.Skip(p.Card.Again.Count)).ToList(), ReferenceEqualityComparer.Instance as IEqualityComparer<Card>);
        Assert.All(cards, c => Assert.Equal(c.Lines, told[c]));

        foreach (var page in pages)
        {
            Assert.NotEmpty(page);
            Assert.All(page, c => Assert.DoesNotContain(layout.Taken, t => t.IntersectsWith(c.Box)));
            Assert.All(page, c => Assert.True(c.Box is { Left: >= 0, Top: >= 0 } && c.Box.Right <= layout.Width && c.Box.Bottom <= layout.Height, $"{c.Box} outside {layout.Width}x{layout.Height}"));
            // (A clear gap between any two.)
            Assert.All(page, c => Assert.DoesNotContain(page, o => !ReferenceEquals(o, c) && Rectangle.Inflate(o.Box, 4, 4).IntersectsWith(Rectangle.Inflate(c.Box, 4, 4))));
            foreach (var card in page)
            {
                Assert.True(card.Lines.Sum(l => l.Height) + 2 * measures.Pad <= card.Box.Height);
                foreach (var line in card.Lines)
                {
                    foreach (var piece in line.Pieces)
                    {
                        var right = piece.X + (piece.Picture is null ? 0 : measures.Icon + measures.Pad / 3) + measure(piece.Text, line.Font);
                        Assert.True(piece.X >= measures.Pad && right <= measures.Width - measures.Pad + 0.5, $"\"{piece.Text}\" ends at {right} in a card {measures.Width} wide");
                        Assert.DoesNotContain('…', piece.Text);
                    }
                }
            }
        }

        // The text is never smaller than can be read.
        Assert.True(CardMeasures.TextSize * measures.Zoom * layout.Scale >= CardMeasures.SmallestText - 0.01);
    }

    [Fact]
    public void The_middle_where_she_fights_stays_free_and_a_town_has_more_room()
    {
        foreach (var (width, height) in new[] { (1280, 720), (1920, 1080), (2560, 1440), (3440, 1440) })
        {
            var (layout, pages, _, _, fighting, _) = LaidOut(width, height, "none");
            // (Half of it; in a narrow window, where one column at each edge takes more than a quarter, still well over a third.)
            var free = width == 1280 ? 0.37 : 0.5;
            var middle = Rectangle.FromLTRB((int)(layout.Width * (1 - free) / 2) + 1, 0, (int)(layout.Width * (1 + free) / 2) - 1, layout.Height);
            Assert.NotEmpty(fighting);
            Assert.All(pages.SelectMany(p => p), c => Assert.False(c.Box.IntersectsWith(middle)));
            Assert.True(LaidOut(width, height, "town").Columns.Count >= fighting.Count);
        }
    }

    [Fact]
    public void The_longest_lines_are_broken_between_words_and_stand_in_below()
    {
        using var renderer = new OverlayRenderer(OverlayLayoutTests.GameFont());
        var measures = CardMeasures.For(0.8);
        foreach (var line in new[]
                 {
                     "15% Chance to cast level 22 Corpse Explosion when you Kill an Enemy", "Level 30 Enchant (60/60 Charges)", "+3 to Poison and Bone Skills (Necromancer Only)",
                     "+2 to Summoning Skills (Necromancer Only) and a word that has nothing to do with it", new string('W', 200),
                 })
        {
            var writer = new CardWriter(renderer.Measure(measures, 0.8), measures, picture: false);
            writer.Line(new CardText(line, Color.White));
            Assert.Equal(line.Replace(" ", "", StringComparison.Ordinal), string.Concat(writer.Lines.SelectMany(l => l.Pieces).Select(p => p.Text)).Replace(" ", "", StringComparison.Ordinal));
            Assert.All(writer.Lines.Skip(1), l => Assert.Equal(measures.Pad + measures.Hang, l.Pieces[0].X));
        }
    }

    [Fact]
    public void The_wishes_are_a_row_to_a_goal_hers_before_the_mercenarys_with_what_is_had_and_what_is_missing()
    {
        using var renderer = new OverlayRenderer(OverlayLayoutTests.GameFont());
        var measures = CardMeasures.For(1);
        var wishes = OverlayItems.Wishes;
        Assert.Empty(WishCards.Of([], renderer.Measure(measures, 1), measures));
        var card = Assert.Single(WishCards.Of(wishes, renderer.Measure(measures, 1), measures));
        var texts = card.Lines.SelectMany(l => l.Pieces).Select(p => p.Text).ToList();
        Assert.True(texts.IndexOf("Spirit") < texts.IndexOf("For the mercenary") && texts.IndexOf("For the mercenary") < texts.IndexOf("Insight"));
        Color Ink(string text) => card.Lines.SelectMany(l => l.Pieces).First(p => p.Text == text).Ink;
        Assert.NotEqual(Ink("Tal Rune"), Ink("Amn Rune"));
        Assert.Contains("2 x Perfect Topaz", texts);
        // Another goal, another card: the frame is drawn again.
        var scene = new OverlayScene { Now = T0, Wishes = wishes };
        Assert.False(scene.SameAs(new OverlayScene { Now = T0 }));
        Assert.True(scene.SameAs(new OverlayScene { Now = T0, Wishes = [.. wishes] }));
    }

    [Fact]
    public void The_pages_turn_by_themselves_after_the_time_to_read_them_and_begin_again()
    {
        using var renderer = new OverlayRenderer(OverlayLayoutTests.GameFont());
        using var picture = new Bitmap(1280, 720, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(picture);
        var shown = new List<int>();
        var now = T0;
        do
        {
            renderer.Draw(g, picture.Size, At(now, 1280, 720, "none"));
            if (shown.Count == 0 || shown[^1] != renderer.ItemPage)
                shown.Add(renderer.ItemPage);
            now = now.AddSeconds(1);
        }
        while (now - T0 < TimeSpan.FromMinutes(10) && !(shown.Count > 1 && shown[^1] == 0));
        Assert.True(renderer.ItemPages.Count > 1);
        Assert.Equal([.. Enumerable.Range(0, renderer.ItemPages.Count), 0], shown);
        Assert.All(renderer.ItemPages, p => Assert.InRange(CardPages.TimeFor(p), TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(25)));
    }

    [Fact]
    public void A_frame_with_the_cards_costs_little_more_than_one_without()
    {
        using var renderer = new OverlayRenderer(OverlayLayoutTests.GameFont());
        using var picture = new Bitmap(2560, 1440, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(picture);
        var with = At(T0, 2560, 1440, "none");
        var without = At(T0, 2560, 1440, "none");
        (without.Items, without.Wishes) = (null, []);
        renderer.Draw(g, picture.Size, with);
        renderer.Draw(g, picture.Size, without);
        double Best(OverlayScene scene) => Enumerable.Range(0, 30).Min(_ =>
        {
            var watch = Stopwatch.StartNew();
            renderer.Draw(g, picture.Size, scene);
            return watch.Elapsed.TotalMilliseconds;
        });
        var (more, less) = (Best(with), Best(without));
        // (Laid out and drawn anew it takes tens of milliseconds; copied, a few.)
        Assert.True(more - less < 12, $"{more:0.0} ms with the cards, {less:0.0} ms without");
        if (Environment.GetEnvironmentVariable("D2DOTNET_OVERLAY_PICTURES") is { } folder)
            File.WriteAllText(Path.Combine(folder, "frame-time.txt"), $"{more:0.00} ms with the cards, {less:0.00} ms without (2560x1440)");
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1440)]
    [InlineData(3440, 1440)]
    public void The_pages_are_drawn_and_saved_for_a_look(int width, int height)
    {
        var folder = Environment.GetEnvironmentVariable("D2DOTNET_OVERLAY_PICTURES");
        foreach (var open in new[] { "town", "none" })
        {
            using var renderer = new OverlayRenderer(OverlayLayoutTests.GameFont());
            var now = T0;
            for (var page = 0; page == 0 || page < renderer.ItemPages.Count; page++)
            {
                using var picture = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
                using var g = Graphics.FromImage(picture);
                // (Some ground to see the cards over: lighter and darker patches, as the game has.)
                g.Clear(Color.FromArgb(255, 58, 50, 40));
                using (var patch = new SolidBrush(Color.FromArgb(255, 92, 80, 60)))
                {
                    for (var i = 0; i < 60; i++)
                        g.FillEllipse(patch, i * 397 % width, i * 211 % height, 140, 70);
                }

                renderer.Draw(g, picture.Size, At(now, width, height, open));
                Assert.Equal(page, renderer.ItemPage);
                if (folder is not null)
                    picture.Save(Path.Combine(folder, $"items-{width}x{height}-{open}-page{page + 1}.png"), ImageFormat.Png);
                now += CardPages.TimeFor(renderer.ItemPages[page]);
            }
        }
    }

    private static OverlayScene At(DateTime now, int width, int height, string open)
    {
        var menus = OverlayLayoutTests.Of(open);
        var made = OverlayLayoutTests.Scene(menus, OverlayLayoutTests.Her(width, height, menus), open);
        return new OverlayScene
        {
            Now = now, Quest = made.Quest, Step = made.Step, Why = made.Why, Vitals = made.Vitals, Me = made.Me, Menus = made.Menus, Rewards = made.Rewards, ActQuests = made.ActQuests,
            Enemies = made.Enemies, Route = made.Route, Events = made.Events, Character = made.Character, Items = made.Items, Wishes = made.Wishes, InTown = made.InTown,
        };
    }

    private static (OverlayLayout Layout, IReadOnlyList<IReadOnlyList<PlacedCard>> Pages, IReadOnlyList<Card> Cards, CardMeasures Measures, IReadOnlyList<Rectangle> Columns, TextWidth Measure) LaidOut(int width, int height, string open)
    {
        var menus = OverlayLayoutTests.Of(open);
        var (x, y) = OverlayLayoutTests.Her(width, height, menus);
        var layout = OverlayLayout.Of(new Size(width, height), menus, new D2Dotnet.Point(x, y));
        _ = (layout.PlaceStrip(24), layout.Place(OverlaySide.Left, 260, 260, mayMove: true), layout.Place(OverlaySide.Right, 300, 300), layout.Place(OverlaySide.Left, 106, 34, fromBottom: true));
        var renderer = new OverlayRenderer(OverlayLayoutTests.GameFont());
        var measures = CardMeasures.For(layout.Scale);
        var measure = renderer.Measure(measures, layout.Scale);
        IReadOnlyList<Card> cards = [.. WishCards.Of(OverlayItems.Wishes, measure, measures), .. ItemCards.Of(OverlayItems.Model, measure, measures)];
        var columns = layout.Columns(measures.Width, measures.Between, 130, open == "town" ? 0.26 : 0.5);
        return (layout, CardPages.Arrange(cards, columns, measures, 28), cards, measures, columns, measure);
    }
}
