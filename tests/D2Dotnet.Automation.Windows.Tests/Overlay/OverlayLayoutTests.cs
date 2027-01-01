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

    internal static OpenMenus Of(string menus) => menus switch { "inventory" => Inventory, "stash" => Stash, "both" => Both, "map" => Map, _ => None };

    // Where the character stands with the panels open (their view moves, see WorldMarkers).
    internal static (int X, int Y) Character(int width, int height, OpenMenus menus) =>
        (width / 2 + (int)(WorldMarkers.PanelShift(menus) * height * 0.32), (int)(height * 0.46));

    // (Dire Growler the Dark in the Jail in Hell, "Immune to Fire, Immune to Poison" behind the card: from 145 to 170 of a picture 1568 high.)
    [Theory]
    [InlineData(4500, 3000)]
    [InlineData(1920, 1080)]
    public void The_card_of_what_the_character_does_is_under_the_monster_s_immunities(int width, int height)
    {
        var layout = OverlayLayout.Of(new Size(width, height));
        Assert.True(layout.PlaceTopMiddle(500, 100).Top * layout.Scale >= height * 172 / 1568.0);
    }

    [Fact]
    public void A_card_keeps_clear_of_every_companion_s_portrait_in_the_game_s_row()
    {
        // (A Warlock's Goatman beside their mercenary: the second portrait, 204 units on, was under the character's card,
        // its name over their strength, 19 December 2026.)
        var layout = OverlayLayout.Of(new Size(3840, 2160), companions: 2);
        Rectangle Pixels(Rectangle r) => new((int)(r.X * layout.Scale), (int)(r.Y * layout.Scale), (int)(r.Width * layout.Scale), (int)(r.Height * layout.Scale));
        Assert.True(Pixels(layout.Portraits).Contains(new Rectangle(46 + 204, 41, 118, 172)));
        var card = Assert.NotNull(layout.Place(OverlaySide.Left, 300, 100));
        Assert.False(card.IntersectsWith(layout.Portraits));
    }

    // (With a mercenary, two kinds of wolves, a spirit and a bear the left cards stood in the middle of the fight, 1100 pixels from the edge: 29 December 2026.)
    [Theory]
    [InlineData(4500, 3000)]
    [InlineData(1920, 1080)]
    [InlineData(1280, 720)]
    public void The_left_cards_stay_at_the_edge_however_many_allies_there_are_one_row_down_with_any(int width, int height)
    {
        Rectangle Card(int allies, out OverlayLayout layout)
        {
            layout = OverlayLayout.Of(new Size(width, height), companions: allies);
            return Assert.NotNull(layout.Place(OverlaySide.Left, 120, 100));
        }

        Assert.Equal(new System.Drawing.Point(OverlayLayout.Gap, OverlayLayout.Gap), Card(0, out _).Location);
        var one = Card(1, out var row);
        Assert.Equal(new System.Drawing.Point(OverlayLayout.Gap, row.Portraits.Bottom + OverlayLayout.Gap), one.Location);
        foreach (var many in new[] { 2, 5, 9, 30 })
        {
            Assert.Equal(one, Card(many, out var layout));
            Assert.All(layout.PlaceAll([new Size(200, 80)], 0.4, orSome: true)!, p => Assert.False(p?.IntersectsWith(layout.Portraits)));
        }
    }

    [Theory]
    [MemberData(nameof(Windows))]
    public void No_card_covers_a_part_of_the_game_another_card_or_them(int width, int height, string open)
    {
        var menus = Of(open);
        var (x, y) = Character(width, height, menus);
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
            // With no panel of the game's open what the character does always has its place, and every card its own.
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
        var character = Character(width, height, menus);
        if (folder is not null)
        {
            g.Clear(Color.FromArgb(255, 52, 46, 38));
            var layout = OverlayLayout.Of(new Size(width, height), menus, new D2Dotnet.Point(character.X, character.Y));
            using var grey = new SolidBrush(Color.FromArgb(255, 105, 105, 105));
            foreach (var part in layout.Taken)
                g.FillRectangle(grey, (float)(part.X * layout.Scale), (float)(part.Y * layout.Scale), (float)(part.Width * layout.Scale), (float)(part.Height * layout.Scale));
        }

        using var renderer = Renderer();
        renderer.Draw(g, new Size(width, height), Scene(menus, character));
        if (folder is not null)
            picture.Save(Path.Combine(folder, $"{width}x{height}-{open}.png"), ImageFormat.Png);
    }

    /// <summary>A renderer in the game's fonts and with its pictures, where it is installed.</summary>
    internal static OverlayRenderer Renderer() => GoldenGame.IsInstalled
        ? new OverlayRenderer(GameFont(), GoldenGame.Install!.Files.ReadFile("data/hd/ui/fonts/exocetblizzardot-medium.otf")) { Art = new D2Dotnet.Data.InterfaceArt(GoldenGame.Install.Files) }
        : new OverlayRenderer();

    internal static byte[]? GameFont() => GoldenGame.IsInstalled ? GoldenGame.Install!.Files.ReadFile("data/hd/ui/fonts/formal436bt.ttf") : null;

    internal static OverlayScene Scene(OpenMenus menus, (int X, int Y) character)
    {
        var now = new DateTime(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc);
        return new OverlayScene
        {
            Now = now, Quest = "Terror's End", Step = "a Meteor on the Storm Casters", Why = "they stand between them and the last seal (Terror's End)",
            Me = character, Menus = menus, Rewards = "Rewards waiting: Larzuk's sockets",
            ActQuests = new ActQuestStrip("Act 4", [true, true, false]),
            Enemies = [(character.X + 120, character.Y - 60), (character.X + 160, character.Y - 20)],
            Map = MinimapTests.Sample,
            Character = new CharacterPanelModel
            {
                Level = 63, Class = CharacterClass.Sorceress, Area = AreaId.ChaosSanctuary, Act = ActId.Act4, Difficulty = Difficulty.Nightmare, Gold = 123456,
                Strength = new StatLine(65, 55), Dexterity = new StatLine(40, 34), Vitality = new StatLine(170, 170), Energy = new StatLine(85, 75),
                UnspentStats = 5, Resists = new Resistances(64, 33, 30, -20),
                Skills = [new(1, SkillId.FireBall, 20, "Fire", 7), new(1, SkillId.Meteor, 20, "Fire", 7), new(1, SkillId.FireBolt, 12, "Fire", 10), new(1, SkillId.FireMastery, 1, "Fire", 7),
                    new(1, SkillId.Warmth, 1, "Fire", 10), new(2, SkillId.Teleport, 1, "Lightning", 1), new(2, SkillId.StaticField, 4, "Lightning"), new(3, SkillId.FrozenArmor, 1, "Cold", 3),
                    new(4, SkillId.BattleOrders, 0, "From items", 3)],
            },
            Items = OverlayItems.Model, Wishes = OverlayItems.Wishes,
            Hotkeys = [new("End", "Stop the bot", null), new("Insert", "Keep PC and screen awake", true)],
        };
    }
}
