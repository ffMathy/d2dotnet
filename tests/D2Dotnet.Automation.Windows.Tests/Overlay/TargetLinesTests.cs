using System.Drawing;
using System.Drawing.Imaging;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Overlay;
using D2Dotnet.Overlay.Contributors;
using Microsoft.Extensions.Time.Testing;
using Point = D2Dotnet.Point;

namespace D2Dotnet.Automation.Tests.Overlays;

/// <summary>
/// The lines to the targets the character aims at, one for each kind of attack (bolt, blow, area), each with its skill's icon from the
/// game's files; and the last events told whole, wrapped, with no time.
/// </summary>
public sealed class TargetLinesTests
{
    private static readonly DateTime T0 = new(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);

    [GoldenFact]
    public void Every_class_skill_and_the_plain_attack_have_their_icon_from_the_game()
    {
        var art = new SkillArt(GoldenGame.Install!.Data, GoldenGame.Install.Files);
        SkillId[] skills = [SkillId.Meteor, SkillId.FrozenOrb, SkillId.FireBall, SkillId.BlessedHammer, SkillId.BoneSpear, SkillId.LightningFury, SkillId.Firestorm,
            SkillId.FireBlast, SkillId.WarCry, SkillId.AttackSkill, SkillId.MiasmaBolt];
        foreach (var skill in skills)
        {
            var icon = art.Of(skill);
            Assert.True(icon is not null, $"{skill} has no icon");
            // (Square icons with something drawn on them: one picture of the sheet, not the sheet or an empty cel.)
            Assert.InRange(icon.Width, 24, 128);
            // (Nearly square: a cel of the Sorceress's sheet is 67 by 65, the picture with the gap after it.)
            Assert.InRange(icon.Width - icon.Height, 0, 4);
            Assert.Contains(Enumerable.Range(0, icon.Width * icon.Height), i => icon.Pixels.Span[i * 4 + 3] > 0);
        }

        // (Each a whole picture of its sheet, its frame's rivets in both top corners, not a cut across two: at 65 of the
        // Sorceress's 67 each slid into the next.)
        foreach (var skill in skills)
        {
            var icon = art.Of(skill)!;
            bool Drawn(int x, int y) => icon.Pixels.Span[(y * icon.Width + x) * 4 + 3] > 200;
            Assert.True(Drawn(3, 3) && Drawn(icon.Width - 4, 3) && Drawn(3, icon.Height - 4) && Drawn(icon.Width - 4, icon.Height - 4), $"{skill}'s icon is cut across two");
        }

        Assert.Equal(67, art.Of(SkillId.FrozenOrb)!.Width);

        // (Two skills, two pictures.)
        Assert.False(art.Of(SkillId.Meteor)!.Pixels.Span.SequenceEqual(art.Of(SkillId.FrozenOrb)!.Pixels.Span));
    }

    [GoldenFact]
    public void The_kind_of_every_class_attack_comes_from_the_game_tables()
    {
        var traits = GoldenGame.Install!.Data.SkillTraits;
        AttackKind? Kind(SkillId skill) => AttackAims.KindOf(traits.Find(skill), blow: false);
        // Blasts all round where they land, of the Sorceress, the Amazon, the Druid, the Assassin and the Warlock.
        Assert.All([SkillId.Meteor, SkillId.FrozenOrb, SkillId.FireBall, SkillId.Blizzard, SkillId.LightningFury, SkillId.Fissure, SkillId.FireBlast, SkillId.Abyss],
            s => Assert.Equal(AttackKind.Area, Kind(s)));
        // Bolts: the Sorceress's, the Necromancer's, the Amazon's.
        Assert.All([SkillId.FireBolt, SkillId.IceBolt, SkillId.BoneSpear, SkillId.MagicArrow], s => Assert.Equal(AttackKind.Bolt, Kind(s)));
        // A curse is no attack; a blow is a blow whatever the skill.
        Assert.Null(Kind(SkillId.AmplifyDamage));
        Assert.Equal(AttackKind.Melee, AttackAims.KindOf(traits.Find(SkillId.Zeal), blow: true));
    }

    [Fact]
    public void The_last_aim_of_each_kind_is_drawn_from_them_for_a_moment_and_none_in_town()
    {
        var bus = new AutomationEventBus();
        var time = new FakeTimeProvider(T0);
        using var lines = new TargetLines(bus, new FlatProjection(), time: time);
        bus.Publish(new AttackAimed(AttackKind.Bolt, SkillId.FireBolt, new Point(105, 100)));
        bus.Publish(new AttackAimed(AttackKind.Area, SkillId.Meteor, new Point(100, 110)));
        bus.Publish(new AttackAimed(AttackKind.Bolt, SkillId.FireBolt, new Point(110, 100)));
        var state = new OverlayTests.OverlayFakeState { Snapshot = new GameSnapshot { Player = new MainPlayer { Area = AreaId.BloodMoor, Position = new Point(100, 100) } } };
        var scene = Compose(lines, state, T0);
        Assert.Equal([(AttackKind.Bolt, (500, 300), (600, 300)), (AttackKind.Area, (500, 300), (500, 400))], scene.Targets.Select(t => (t.Kind, t.From, t.To)));

        // (A moment after, gone; a blow aimed then is drawn alone.)
        time.Advance(TargetLines.Shown + TimeSpan.FromMilliseconds(100));
        bus.Publish(new AttackAimed(AttackKind.Melee, SkillId.None, new Point(101, 100)));
        Assert.Equal([AttackKind.Melee], Compose(lines, state, time.GetUtcNow().UtcDateTime).Targets.Select(t => t.Kind));

        state.Snapshot = state.Snapshot with { Player = new MainPlayer { Area = AreaId.RogueEncampment, Position = new Point(100, 100) } };
        Assert.Empty(Compose(lines, state, time.GetUtcNow().UtcDateTime).Targets);
    }

    [Fact]
    public void A_long_event_is_kept_whole_and_drawn_wrapped_with_the_lines_to_the_targets()
    {
        var died = "Died in the Throne of Destruction to Baal Subject 4 and its Venom Lords, their life gone in 0.8 s while the character cast a Meteor at the pack.";
        Assert.Equal(died, EventFeed.AsEvent(died)?.Text);
        var scene = new OverlayScene
        {
            Now = T0,
            Me = (500, 300),
            Events = [new OverlayEvent(T0, died, Color.White), new OverlayEvent(T0, "Killed Zombie", Color.Red)],
            Targets = [new OverlayTarget(AttackKind.Bolt, SkillId.FireBolt, (500, 300), (700, 300), null), new OverlayTarget(AttackKind.Area, SkillId.Meteor, (500, 300), (500, 450), null)],
        };
        using var renderer = new OverlayRenderer();
        using var picture = new Bitmap(1920, 1080, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(picture))
            renderer.Draw(g, picture.Size, scene);
        // (The bolt's line drawn half way to its target.)
        Assert.True(picture.GetPixel(600, 300).A > 0);
    }

    private static OverlayScene Compose(IOverlayContributor contributor, IGameState state, DateTime now)
    {
        var scene = new OverlayScene { Now = now };
        contributor.Contribute(new OverlayContext(state, scene));
        return scene;
    }

    // A projection of 10 pixels a subtile, the player at (500, 300) of a client area 600 high.
    private sealed class FlatProjection : IOverlayProjection
    {
        public (int X, int Y) ToClient(Point player, Point target) => (500 + 10 * (target.X - player.X), 300 + 10 * (target.Y - player.Y));

        public int ClientHeight => 600;
    }
}
