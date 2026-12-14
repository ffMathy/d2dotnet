using System.Drawing;
using System.Drawing.Imaging;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Game;
using D2Dotnet.Overlay;
using D2Dotnet.Overlay.Contributors;

namespace D2Dotnet.Automation.Tests.Overlays;

/// <summary>
/// The overlay keeps clear of the game's own interface at every size and shape of the window, from a small one to a 4K or
/// ultra-wide full screen, whichever of the game's panels is open. With D2DOTNET_OVERLAY_PICTURES set to a folder, the
/// frames are saved there with the game's parts drawn in as grey boxes.
/// </summary>
public sealed class OverlayLayoutTests
{
    private static readonly OpenMenus None = default;
    private static readonly OpenMenus Inventory = new() { Inventory = true };
    private static readonly OpenMenus Stash = new() { Stash = true };
    private static readonly OpenMenus Both = new() { Inventory = true, Stash = true };
    private static readonly OpenMenus Map = new() { MapShown = true };

    private static readonly (int Width, int Height)[] Sizes =
    [
        (800, 600), (1024, 768), (1280, 720), (1280, 800), (1366, 768), (1600, 900), (1600, 1200), (1920, 1080), (1920, 1200), (2189, 1387), (2560, 1080),
        (2560, 1440), (3440, 1440), (3840, 2160), (5120, 1440),
    ];

    public static TheoryData<int, int, string> Windows
    {
        get
        {
            var all = new TheoryData<int, int, string>();
            foreach (var (width, height) in Sizes)
            {
                foreach (var menus in new[] { "none", "inventory", "stash", "both", "map" })
                    all.Add(width, height, menus);
            }

            return all;
        }
    }

    private static OpenMenus Of(string menus) => menus switch { "inventory" => Inventory, "stash" => Stash, "both" => Both, "map" => Map, _ => None };

    // Where she stands with the panels open (her view moves, see WorldMarkers).
    private static (int X, int Y) Her(int width, int height, OpenMenus menus) =>
        (width / 2 + (int)(WorldMarkers.PanelShift(menus) * height * 0.32), (int)(height * 0.46));

    [Theory]
    [MemberData(nameof(Windows))]
    public void No_card_covers_a_part_of_the_game_another_card_or_her(int width, int height, string open)
    {
        var menus = Of(open);
        var (x, y) = Her(width, height, menus);
        var layout = OverlayLayout.Of(new Size(width, height), menus, new D2Dotnet.Point(x, y));
        var game = layout.Taken.ToList();
        var cards = new List<Rectangle>();
        void Keep(Rectangle? card)
        {
            if (card is { } c)
                cards.Add(c);
        }

        Keep(layout.PlaceStrip(24));
        var chip = layout.Place(OverlaySide.Left, 260, 260, mayMove: true);
        Keep(chip);
        var skills = layout.Place(OverlaySide.Right, 300, 300);
        Keep(skills);
        Keep(layout.Place(OverlaySide.Right, 700, 130));
        Keep(layout.Place(OverlaySide.Left, 106, 34, fromBottom: true));

        Assert.All(cards, c => Assert.DoesNotContain(game, p => p.IntersectsWith(c)));
        Assert.All(cards, c => Assert.DoesNotContain(cards, o => o != c && o.IntersectsWith(c)));
        Assert.All(cards, c => Assert.True(c is { Left: >= 0, Top: >= 0 } && c.Right <= layout.Width && c.Bottom <= layout.Height, $"{c} outside {layout.Width}x{layout.Height}"));
        if (open is "none" or "map")
        {
            // With no panel of the game's open what she does always has its place, and every card its own.
            Assert.NotNull(chip);
            // (800 by 600 with the map's text at the right has no height left for the items under the skills.)
            Assert.True(cards.Count >= (width < 1024 ? 3 : 4), $"{cards.Count} cards");
        }
    }

    [Theory]
    [InlineData(2189, 1387, 1.0)]
    [InlineData(3840, 2160, 1.557)]
    [InlineData(1920, 1080, 0.8)]
    [InlineData(1280, 720, 0.8)]
    public void The_cards_grow_with_the_window_and_never_below_what_can_be_read(int width, int height, double scale) =>
        Assert.Equal(scale, OverlayLayout.Of(new Size(width, height)).Scale, 3);

    [Fact]
    public void The_game_s_parts_are_where_its_layout_files_put_them()
    {
        // (A 3840 by 2160 screen, the one the game's layouts are drawn for: units times the scale are its pixels.)
        var layout = OverlayLayout.Of(new Size(3840, 2160));
        Rectangle Pixels(Rectangle r) => new((int)(r.X * layout.Scale), (int)(r.Y * layout.Scale), (int)(r.Width * layout.Scale), (int)(r.Height * layout.Scale));
        Assert.True(Pixels(layout.Portraits).Contains(new Rectangle(46, 41, 118, 172)));
        Assert.True(Pixels(layout.Controls) is { X: <= 466, Y: <= 1748 } controls && controls.Right >= 3374);
        Assert.True(Pixels(layout.PointButtons) is { X: <= 872, Y: <= 1374 } buttons && buttons.Right >= 2960);
    }

    [Theory]
    [MemberData(nameof(Windows))]
    public void A_frame_is_drawn_at_every_size(int width, int height, string open)
    {
        var menus = Of(open);
        var folder = Environment.GetEnvironmentVariable("D2DOTNET_OVERLAY_PICTURES");
        using var picture = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(picture);
        var her = Her(width, height, menus);
        if (folder is not null)
        {
            g.Clear(Color.FromArgb(255, 52, 46, 38));
            var layout = OverlayLayout.Of(new Size(width, height), menus, new D2Dotnet.Point(her.X, her.Y));
            using var grey = new SolidBrush(Color.FromArgb(255, 105, 105, 105));
            foreach (var part in layout.Taken)
                g.FillRectangle(grey, (float)(part.X * layout.Scale), (float)(part.Y * layout.Scale), (float)(part.Width * layout.Scale), (float)(part.Height * layout.Scale));
        }

        using var renderer = new OverlayRenderer(GameFont());
        renderer.Draw(g, new Size(width, height), Scene(menus, her));
        if (folder is not null)
            picture.Save(Path.Combine(folder, $"{width}x{height}-{open}.png"), ImageFormat.Png);
    }

    private static byte[]? GameFont() => GoldenGame.IsInstalled ? GoldenGame.Install!.Files.ReadFile("data/hd/ui/fonts/formal436bt.ttf") : null;

    private static OverlayScene Scene(OpenMenus menus, (int X, int Y) her)
    {
        var now = new DateTime(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc);
        ItemLine Item(string name, string @base, ItemQuality quality, string specs) => new(name, @base, quality, false, specs);
        return new OverlayScene
        {
            Now = now, Quest = "Terror's End", Step = "a Meteor on the Storm Casters", Why = "they stand between her and the last seal (Terror's End)",
            Vitals = new OverlayVitals(82, 64), Me = her, Menus = menus, Rewards = "Rewards waiting: Larzuk's sockets",
            ActQuests = new ActQuestStrip("Act 4", [true, true, false]),
            Enemies = [(her.X + 120, her.Y - 60), (her.X + 160, her.Y - 20)],
            Route = Enumerable.Range(0, 14).Select(i => (her.X + i * 14, her.Y - i * 8)).ToList(),
            Events = Enumerable.Range(0, 5).Select(i => new OverlayEvent(now.AddSeconds(i * 9 - 45), "Killed StormCaster", Color.FromArgb(230, 110, 90))).ToList(),
            Character = new CharacterPanelModel
            {
                Level = 63, Class = CharacterClass.Sorceress, Area = AreaId.ChaosSanctuary, Act = ActId.Act4, Difficulty = Difficulty.Nightmare, Gold = 123456,
                Strength = new StatLine(65, 55), Dexterity = new StatLine(40, 34), Vitality = new StatLine(170, 170), Energy = new StatLine(85, 75),
                UnspentStats = 5, Resists = new Resistances(64, 33, 30, -20),
                Skills = [new(1, SkillId.FireBall, 24, "Fire"), new(1, SkillId.Meteor, 22, "Fire"), new(1, SkillId.FireBolt, 20, "Fire"), new(1, SkillId.FireMastery, 12, "Fire"),
                    new(1, SkillId.Warmth, 5, "Fire"), new(2, SkillId.Teleport, 2, "Lightning"), new(2, SkillId.StaticField, 4, "Lightning"), new(3, SkillId.FrozenArmor, 2, "Cold")],
            },
            Items = new ItemsPanelModel
            {
                Carried = [Item("Grand Charm", "", ItemQuality.Magic, "+27 to Life"), Item("Small Charm", "", ItemQuality.Magic, "Fire Resist +7%"), Item("Small Charm", "", ItemQuality.Magic, "Fire Resist +5%"),
                    Item("Ring", "", ItemQuality.Rare, "Unidentified")],
                Plain = ["14 Tome of Town Portal", "9 Tome of Identify", "Horadric Cube", "3 Key", "Ral Rune", "Antidote Potion"],
                Belt = ["8 Super Healing Potion", "6 Super Mana Potion", "2 Full Rejuvenation Potion"],
                Stashed = 27,
                Worn = [new("Lore", "Helm", ItemQuality.Normal, true, "Defense 16 · +1 to All Skills · +10 to Energy · Lightning Resist +30% · Damage Reduced by 7 · +2 to Mana after each Kill · +2 to Light Radius · Socketed (2)"),
                    Item("Amulet", "", ItemQuality.Magic, "All Resistances +21"),
                    new("Stealth", "Hard Leather Armor", ItemQuality.Normal, true, "Defense 21 · +25% Faster Run/Walk · +25% Faster Cast Rate · +25% Faster Hit Recovery · +6 to Dexterity · Regenerate Mana 15% · Poison Resist +30% · Magic Damage Reduced by 3 · Socketed (2)"),
                    new("Leaf", "Gnarled Staff", ItemQuality.Normal, true, "Damage 4-12 · Defense 126 · +3 to Fire Skills · Adds 5-30 fire damage · +3 to Fire Bolt · +3 to Warmth · +2 to Inferno · +3 to Blaze · Cold Resist +33% · +2 to Mana after each Kill · Socketed (2)"),
                    Item("Manald Heal", "Ring", ItemQuality.Unique, "7% Mana stolen per hit · +10% Faster Cast Rate · Replenish Life +6 · +20 to Life · Regenerate Mana 20%"),
                    Item("Ring", "", ItemQuality.Magic, "+63 to Mana"), Item("Sigon's Wrap", "Plated Belt", ItemQuality.Set, "Defense 8 · +20 to Life · Fire Resist +20%"),
                    Item("Heavy Boots", "", ItemQuality.Magic, "Defense 6 · Fire Resist +32%"),
                    Item("Magefist", "Light Gauntlets", ItemQuality.Unique, "Defense 24 · +1 to Fire Skills · +20% Faster Cast Rate · Adds 1-6 fire damage · Regenerate Mana 25%")],
            },
        };
    }
}
