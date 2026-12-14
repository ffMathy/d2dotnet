using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Data;
using D2Dotnet.Overlay;

namespace D2Dotnet.Automation.Tests.Overlays;

using Point = System.Drawing.Point;

/// <summary>The user's pointer shown over the game, which hides it: when, where, how large, and that it touches nothing.</summary>
public sealed class PointerTests
{
    private const nint Game = 7, Other = 8;

    private static readonly DateTime T0 = new(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    // On the first screen, and on one left of and above it (its pixels are below 0).
    [InlineData(100, 50)]
    [InlineData(-2560, -300)]
    public void The_pointer_counts_only_in_the_games_picture_with_nothing_over_it(int left, int top)
    {
        var client = new Rectangle(left, top, 1920, 1080);
        Point? At(int x, int y, nint topmost = Game) => UserPointer.Within(new Point(left + x, top + y), client, topmost, Game);
        Assert.Equal(new Point(left + 960, top + 540), At(960, 540));
        // The edges: the first pixel and the last are in it, the next are not.
        Assert.NotNull(At(0, 0));
        Assert.NotNull(At(1919, 1079));
        Assert.Null(At(-1, 0));
        Assert.Null(At(1920, 500));
        Assert.Null(At(500, 1080));
        // Another window over the spot, or none at all.
        Assert.Null(At(960, 540, Other));
        Assert.Null(At(960, 540, 0));
    }

    [Fact]
    public void Ours_is_shown_only_while_the_game_hides_windows_own_and_never_beside_it()
    {
        var show = new PointerShow();
        var client = new Rectangle(0, 0, 1920, 1080);
        Point? Where(int ms, Point? at, bool shown) => show.Where(new PointerLook(at, client, shown), T0.AddMilliseconds(ms));
        Point here = new(500, 400), there = new(700, 420);
        Assert.Null(Where(0, here, shown: true));
        // (Between two pictures of the game's turning gauntlet there is none for a moment: no flicker.)
        Assert.Null(Where(15, here, shown: false));
        Assert.Null(Where(30, here, shown: true));
        Assert.Null(Where(45, here, shown: false));
        Assert.Equal(here, Where(90, here, shown: false));
        Assert.Equal(there, Where(91, there, shown: false));
        // Windows' own back, or the pointer off the game: gone at once.
        Assert.Null(Where(92, there, shown: true));
        Assert.Null(Where(200, null, shown: false));
        Assert.Null(Where(201, here, shown: false));
        Assert.Equal(here, Where(260, here, shown: false));
    }

    [Theory]
    [InlineData(96, 15, 22)]
    [InlineData(144, 23, 33)]
    [InlineData(192, 30, 44)]
    public void Without_the_games_art_it_is_an_arrow_as_large_as_the_screens_scaling_asks(int dpi, int width, int height)
    {
        using var arrow = PointerPicture.Of(null, 1080, dpi);
        Assert.Equal((new Size(width, height), new Point(1, 1)), (arrow.Image.Size, arrow.Tip));
        Assert.True(arrow.Image.GetPixel(arrow.Tip.X + 2, arrow.Tip.Y + 6).A > 200);
    }

    [GoldenFact]
    public void It_is_the_games_gauntlet_as_large_as_the_game_has_it_its_finger_on_the_spot()
    {
        var art = new InterfaceArt(GoldenGame.Install!.Files).Of(PointerPicture.Gauntlet);
        Assert.NotNull(art);
        // (As read off the running game: 88 by 82 pixels, its tip at (1, 8), in a window 1387 high.)
        using (var live = PointerPicture.Of(art, 1387, 144))
        {
            Assert.InRange(live.Image.Width, 86, 90);
            Assert.InRange(live.Image.Height, 80, 84);
            Assert.Equal(new Point(1, 8), live.Tip);
        }

        foreach (var height in new[] { 720, 1080, 1440, 2160 })
        {
            using var picture = PointerPicture.Of(art, height, 96);
            Assert.InRange(picture.Image.Height, height * 82 / 1387 - 1, height * 82 / 1387 + 2);
            // Nothing of it left of the tip or far above it, and the finger right at it.
            Assert.Contains(Enumerable.Range(0, 5), i => picture.Image.GetPixel(picture.Tip.X + i, picture.Tip.Y + i).A > 100);
        }

        if (Environment.GetEnvironmentVariable("D2DOTNET_OVERLAY_PICTURES") is { } folder)
            Save(folder, art);
    }

    // The overlay's scene with the pointer on an item, as a person sees it; the mark under it is the very spot.
    private static void Save(string folder, ItemPicture? art)
    {
        foreach (var (width, height, gauntlet) in new[] { (1280, 720, true), (1920, 1080, true), (2560, 1440, true), (1920, 1080, false) })
        {
            using var renderer = OverlayLayoutTests.Renderer();
            using var scene = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(scene);
            g.Clear(Color.FromArgb(255, 58, 50, 40));
            var items = ItemsViewTests.Scene(width, height, "none");
            renderer.Draw(g, scene.Size, items);
            var at = ItemsViewTests.Centre(renderer.View!.Spots.First(s => s is { Panel: ItemPanel.Mercenary, Subject: ItemIcon { X: 4 } }), width, height);
            renderer.Pointer = at;
            renderer.Draw(g, scene.Size, items);
            using var pointer = PointerPicture.Of(gauntlet ? art : null, height, 96);
            foreach (var spot in new[] { at, new Point(width / 2, height * 3 / 4) })
            {
                g.DrawLine(Pens.Red, spot.X - 12, spot.Y, spot.X - 4, spot.Y);
                g.DrawLine(Pens.Red, spot.X, spot.Y - 12, spot.X, spot.Y - 4);
                g.DrawImage(pointer.Image, new Rectangle(spot.X - pointer.Tip.X, spot.Y - pointer.Tip.Y, pointer.Image.Width, pointer.Image.Height));
            }

            scene.Save(Path.Combine(folder, $"pointer-{width}x{height}{(gauntlet ? "" : "-without-the-games-art")}.png"), ImageFormat.Png);
        }
    }

    [Fact]
    public void Its_window_goes_where_the_pointer_is_lets_clicks_through_and_takes_no_focus()
    {
        OnAThreadOfItsOwn(() =>
        {
            var look = new PointerLook(new Point(300, 200), new Rectangle(0, 0, 1920, 1080), false);
            var time = new SettableTime { Now = T0 };
            using var window = new PointerWindow(() => look, (_, _) => Invisible(), time);
            window.Visible = true;
            Assert.False(IsWindowVisible(window.Handle));
            window.Follow();
            time.Now += PointerShow.Least;
            window.Follow();
            Assert.Equal(look.At, window.At);
            Assert.True(IsWindowVisible(window.Handle));
            Assert.NotEqual(window.Handle, GetForegroundWindow());
            // (Layered, transparent to the mouse, never activated.)
            Assert.Equal(0x80000 | 0x20 | 0x8000000, GetWindowLong(window.Handle, -20) & (0x80000 | 0x20 | 0x8000000));
            Assert.NotEqual(window.Handle, WindowFromPoint(new Spot { X = 302, Y = 202 }));
            look = look with { At = new Point(640, 480) };
            window.Follow();
            GetWindowRect(window.Handle, out var box);
            Assert.Equal((640 - 1, 480 - 1), (box.X, box.Y));
            look = look with { IsShown = true };
            window.Follow();
            Assert.False(IsWindowVisible(window.Handle));
            Assert.NotEqual(window.Handle, GetForegroundWindow());
        });
    }

    // For a person who moves the mouse meanwhile: how long the window is behind the pointer. It follows it anywhere, unseen.
    [Fact]
    public void How_far_behind_the_hand_it_is_can_be_measured()
    {
        if (Environment.GetEnvironmentVariable("D2DOTNET_POINTER_SECONDS") is not { } seconds || Environment.GetEnvironmentVariable("D2DOTNET_OVERLAY_PICTURES") is not { } folder)
            return;
        var (handle, stop, behind, looks) = ((nint)0, false, new List<double>(), new List<double>());
        var follower = new Thread(() =>
        {
            _ = SetThreadDpiAwarenessContext(-4);
            using var window = new PointerWindow(() =>
            {
                var watch = Stopwatch.GetTimestamp();
                var look = UserPointer.Look(0);
                GetCursorPos(out var at);
                looks.Add(Stopwatch.GetElapsedTime(watch).TotalMilliseconds);
                return look with { At = new Point(at.X, at.Y), Client = new Rectangle(0, 0, 1920, 1080), IsShown = false };
            }, (_, _) => Invisible(), TimeProvider.System);
            using var end = new System.Windows.Forms.Timer { Interval = 100 };
            end.Tick += (_, _) =>
            {
                if (stop)
                    System.Windows.Forms.Application.ExitThread();
            };
            end.Start();
            handle = window.Handle;
            System.Windows.Forms.Application.Run(window);
        }) { IsBackground = true, Priority = ThreadPriority.Highest };
        follower.SetApartmentState(ApartmentState.STA);
        follower.Start();
        _ = SetThreadDpiAwarenessContext(-4);
        var until = Stopwatch.GetTimestamp() + long.Parse(seconds, System.Globalization.CultureInfo.InvariantCulture) * Stopwatch.Frequency;
        GetCursorPos(out var last);
        var lastMove = 0L;
        while (Stopwatch.GetTimestamp() < until)
        {
            GetCursorPos(out var now);
            if (now.X == last.X && now.Y == last.Y)
            {
                // (Looked at all the time only while the mouse is on its way.)
                Thread.Sleep(Stopwatch.GetElapsedTime(lastMove).TotalMilliseconds < 200 ? 0 : 1);
                continue;
            }

            var first = Stopwatch.GetElapsedTime(lastMove).TotalMilliseconds >= 200;
            lastMove = Stopwatch.GetTimestamp();
            if (first)
            {
                last = now;
                continue;
            }

            // The pointer moved: until the window is there, or further on with a pointer that went on.
            var moved = Stopwatch.GetTimestamp();
            last = now;
            while (Stopwatch.GetElapsedTime(moved).TotalMilliseconds < 100)
            {
                GetWindowRect(handle, out var box);
                GetCursorPos(out var later);
                if ((box.X + 1 == now.X && box.Y + 1 == now.Y) || (box.X + 1 == later.X && box.Y + 1 == later.Y))
                    break;
            }

            behind.Add(Stopwatch.GetElapsedTime(moved).TotalMilliseconds);
        }

        stop = true;
        follower.Join(2000);
        behind.Sort();
        looks.Sort();
        string Of(List<double> all) => all.Count == 0 ? "none" : $"{all.Count}: half within {all[all.Count / 2]:0.000} ms, 95% within {all[all.Count * 95 / 100]:0.000} ms, 99% within {all[all.Count * 99 / 100]:0.000} ms, most {all[^1]:0.000} ms";
        File.WriteAllText(Path.Combine(folder, "pointer-lag.txt"), $"Moves of the pointer until the window was there, {Of(behind)}\nA look, {Of(looks)}\n");
    }

    // The same without a hand: told of a move as Windows tells it, by a message to this window alone, how long until it is there.
    [Fact]
    public void A_move_it_is_told_of_puts_it_there()
    {
        var at = new Spot { X = 200, Y = 200 };
        nint handle = 0;
        var ready = new ManualResetEventSlim();
        var follower = new Thread(() =>
        {
            _ = SetThreadDpiAwarenessContext(-4);
            using var window = new PointerWindow(() => UserPointer.Look(0) with { At = new Point(at.X, at.Y), Client = new Rectangle(0, 0, 1920, 1080), IsShown = false }, (_, _) => Invisible(), TimeProvider.System);
            using var end = new System.Windows.Forms.Timer { Interval = 50 };
            end.Tick += (_, _) =>
            {
                if (at.X < 0)
                    System.Windows.Forms.Application.ExitThread();
            };
            end.Start();
            handle = window.Handle;
            ready.Set();
            System.Windows.Forms.Application.Run(window);
        }) { IsBackground = true, Priority = ThreadPriority.Highest };
        follower.SetApartmentState(ApartmentState.STA);
        follower.Start();
        ready.Wait();
        var dpi = SetThreadDpiAwarenessContext(-4);
        bool There()
        {
            GetWindowRect(handle, out var box);
            return IsWindowVisible(handle) && (box.X + 1, box.Y + 1) == (at.X, at.Y);
        }

        Assert.True(SpinWait.SpinUntil(There, 30_000));
        var behind = new List<double>();
        for (var move = 0; move < 200; move++)
        {
            Thread.Sleep(move % 5);
            at.X = 200 + move * 3;
            var told = Stopwatch.GetTimestamp();
            PostMessage(handle, 0xFF, 0, 0);
            // (Looked at without a pause: SpinUntil sleeps between its looks, and that was most of what it measured.)
            while (!There() && Stopwatch.GetElapsedTime(told).TotalSeconds < 30)
                Thread.SpinWait(20);
            Assert.True(There());
            behind.Add(Stopwatch.GetElapsedTime(told).TotalMilliseconds);
        }

        at.X = -1;
        follower.Join(5000);
        _ = SetThreadDpiAwarenessContext(dpi);
        behind.Sort();
        if (Environment.GetEnvironmentVariable("D2DOTNET_OVERLAY_PICTURES") is { } folder)
            File.WriteAllText(Path.Combine(folder, "pointer-told.txt"), $"Told of a move until the window was there, 200 times: half within {behind[100]:0.000} ms, 95% within {behind[190]:0.000} ms, most {behind[^1]:0.000} ms\n");
    }

    private static PointerPicture Invisible() => new(new Bitmap(24, 24, PixelFormat.Format32bppPArgb), new Point(1, 1));

    private static void OnAThreadOfItsOwn(Action test)
    {
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            try
            {
                _ = SetThreadDpiAwarenessContext(-4);
                test();
            }
            catch (Exception e)
            {
                failed = e;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failed is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failed);
    }

    private sealed class SettableTime : TimeProvider
    {
        public DateTime Now { get; set; }

        public override DateTimeOffset GetUtcNow() => new(Now);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Spot
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Box
    {
        public int X, Y, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Spot at);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out Box box);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(Spot at);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(nint window, uint message, nint w, nint l);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll")]
    private static extern nint SetThreadDpiAwarenessContext(nint context);
}
