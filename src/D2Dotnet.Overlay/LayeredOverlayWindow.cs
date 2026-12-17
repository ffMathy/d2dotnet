using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace D2Dotnet.Overlay;

// Moved verbatim from the SampleBot's Overlay.OverlayForm (the window, Follow, Layer, Render and the Win32 they call) at
// stage 68 of docs/architecture.md. What Follow gathered from the Funcs and statics it now asks of the host's compose
// (the contributors' scene); the drawing is the OverlayRenderer's, the copy for screenshots the OverlayImageStore's.

/// <summary>
/// Text over the game showing what the bot does, where it goes and why: a borderless window owned by the game's (so it
/// stays just above the game, not above other windows), click-through and never focused (the player keeps the mouse and
/// the game can stay in the background), moved over the game's client area about 30 times a second. It is a window of
/// its own over the game, not drawn by the game: screenshots of the game (PrintWindow) do not show it, so its last
/// frame is kept for them (<see cref="OverlayImageStore"/>).
/// </summary>
internal sealed class LayeredOverlayWindow : Form
{
    private static readonly Color Key = Color.FromArgb(1, 0, 1);
    private readonly nint _game;
    private readonly Func<OverlayScene> _compose;
    private readonly OverlayRenderer _renderer;
    private readonly OverlayImageStore _images;
    private readonly TimeProvider _time;
    // About 30 frames a second: the trail moves with her (at 4 a second it lagged behind every step).
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 33 };
    // (Twice as often, so what the user's pointer is on is told at once: it costs a look at where the pointer is.)
    private readonly System.Windows.Forms.Timer _pointer = new() { Interval = 15 };
    private OverlayScene? _scene;

    public LayeredOverlayWindow(nint game, Func<OverlayScene> compose, OverlayRenderer renderer, OverlayImageStore images, TimeProvider time)
    {
        (_game, _compose, _renderer, _images, _time) = (game, compose, renderer, images, time);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        // (No colour key: the window's pixels are given with their own alpha, see Render.)
        BackColor = Key;
        DoubleBuffered = true;
        _timer.Tick += (_, _) => Follow();
        _timer.Start();
        _pointer.Tick += (_, _) => FollowPointer();
        _pointer.Start();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            // Layered, click-through, never activated, no taskbar button.
            p.ExStyle |= WsExLayered | WsExTransparent | WsExNoActivate | WsExToolWindow;
            // Owned by the game from its creation, so Windows keeps it above the game. (Windows Forms makes a form kept out of the
            // taskbar the owned window of a hidden one of its own; the owner set after the handle was made did not hold: the
            // overlay was found under the game, owned by that hidden window and refused topmost, 17 December 2026.)
            p.Parent = _game;
            return p;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Owned by the game window: kept just above it in the z-order, hidden with it.
        SetWindowLongPtr(Handle, GwlpHwndParent, _game);
    }

    private void Follow()
    {
        if (!IsWindow(_game))
        {
            Close();
            return;
        }

        if (IsIconic(_game))
        {
            if (Visible)
                Hide();
            return;
        }

        GetClientRect(_game, out var rect);
        var origin = new PointI();
        ClientToScreen(_game, ref origin);
        var bounds = new Rectangle(origin.X, origin.Y, rect.Right - rect.Left, rect.Bottom - rect.Top);
        var moved = Bounds != bounds;
        if (moved)
            Bounds = bounds;
        if (!Visible)
            Show();
        Layer();

        var scene = _compose();
        if (moved || !scene.SameAs(_scene))
        {
            _scene = scene;
            Render();
        }
    }

    // The frame drawn again when the user's pointer came to or left something there is a tooltip of. Only read, never moved.
    private void FollowPointer()
    {
        if (!Visible || _scene is null || !IsWindow(_game) || !_renderer.IsElsewhere(UserPointer.Over(_game)))
            return;
        Render();
    }

    // One with the game in the z-order: topmost while the game has the focus (focused, the game covered its owned
    // overlay), else just above the game window (under whatever covers the game). Checked against the windows' real order at
    // every tick, not only when the focus changes: once set topmost the overlay was taken for above the game for good, and
    // anything that put the game over it (a window raised, the game going back to full screen) left it under the game
    // until the focus moved.
    private void Layer()
    {
        var focused = GetForegroundWindow() == _game;
        if (focused)
        {
            if (!_topmost || !AboveGame())
            {
                SetWindowPos(Handle, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
                _topmost = true;
            }

            return;
        }

        if (_topmost)
        {
            SetWindowPos(Handle, HwndNoTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
            _topmost = false;
        }

        // Just above the game: under the window that is above the game (the topmost of the screen when none is).
        var above = GetWindow(_game, GwHwndPrev);
        if (above != Handle)
            SetWindowPos(Handle, above == 0 ? HwndTop : above, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    // True when the overlay is anywhere above the game in the z-order. (A thousand windows caps the walk up; a desktop
    // has a few hundred.)
    private bool AboveGame()
    {
        var window = GetWindow(_game, GwHwndPrev);
        for (var i = 0; window != 0 && i < 1000; i++, window = GetWindow(window, GwHwndPrev))
            if (window == Handle)
                return true;
        return false;
    }

    private bool _topmost;

    // The picture with its own alpha (the box partly see-through, the text solid), given to the layered window
    // whole: a colour key only makes pixels fully clear or fully solid.
    private void Render()
    {
        var size = ClientSize;
        if (size.Width <= 0 || size.Height <= 0 || _scene is null)
            return;
        _renderer.Pointer = UserPointer.Over(_game);
        // One DIB section of the window's size, drawn into in place (a new bitmap and its copy at each of 30 frames
        // a second took most of a core).
        var screen = GetDC(0);
        if (_dib == 0 || _dibSize != size)
        {
            if (_dib != 0)
            {
                _surface?.Dispose();
                SelectObject(_memory, _oldObject);
                DeleteObject(_dib);
                DeleteDC(_memory);
            }

            var header = new BitmapInfoHeader { Size = 40, Width = size.Width, Height = -size.Height, Planes = 1, BitCount = 32 };
            _dib = CreateDIBSection(screen, ref header, 0, out var bits, 0, 0);
            _memory = CreateCompatibleDC(screen);
            _oldObject = SelectObject(_memory, _dib);
            _surface = new Bitmap(size.Width, size.Height, size.Width * 4, System.Drawing.Imaging.PixelFormat.Format32bppPArgb, bits);
            _dibSize = size;
        }

        using (var g = Graphics.FromImage(_surface!))
        {
            g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
            g.Clear(Color.Transparent);
            g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;
            _renderer.Draw(g, size, _scene);
        }

        // A copy for screenshots, at most twice a second (a copy costs a few milliseconds).
        var now = _time.GetUtcNow().UtcDateTime;
        if (now - _frameCopied > TimeSpan.FromMilliseconds(500))
        {
            _frameCopied = now;
            var data = _surface!.LockBits(new Rectangle(0, 0, size.Width, size.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            var copy = new byte[size.Width * size.Height * 4];
            Marshal.Copy(data.Scan0, copy, 0, copy.Length);
            _surface.UnlockBits(data);
            _images.Latest = new OverlayImage(size.Width, size.Height, copy);
        }

        var memory = _memory;
        try
        {
            var at = new PointI { X = Left, Y = Top };
            var extent = new SizeI { Width = size.Width, Height = size.Height };
            var from = new PointI();
            var blend = new Blend { Op = 0, Flags = 0, Alpha = 255, Format = 1 }; // AC_SRC_OVER, AC_SRC_ALPHA
            UpdateLayeredWindow(Handle, screen, ref at, ref extent, memory, ref from, 0, ref blend, 2); // ULW_ALPHA
        }
        finally
        {
            ReleaseDC(0, screen);
        }
    }

    private DateTime _frameCopied;
    private nint _dib, _memory, _oldObject;
    private Size _dibSize;
    private Bitmap? _surface;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _pointer.Dispose();
            _surface?.Dispose();
            _renderer.Dispose();
        }

        if (_dib != 0)
        {
            SelectObject(_memory, _oldObject);
            DeleteObject(_dib);
            DeleteDC(_memory);
            _dib = 0;
        }

        base.Dispose(disposing);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
    }

    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(nint hdc, ref BitmapInfoHeader info, uint usage, out nint bits, nint section, uint offset);

    [StructLayout(LayoutKind.Sequential)]
    private struct SizeI
    {
        public int Width, Height;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Blend
    {
        public byte Op, Flags, Alpha, Format;
    }

    [DllImport("user32.dll")]
    private static extern bool UpdateLayeredWindow(nint hwnd, nint hdcDst, ref PointI pptDst, ref SizeI psize, nint hdcSrc, ref PointI pptSrc, int crKey, ref Blend pblend, int dwFlags);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint hwnd, nint hdc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint hdc);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint hdc, nint obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint obj);

    private const int WsExLayered = 0x80000, WsExTransparent = 0x20, WsExNoActivate = 0x8000000, WsExToolWindow = 0x80;
    private const int GwlpHwndParent = -8;

    [StructLayout(LayoutKind.Sequential)]
    private struct RectI
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointI
    {
        public int X, Y;
    }

    [DllImport("user32.dll")]
    private static extern nint SetWindowLongPtr(nint window, int index, nint value);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, uint command);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

    private const uint GwHwndPrev = 3, SwpNoSize = 0x1, SwpNoMove = 0x2, SwpNoActivate = 0x10;
    private static readonly nint HwndTop = 0, HwndTopmost = -1, HwndNoTopmost = -2;

    [DllImport("user32.dll")]
    private static extern bool IsWindow(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint window, out RectI rect);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(nint window, ref PointI point);
}
