using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace D2Dotnet.Overlay.Minimap;

/// <summary>
/// The minimap in a window of its own, to be moved, sized and minimised as any other (the wheel over it zooms). It opens beside the game where the screen has room, else over
/// the game's top right corner, and next time where it was left. It never takes the focus, and is kept above the game's window, not above others.
/// </summary>
internal sealed class MinimapWindow : Form
{
    private readonly nint _game;
    private readonly Func<MinimapScene> _compose;
    private readonly MinimapRenderer _renderer = new();
    private readonly string? _placeFile;
    // Ten frames a second: the game itself moves its units 25 times a second, and each frame reads them all.
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 100 };
    private MinimapScene _scene = new();

    /// <summary>The minimap of the game in window <paramref name="game"/>.</summary>
    /// <param name="game">The game's window: the minimap closes with it.</param>
    /// <param name="compose">One frame of it.</param>
    /// <param name="placeFile">The file its place is remembered in; null: it is not.</param>
    public MinimapWindow(nint game, Func<MinimapScene> compose, string? placeFile)
    {
        (_game, _compose, _placeFile) = (game, compose, placeFile);
        Text = "Minimap";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = false;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.FromArgb(11, 11, 16);
        MinimumSize = new Size(240, 200);
        Bounds = Remembered() ?? FirstPlace();
        _timer.Tick += (_, _) => Follow();
        _timer.Start();
    }

    /// <summary>Shows the minimap on this thread until its window or the game's closes.</summary>
    public static void Run(nint game, Func<MinimapScene> compose, string? placeFile)
    {
        // Drawn in the screen's own pixels: a window of a process that knows no scaling is magnified by Windows, its text blurred.
        SetThreadDpiAwarenessContext(PerMonitor);
        Application.Run(new MinimapWindow(game, compose, placeFile));
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            // Never the focus, also when clicked; with a button in the taskbar all the same.
            p.ExStyle |= WsExNoActivate | WsExAppWindow;
            return p;
        }
    }

    private void Follow()
    {
        if (!IsWindow(_game))
        {
            Close();
            return;
        }

        if (WindowState == FormWindowState.Minimized)
            return;
        KeepAboveTheGame();
        var scene = _compose();
        if (scene.SameAs(_scene))
            return;
        _scene = scene;
        Invalidate();
    }

    // Put just above the game when the game came to lie over it; else left where it is among the windows.
    private void KeepAboveTheGame()
    {
        for (var above = GetWindow(_game, GwHwndPrev); above != 0; above = GetWindow(above, GwHwndPrev))
        {
            if (above == Handle)
                return;
        }

        var over = GetWindow(_game, GwHwndPrev);
        var insertAfter = over == 0 || (GetWindowLong(over, GwlExStyle) & WsExTopmost) != 0 ? 0 : over;
        SetWindowPos(Handle, insertAfter, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (ClientSize is { Width: > 0, Height: > 0 })
            _renderer.Draw(e.Graphics, ClientSize, _scene);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        _renderer.Zoom = Math.Clamp(_renderer.Zoom * (e.Delta > 0 ? 1.25f : 0.8f), 0.25f, 4);
        Invalidate();
    }

    protected override void OnResizeEnd(EventArgs e)
    {
        base.OnResizeEnd(e);
        // (The end of a move too.)
        Remember();
    }

    // Beside the game, on the side with more room; over its top right corner when neither side has enough.
    private Rectangle FirstPlace()
    {
        var screen = System.Windows.Forms.Screen.FromHandle(_game).WorkingArea;
        GetWindowRect(_game, out var game);
        var size = new Size(Math.Max(420, screen.Width / 4), Math.Max(360, screen.Height * 3 / 10));
        var (left, right) = (game.Left - screen.Left, screen.Right - game.Right);
        var x = right >= size.Width ? game.Right : left >= size.Width ? game.Left - size.Width : Math.Min(game.Right, screen.Right) - size.Width;
        return new Rectangle(new System.Drawing.Point(x, Math.Clamp(game.Top, screen.Top, screen.Bottom - size.Height)), size);
    }

    // Where it was left, when that is still on a screen.
    private Rectangle? Remembered()
    {
        try
        {
            if (_placeFile is null || !File.Exists(_placeFile))
                return null;
            var parts = File.ReadAllText(_placeFile).Split(' ');
            if (parts.Length != 4 || !Array.TrueForAll(parts, p => int.TryParse(p, out _)))
                return null;
            var n = Array.ConvertAll(parts, int.Parse);
            var place = new Rectangle(n[0], n[1], n[2], n[3]);
            return Array.Exists(System.Windows.Forms.Screen.AllScreens, s => Rectangle.Intersect(s.WorkingArea, place) is { Width: > 100, Height: > 100 }) ? place : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Remember()
    {
        if (_placeFile is null || WindowState != FormWindowState.Normal)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_placeFile)!);
            File.WriteAllText(_placeFile, $"{Left} {Top} {Width} {Height}");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // (Not remembered this time: it opens at its first place.)
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _renderer.Dispose();
        }

        base.Dispose(disposing);
    }

    private const int WsExNoActivate = 0x8000000, WsExAppWindow = 0x40000, WsExTopmost = 0x8, GwlExStyle = -20;
    private const uint GwHwndPrev = 3, SwpNoSize = 0x1, SwpNoMove = 0x2, SwpNoActivate = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    private struct RectI
    {
        public int Left, Top, Right, Bottom;
    }

    // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2.
    private const nint PerMonitor = -4;

    [DllImport("user32.dll")]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(nint window);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint window, out RectI rect);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, uint command);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
}
