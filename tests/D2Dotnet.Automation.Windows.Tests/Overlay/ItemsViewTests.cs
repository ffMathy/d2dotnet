using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Overlay;
using D2Dotnet.Overlay.Contributors;

namespace D2Dotnet.Automation.Tests.Overlays;

using Point = System.Drawing.Point;

/// <summary>
/// The item view: every item a picture at the game's place for it, what the user's pointer is on told as the game's tooltip
/// tells it. With D2DOTNET_OVERLAY_PICTURES set to a folder, frames with and without a pointer on an item are saved there.
/// </summary>
public sealed class ItemsViewTests
{
    private static readonly DateTime T0 = new(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc);

    // ---- What is in it ----

    [GoldenFact]
    public void Every_item_is_at_its_own_place_with_its_size_its_picture_and_its_count()
    {
        var model = OverlayItems.Model;
        Assert.Equal([(1, "Circlet"), (2, "Amulet"), (3, "Ancient Armor"), (4, "Spirit"), (5, "Sigon's Guard"), (6, "Ring"), (8, "Sigon's Wrap"), (10, "Magefist"), (11, "Short Staff")],
            model.Worn.Select(i => (i.X, i.About.Name)).Order());
        Assert.Equal([(1, "Crown"), (4, "Strength")], model.Mercenary.Select(i => (i.X, i.About.Name)).Order());
        var charm = model.Carried.Single(i => i.About.Name == "Grand Charm");
        Assert.Equal((0, 0, 1, 3), (charm.X, charm.Y, charm.Width, charm.Height));
        Assert.Equal(14, model.Carried.Single(i => i.About.Name == "Tome of Town Portal").Count);
        Assert.Equal((8, 4), (model.Belt.Count, model.BeltRows));
        Assert.All([.. model.Worn, .. model.Carried, .. model.Belt, .. model.Mercenary], i => Assert.NotNull(i.Picture));
        Assert.Equal([new Supply("Perfect Ruby", 1), new Supply("Perfect Topaz", 2)], model.Stash);
        Assert.Equal([new Supply("Perfect Amethyst", 1)], model.Carried.Single(i => i.Holds.Count > 0).Holds);
        Assert.StartsWith("Kept for Spirit", model.Carried.Single(i => i.About.Name == "Crystal Sword").Note, StringComparison.Ordinal);
    }

    [GoldenFact]
    public void What_is_only_in_the_bag_is_never_shown_as_worn_and_nothing_unidentified_is()
    {
        var model = OverlayItems.Model;
        var belt = model.Carried.Single(i => i.About.Name == "Belt");
        Assert.Equal("in their bag, to be identified in town", belt.Where);
        // (The same belt read at every place of the bag: the game's numbers for those are also those of the places of the body.)
        foreach (var (x, y) in Enumerable.Range(0, 40).Select(i => (i % 10, i / 10)))
        {
            var inventory = OverlayItems.Inventory with { Items = [new Item { Id = new UnitId(1), Class = ItemId.Belt, Quality = ItemQuality.Magic, Location = ItemLocation.Inventory, Position = new D2Dotnet.Point(x, y) }] };
            var of = new Possessions(GoldenGame.Install!.Data).Of(inventory, OverlayItems.Me, OverlayItems.Mercenary);
            Assert.Empty(of.Worn);
            Assert.Empty(of.Mercenary);
            var view = View(1920, 1080, "none", of, []).View;
            Assert.All(view.Spots.Where(s => s.Subject is ItemIcon { About.Name: "Belt" }), s => Assert.Equal(ItemPanel.Bag, s.Panel));
            Assert.DoesNotContain(view.Spots, s => s.Panel is ItemPanel.Character or ItemPanel.Mercenary);
        }

        var misread = new Item { Id = new UnitId(1), Class = ItemId.Belt, Quality = ItemQuality.Magic, Location = ItemLocation.Mercenary, Position = new D2Dotnet.Point(8, 0) };
        Assert.Empty(new Possessions(GoldenGame.Install!.Data).Of(new Inventory { Items = [misread, misread with { Id = new UnitId(2), Location = ItemLocation.Equipped }] }).Worn);
        // A mercenary has no place for a belt, gloves, boots, rings or an amulet.
        Assert.Equal([1, 3, 4, 5], ItemsView.MercenarySlots.Keys.Order());
    }

    [Fact]
    public void The_rows_of_the_belt_the_game_does_not_show_go_up_from_the_one_it_does_a_column_over_each_of_its_own()
    {
        // (As in the game's memory: 0 to 15 across, never a second number.)
        var items = new ItemsPanelModel { BeltRows = 4, Belt = [.. Enumerable.Range(0, 16).Select(i => new ItemIcon(new ItemDescription { Name = $"{i}", Base = "Potion" }, null, i, 0, 1, 1))] };
        foreach (var (width, height) in new[] { (1280, 720), (1920, 1080), (2560, 1440) })
        {
            using var renderer = OverlayLayoutTests.Renderer();
            using var picture = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(picture);
            renderer.Draw(g, picture.Size, new OverlayScene { Now = T0, Items = items with { Stash = [new Supply("Perfect Ruby", 17)] } });
            var view = renderer.View!;
            var cells = view.Spots.Where(s => s.Subject is ItemIcon).Select(s => s.Box).ToList();
            Assert.Equal(12, cells.Count);
            // (hudpanelhd's belt: its first cell from 262 to 360 right of the middle, 125 from one to the next, on a screen 2160 high.)
            var (scale, pixel) = (OverlayLayout.Of(picture.Size).Scale, height / 2160.0);
            for (var place = 0; place < 12; place++)
            {
                Assert.Equal(width / 2.0 + (311 + place % 4 * 125) * pixel, (cells[place].X + cells[place].Width / 2) * scale, 1.5);
                Assert.Equal(cells[place % 4].Y - place / 4 * cells[0].Height, cells[place].Y, 0.01);
            }

            Assert.InRange(cells[0].Bottom * scale, height - 235 * pixel, height - 210 * pixel);
        }
    }

    [GoldenFact]
    public void What_an_item_asks_for_is_held_against_who_has_it()
    {
        var model = OverlayItems.Model;
        // (Ancient Armor wants a strength of 100, the character has 90; the Bardiche 40, they have 102.)
        var armour = model.Worn.Single(i => i.About.Name == "Ancient Armor");
        var theirWeapon = model.Mercenary.Single(i => i.About.Name == "Strength");
        Assert.Equal((true, false), (armour.IsLacking, theirWeapon.IsLacking));
        Color Ink(ItemIcon item) => TipWords.Of(item).SelectMany(l => l.Texts).Single(t => t.Text.StartsWith("Required Str", StringComparison.Ordinal)).Ink;
        Assert.Equal((Color.FromArgb(252, 70, 70), Color.FromArgb(240, 240, 240)), (Ink(armour), Ink(theirWeapon)));
    }

    [GoldenFact]
    public void A_tooltip_has_the_games_lines_in_the_games_order()
    {
        var model = OverlayItems.Model;
        string[] Lines(ItemIcon item) => [.. TipWords.Of(item).Select(l => string.Join(" | ", l.Texts.Select(t => t.Text)))];
        var sword = Lines(model.Worn.Single(i => i.X == 4));
        Assert.Equal(["Spirit", "Crystal Sword", "One-Hand Damage: 5 to 15", "Durability: 17 of 20", "Required Strength: 43", "Required Level: 25", "Sword Class"], sword[..7]);
        Assert.Equal(["Socketed (4)", "", "worn by them", "Holds | Tal Rune | Thul Rune | Ort Rune | Amn Rune"], sword[^4..]);
        // (A magic item's base is in its name; a charm says what to do with it; a set lists its pieces, those worn first told apart.)
        Assert.Equal(["Small Charm", "Keep in Inventory to Gain Bonus"], Lines(model.Carried.First(i => i.About.Name == "Small Charm"))[..2]);
        var wrap = TipWords.Of(model.Worn.Single(i => i.X == 8)).SelectMany(l => l.Texts).ToList();
        Assert.Equal(Color.FromArgb(0, 252, 0), wrap.Single(t => t.Text == "Sigon's Guard").Ink);
        Assert.Equal(Color.FromArgb(252, 70, 70), wrap.Single(t => t.Text == "Sigon's Visor").Ink);
        Assert.Contains("Perfect Amethyst", string.Concat(Lines(model.Carried.Single(i => i.Holds.Count > 0))), StringComparison.Ordinal);
    }

    // A wand as the game itself told it on a screenshot of 14 December 2026, line for line.
    private static Item Wand(ItemNames names) => Enumerable.Range(1, 2000).Select(suffix => new Item
    {
        Id = new UnitId(1), Class = ItemId.BurntWand, Info = GoldenGame.Install!.Data.Items.Find(ItemId.BurntWand), Quality = ItemQuality.Magic, IsIdentified = true, Location = ItemLocation.Inventory,
        Position = new D2Dotnet.Point(2, 0), Affixes = new ItemAffixes(0, 0, 0, suffix), BaseStats = OverlayItems.Stats((StatId.MinDamage, 8, 0), (StatId.MaxDamage, 18, 0)),
        Stats = OverlayItems.Stats((StatId.MinDamage, 8, 0), (StatId.MaxDamage, 18, 0), (StatId.Durability, 13, 0), (StatId.MaxDurability, 15, 0), (StatId.SingleSkill, 1, (int)SkillId.PoisonNova),
            (StatId.ItemChargedSkill, (11 << 8) + 2, ((int)SkillId.Enchant << 6) + 1)),
    }).First(i => names.Name(i).EndsWith("of Enchantment", StringComparison.Ordinal));

    [GoldenFact]
    public void An_item_is_told_as_the_game_told_it()
    {
        var item = Wand(new ItemNames(GoldenGame.Install!.Data));
        var wand = Assert.Single(new Possessions(GoldenGame.Install.Data).Of(new Inventory { Items = [item] }, OverlayItems.Me).Carried);
        Assert.Equal(["Burnt Wand of Enchantment", "One-Hand Damage: 8 to 18", "Durability: 13 of 15", "Required Strength: 25", "Required Level: 30", "Staff Class", "+1 to Poison Nova (Necromancer Only)",
            "Level 1 Enchant (2/11 Charges)", "+50% Damage to Undead", "", "in their bag"], TipWords.Of(wand).Select(l => string.Concat(l.Texts.Select(t => t.Text))));
        // (A Sorceress is asked less for an affix of their own skill.)
        Assert.Contains("Required Level: 48", new ItemDescriber(GoldenGame.Install.Data).Describe(item, new ItemReader { Class = CharacterClass.Barbarian }).Requirements.Select(r => r.Text));
        if (Environment.GetEnvironmentVariable("D2DOTNET_OVERLAY_PICTURES") is not { } folder)
            return;
        using var renderer = OverlayLayoutTests.Renderer();
        using var picture = new Bitmap(2189, 1387, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(picture);
        g.Clear(Color.FromArgb(255, 58, 50, 40));
        var scene = Scene(2189, 1387, "none");
        scene.Items = scene.Items! with { Carried = [wand with { Picture = new ItemArt(GoldenGame.Install.Data, GoldenGame.Install.Files).Of(item) }] };
        renderer.Draw(g, picture.Size, scene);
        renderer.Pointer = Centre(renderer.View!.Spots.Single(s => s is { Panel: ItemPanel.Bag, Subject: ItemIcon }), 2189, 1387);
        renderer.Draw(g, picture.Size, scene);
        picture.Save(Path.Combine(folder, "items-2189x1387-the-games-wand.png"), ImageFormat.Png);
    }

    [GoldenFact]
    public void The_same_items_give_the_same_view_and_only_a_changed_one_a_new()
    {
        var possessions = new Possessions(GoldenGame.Install!.Data);
        var inventory = OverlayItems.Inventory;
        var first = possessions.Of(inventory, OverlayItems.Me, OverlayItems.Mercenary);
        Assert.Equal(first, possessions.Of(OverlayItems.Inventory, OverlayItems.Me, OverlayItems.Mercenary));
        var ring = inventory.Items.First(i => i.Class == ItemId.Ring);
        var changed = inventory with { Items = [.. inventory.Items.Select(i => i.Id == ring.Id ? i with { Stats = OverlayItems.Stats((StatId.MaxMana, 90, 0)) } : i)] };
        var second = possessions.Of(changed, OverlayItems.Me, OverlayItems.Mercenary);
        Assert.Equal((1, 0), (first.Worn.Zip(second.Worn).Count(c => !c.First.Equals(c.Second)), first.Carried.Zip(second.Carried).Count(c => !c.First.Equals(c.Second))));
        Assert.True(new OverlayScene { Now = T0, Items = first }.SameAs(new OverlayScene { Now = T0.AddSeconds(9), Items = first with { } }));
        Assert.False(new OverlayScene { Now = T0, Items = first }.SameAs(new OverlayScene { Now = T0, Items = second }));
    }

    [GoldenFact]
    public void The_view_is_the_same_in_a_town_and_where_the_character_fights_and_gone_without_them()
    {
        var seen = new List<ItemsPanelModel?>();
        foreach (var area in new[] { AreaId.KurastDocks, AreaId.ChaosSanctuary })
        {
            var state = new OverlayTests.OverlayFakeState { Snapshot = new GameSnapshot { Player = OverlayItems.Me with { Area = area }, Inventory = OverlayItems.Inventory } };
            var possessions = new Possessions(GoldenGame.Install!.Data);
            var scene = new OverlayScene { Now = T0 };
            possessions.Contribute(new OverlayContext(state, scene));
            seen.Add(scene.Items);
            state.Snapshot = new GameSnapshot();
            var gone = new OverlayScene { Now = T0.AddSeconds(3) };
            possessions.Contribute(new OverlayContext(state, gone));
            Assert.Null(gone.Items);
        }

        Assert.Equal(seen[0]!.Carried.Select(i => (i.X, i.Y, i.About.Name)), seen[1]!.Carried.Select(i => (i.X, i.Y, i.About.Name)));
    }

    // ---- Where it is ----

    [Theory]
    [MemberData(nameof(OverlayLayoutTests.Windows), MemberType = typeof(OverlayLayoutTests))]
    public void Every_part_is_clear_of_everything_and_every_item_is_found_under_the_pointer_with_its_tooltip_whole(int width, int height, string open)
    {
        var (layout, view, before) = View(width, height, open, OverlayItems.Model, OverlayItems.Wishes);
        var window = new Size(width, height);
        // (The belt's rows are where the game's own belt is, between the globes: in the box round them, and clear of the rest.)
        Assert.All(view.Panels, p => Assert.DoesNotContain(before, t => t.IntersectsWith(p.Value) && !(p.Key == ItemPanel.Belt && t == layout.Controls)));
        if (view.Panels.TryGetValue(ItemPanel.Belt, out var belt))
            Assert.True(layout.Controls.Contains(belt), $"{belt} outside {layout.Controls}");
        Assert.All(view.Panels.Values, p => Assert.DoesNotContain(view.Panels.Values, o => o != p && o.IntersectsWith(p)));
        Assert.All(view.Panels.Values, p => Assert.True(p is { Left: >= 0, Top: >= 0 } && p.Right <= layout.Width && p.Bottom <= layout.Height, $"{p} outside {layout.Width}x{layout.Height}"));
        if (open == "none" && (width, height) is not (800, 600) and not (1024, 768))
            Assert.Equal(5, view.Panels.Count);

        using var letters = new GlyphFont(GoldenGame.IsInstalled ? GoldenGame.Install!.Files.ReadFile("data/hd/ui/fonts/exocetblizzardot-medium.otf") : null, FontFamily.GenericSerif);
        foreach (var spot in view.Spots)
        {
            Assert.True(RectangleF.Inflate(view.Panels[spot.Panel], 1, 1).Contains(spot.Box), $"{spot.Subject} at {spot.Box} is outside its part {view.Panels[spot.Panel]}");
            Assert.Same(spot, view.At(new PointF(spot.Box.X + spot.Box.Width / 2, spot.Box.Y + spot.Box.Height / 2)));
            Assert.DoesNotContain(view.Spots, o => !ReferenceEquals(o, spot) && RectangleF.Inflate(o.Box, -0.5f, -0.5f).IntersectsWith(RectangleF.Inflate(spot.Box, -0.5f, -0.5f)));

            var words = TipWords.Of(spot.Subject);
            var scale = (float)layout.Scale;
            var tip = Tooltip.Over(new RectangleF(spot.Box.X * scale, spot.Box.Y * scale, spot.Box.Width * scale, spot.Box.Height * scale), window, words, letters.Width);
            Assert.True(new Rectangle(Point.Empty, window).Contains(tip.Box), $"{tip.Box} outside {window}");
            static string Letters(IEnumerable<string> texts) => string.Concat(texts).Replace(" ", "", StringComparison.Ordinal).Replace("·", "", StringComparison.Ordinal);
            Assert.Equal(Letters(words.SelectMany(l => l.Texts).Select(t => t.Text)), Letters(tip.Pieces.Select(p => p.Text)));
            Assert.All(tip.Pieces, p => Assert.True(p.X >= 0 && p.X + letters.Width(p.Text) * tip.Em <= tip.Box.Width + 1 && p.Y + tip.Em * Tooltip.Pitch <= tip.Box.Height + 1, $"\"{p.Text}\" leaves its box"));
        }

        Assert.Null(view.At(new PointF(layout.Width / 2f, layout.Height / 2f)));
    }

    [Fact]
    public void The_middle_where_the_character_plays_stays_free()
    {
        foreach (var (width, height) in new[] { (1280, 720), (1920, 1080), (2560, 1440), (3440, 1440) })
        {
            var (layout, view, _) = View(width, height, "none", OverlayItems.Model, OverlayItems.Wishes);
            var free = width == 1280 ? 0.33 : 0.5;
            var middle = Rectangle.FromLTRB((int)(layout.Width * (1 - free) / 2) + 1, 0, (int)(layout.Width * (1 + free) / 2) - 1, layout.Height);
            Assert.All(view.Panels.Where(p => p.Key != ItemPanel.Belt), p => Assert.False(p.Value.IntersectsWith(middle), $"{width}x{height}: {p} in {middle}"));
        }
    }

    [Fact]
    public void Sockets_stand_as_the_game_sets_them()
    {
        Assert.Equal([new PointF(1, 0.5f), new PointF(1, 1.5f), new PointF(1, 2.5f)], ItemsView.Sockets(3, 2, 3));
        Assert.Equal([new PointF(0.5f, 1), new PointF(1.5f, 1), new PointF(0.5f, 3), new PointF(1.5f, 3)], ItemsView.Sockets(4, 2, 4));
        Assert.Equal(new PointF(1, 2), ItemsView.Sockets(5, 2, 4)[2]);
        Assert.Equal([new PointF(0.5f, 0.5f), new PointF(0.5f, 1.5f)], ItemsView.Sockets(2, 1, 2));
        Assert.All(Enumerable.Range(1, 6), n => Assert.Equal(n, ItemsView.Sockets(n, 2, 4).Distinct().Count()));
    }

    [Fact]
    public void Long_lines_are_broken_between_words_and_nothing_is_left_out()
    {
        foreach (var text in new[] { "15% Chance to cast level 22 Corpse Explosion when you Kill an Enemy", "+3 to Poison and Bone Skills (Necromancer Only)", new string('W', 90), "a" })
        {
            var lines = Tooltip.Broken(text, 20, t => t.Length);
            Assert.Equal(text.Replace(" ", "", StringComparison.Ordinal), string.Concat(lines).Replace(" ", "", StringComparison.Ordinal));
            Assert.All(lines, l => Assert.InRange(l.Length, 1, 20));
        }
    }

    // ---- What is drawn ----

    [GoldenFact]
    public void The_tooltip_is_in_the_games_own_font_as_wide_as_the_game_writes_it()
    {
        using var letters = new GlyphFont(GoldenGame.Install!.Files.ReadFile("data/hd/ui/fonts/exocetblizzardot-medium.otf"), FontFamily.GenericSerif);
        Assert.True(letters.IsTheGames);
        // (Measured on a screenshot of a shop: 612 of the 2160 pixels' units at a size of 48.)
        Assert.InRange(letters.Width("Greater Healing Potion") * 48, 590, 625);
    }

    [Fact]
    public void Only_what_the_pointer_is_on_is_told_at_once_and_only_a_change_asks_for_a_frame()
    {
        using var renderer = OverlayLayoutTests.Renderer();
        using var picture = new Bitmap(1920, 1080, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(picture);
        var scene = Scene(1920, 1080, "none");
        renderer.Draw(g, picture.Size, scene);
        Assert.Null(renderer.Tip);
        Assert.False(renderer.IsElsewhere(null));
        Assert.False(renderer.IsElsewhere(new Point(960, 500)));
        var spot = renderer.View!.Spots.First(s => s.Subject is ItemIcon);
        var on = Centre(spot, 1920, 1080);
        Assert.True(renderer.IsElsewhere(on));
        renderer.Pointer = on;
        // (The very next frame has it, and makes nothing else anew.)
        var made = renderer.Made;
        renderer.Draw(g, picture.Size, scene);
        Assert.Equal(made + 1, renderer.Made);
        Assert.NotNull(renderer.Tip);
        Assert.False(renderer.IsElsewhere(on));
        Assert.False(renderer.IsElsewhere(on with { X = on.X + 1 }));
        Assert.True(renderer.IsElsewhere(null));
        renderer.Pointer = null;
        renderer.Draw(g, picture.Size, scene);
        Assert.Null(renderer.Tip);
        // (The pointer is nowhere over a window that is not there.)
        Assert.Null(UserPointer.Over(0));
    }

    [Fact]
    public void Frames_of_the_same_items_make_no_picture_anew()
    {
        using var renderer = OverlayLayoutTests.Renderer();
        using var picture = new Bitmap(2560, 1440, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(picture);
        var (with, without) = (Scene(2560, 1440, "none"), Scene(2560, 1440, "none"));
        (without.Items, without.Wishes) = (null, []);
        double Best(OverlayScene scene) => Enumerable.Range(0, 30).Min(_ =>
        {
            var watch = Stopwatch.StartNew();
            renderer.Draw(g, picture.Size, scene);
            return watch.Elapsed.TotalMilliseconds;
        });
        var (more, less) = (Best(with), Best(without));
        renderer.Draw(g, picture.Size, with);
        renderer.Pointer = Centre(renderer.View!.Spots[0], 2560, 1440);
        renderer.Draw(g, picture.Size, with);
        // (Counted, not timed: the time is the machine's, and is only written down with the pictures.)
        var made = renderer.Made;
        Assert.True(made > 0);
        var told = Best(with);
        Assert.Equal(made, renderer.Made);
        if (Environment.GetEnvironmentVariable("D2DOTNET_OVERLAY_PICTURES") is { } folder)
            File.WriteAllText(Path.Combine(folder, "frame-time.txt"), $"{told:0.00} ms with a tooltip, {more:0.00} ms with the items, {less:0.00} ms without (2560x1440)");
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1440)]
    [InlineData(3440, 1440)]
    public void Frames_are_drawn_and_saved_for_a_look(int width, int height)
    {
        var folder = Environment.GetEnvironmentVariable("D2DOTNET_OVERLAY_PICTURES");
        using var renderer = OverlayLayoutTests.Renderer();
        using var picture = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(picture);
        Func<ItemSpot, bool>?[] which =
        [
            null, s => s is { Panel: ItemPanel.Character, Subject: ItemIcon { X: 4 } }, s => s is { Panel: ItemPanel.Character, Subject: ItemIcon { X: 8 } }, s => s is { Panel: ItemPanel.Mercenary, Subject: ItemIcon { X: 4 } },
            s => s is { Panel: ItemPanel.Bag, Subject: ItemIcon { About.IsIdentified: false, Width: 2 } }, s => s.Panel == ItemPanel.Wishes, s => s.Subject is IReadOnlyList<Supply>,
        ];
        string[] names = ["none", "them-weapon", "them-belt", "mercenary-weapon", "bag-unidentified", "wish", "stash"];
        foreach (var (wanted, name) in which.Zip(names))
        {
            // (Some ground to see it over: lighter and darker patches, as the game has.)
            g.Clear(Color.FromArgb(255, 58, 50, 40));
            using (var patch = new SolidBrush(Color.FromArgb(255, 92, 80, 60)))
            {
                for (var i = 0; i < 60; i++)
                    g.FillEllipse(patch, i * 397 % width, i * 211 % height, 140, 70);
            }

            if (wanted is not null && renderer.View!.Spots.FirstOrDefault(wanted) is { } spot)
                renderer.Pointer = Centre(spot, width, height);
            renderer.Draw(g, picture.Size, Scene(width, height, "none"));
            if (wanted is not null && GoldenGame.IsInstalled)
                Assert.NotNull(renderer.Tip);
            if (folder is not null)
                picture.Save(Path.Combine(folder, $"items-{width}x{height}-{name}.png"), ImageFormat.Png);
        }
    }

    internal static Point Centre(ItemSpot spot, int width, int height)
    {
        var scale = OverlayLayout.Of(new Size(width, height)).Scale;
        return new Point((int)((spot.Box.X + spot.Box.Width / 2) * scale), (int)((spot.Box.Y + spot.Box.Height / 2) * scale));
    }

    internal static OverlayScene Scene(int width, int height, string open)
    {
        var menus = OverlayLayoutTests.Of(open);
        return OverlayLayoutTests.Scene(menus, OverlayLayoutTests.Character(width, height, menus));
    }

    private static (OverlayLayout Layout, ItemsView View, IReadOnlyList<Rectangle> Before) View(int width, int height, string open, ItemsPanelModel items, IReadOnlyList<WishGoal> wishes)
    {
        var menus = OverlayLayoutTests.Of(open);
        var (x, y) = OverlayLayoutTests.Character(width, height, menus);
        var layout = OverlayLayout.Of(new Size(width, height), menus, new D2Dotnet.Point(x, y));
        _ = (layout.PlaceStrip(24), layout.Place(OverlaySide.Left, 260, 260, mayMove: true), layout.Place(OverlaySide.Right, 300, 300), layout.Place(OverlaySide.Left, 106, 34, fromBottom: true));
        var before = layout.Taken.ToList();
        return (layout, ItemsView.Of(layout, items, wishes, t => t.Length * 6.2f), before);
    }
}
